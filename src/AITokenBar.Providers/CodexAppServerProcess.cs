using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;

namespace AITokenBar.Providers;

internal sealed class CodexAppServerProcess : ICodexAppServerSession
{
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(2);
    private readonly Process process;
    private readonly AnonymousPipeServerStream requests;
    private readonly AnonymousPipeServerStream responses;
    private readonly AnonymousPipeServerStream errors;
    private readonly CancellationTokenSource outputLifetime = new();
    private readonly Task discardedErrors;
    private readonly CancellationTokenRegistration cancellationRegistration;

    private CodexAppServerProcess(Process process, AnonymousPipeServerStream requests,
        AnonymousPipeServerStream responses, AnonymousPipeServerStream errors, CancellationToken cancellationToken)
    {
        this.process = process;
        this.requests = requests;
        this.responses = responses;
        this.errors = errors;
        discardedErrors = Task.Run(() => errors.CopyToAsync(Stream.Null, outputLifetime.Token));
        cancellationRegistration = cancellationToken.Register(static state =>
            ((CodexAppServerProcess)state!).TryStopOnCancellation(), this);
    }

    public Stream Requests => requests;
    public Stream Responses => responses;

    internal static async ValueTask<ICodexAppServerSession?> LaunchAsync(string executable, string approvedSha256,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsLocalExecutable(executable) || approvedSha256 is not { Length: 64 }
            || !approvedSha256.All(char.IsAsciiHexDigit))
            return null;

        // Keep the verified executable open without write or delete sharing through process creation.
        await using var file = new FileStream(executable, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false);
        if (!Convert.ToHexString(hash).Equals(approvedSha256, StringComparison.OrdinalIgnoreCase))
            return null;

        return Start(executable, "app-server --listen stdio://", cancellationToken);
    }

    internal static string CreateEnvironmentBlock()
    {
        // Build the complete child environment without enumerating the parent's variables.
        var environment = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["SystemRoot"] = Directory.GetParent(Environment.SystemDirectory)!.FullName,
            ["USERPROFILE"] = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ["LOCALAPPDATA"] = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ["APPDATA"] = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            ["TEMP"] = Path.GetTempPath()
        };
        environment["TMP"] = environment["TEMP"];
        return string.Join('\0', environment.Select(variable => $"{variable.Key}={variable.Value}")) + "\0\0";
    }

    internal static CodexAppServerProcess Start(string executable, string arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var requests = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        AnonymousPipeServerStream? responses = null;
        AnonymousPipeServerStream? errors = null;
        Process? child = null;
        try
        {
            responses = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            errors = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            child = CodexWindowsChild.Start(executable, arguments, CreateEnvironmentBlock(), requests, responses, errors);
            return new(child, requests, responses, errors, cancellationToken);
        }
        catch
        {
            try
            {
                child?.Kill(entireProcessTree: true);
            }
            finally
            {
                child?.Dispose();
                requests.Dispose();
                responses?.Dispose();
                errors?.Dispose();
            }
            throw;
        }
    }

    private static bool IsLocalExecutable(string path)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path) || path.Length < 4
            || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\'
            || !string.Equals(path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetFileName(path), "codex.exe", StringComparison.OrdinalIgnoreCase))
            return false;

        if (new DriveInfo(Path.GetPathRoot(path)!).DriveType != DriveType.Fixed)
            return false;

        var file = new FileInfo(path);
        if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0)
            return false;
        for (var directory = file.Directory; directory is not null; directory = directory.Parent)
        {
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;
        }
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        await cancellationRegistration.DisposeAsync().ConfigureAwait(false);
        try
        {
            // Close stdin, then close the child if it did not exit with the pipe.
            requests.Dispose();
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException) when (process.HasExited)
                {
                }
            }
            await process.WaitForExitAsync().WaitAsync(ExitTimeout).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or TimeoutException
            or IOException or AggregateException or NotSupportedException)
        {
            throw new CodexAppServerCleanupException();
        }
        finally
        {
            await outputLifetime.CancelAsync().ConfigureAwait(false);
            responses.Dispose();
            errors.Dispose();
            process.Dispose();
            try
            {
                await discardedErrors.WaitAsync(ExitTimeout).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException
                or ObjectDisposedException or TimeoutException)
            {
                // Provider diagnostic text is never forwarded.
            }
            outputLifetime.Dispose();
        }
    }

    private void TryStopOnCancellation()
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException
            or AggregateException or NotSupportedException)
        {
            // Disposal retries and verifies process exit.
        }
    }
}

using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using AITokenBar.Core.Updates;

namespace AITokenBar.Updater;

internal static class UpdateProcessHealth
{
    // The signed fixture exits after the probe. Running application handoff is a separate deployment contract.
    internal static async Task<bool> ProbeAsync(UpdateInstallation installation, string version, byte[] pinnedPublicKey,
        TimeSpan timeout, CancellationToken cancellation)
    {
        if (!OperatingSystem.IsWindows() || installation.ReadActive() != version)
            return false;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(timeout);
        var token = deadline.Token;

        // Keep the verified executable open across CreateProcess with write/delete sharing disabled.
        using var executable = await installation.OpenVerifiedSetupAsync(version, pinnedPublicKey, token)
            .ConfigureAwait(false);
        if (executable is null)
            return false;

        var pipeName = $"AITokenBar.UpdateHealth.{Guid.NewGuid():N}";
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var command = new ProcessStartInfo(executable.Name)
        {
            WorkingDirectory = Path.GetDirectoryName(executable.Name)!,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        command.Environment.Clear();
        command.Environment["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        command.ArgumentList.Add("--update-health");
        command.ArgumentList.Add(pipeName);

        token.ThrowIfCancellationRequested();
        using var child = Process.Start(command);
        if (child is null)
            return false;

        var accepted = false;
        try
        {
            var connected = pipe.WaitForConnectionAsync(token);
            var exited = child.WaitForExitAsync(token);
            if (await Task.WhenAny(connected, exited).ConfigureAwait(false) != connected)
                return false;

            await connected.ConfigureAwait(false);
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var clientPid) || clientPid != (uint)child.Id)
                return false;

            var expected = Encoding.ASCII.GetBytes(version + "\n");
            var response = new byte[expected.Length];
            await pipe.ReadExactlyAsync(response, token).ConfigureAwait(false);
            if (!response.AsSpan().SequenceEqual(expected))
                return false;

            await exited.ConfigureAwait(false);
            accepted = child.ExitCode == 0;
            return accepted;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            deadline.Cancel();
            if (!accepted && !child.HasExited)
            {
                try
                {
                    await StopFailedProcessAsync(child).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is OperationCanceledException or InvalidOperationException
                    or System.ComponentModel.Win32Exception)
                {
                    throw new UpdateProcessUnstoppedException();
                }
            }
        }
    }

    private static async Task StopFailedProcessAsync(Process child)
    {
        try
        {
            child.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) when (child.HasExited)
        {
            return;
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await child.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);
}

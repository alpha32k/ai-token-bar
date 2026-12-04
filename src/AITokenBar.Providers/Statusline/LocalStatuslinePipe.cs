using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using AITokenBar.Core.Providers;
using Microsoft.Win32.SafeHandles;

namespace AITokenBar.Providers.Statusline;

public sealed class LocalStatuslinePipe : IDisposable
{
    private const uint PipeAccessInbound = 0x00000001;
    private const uint FileFlagFirstPipeInstance = 0x00080000;
    private const uint FileFlagOverlapped = 0x40000000;
    private const uint PipeTypeMessage = 0x00000004;
    private const uint PipeReadModeMessage = 0x00000002;
    private const uint PipeRejectRemoteClients = 0x00000008;
    private const uint SecurityDescriptorRevision = 1;
    private const uint PipeInputBufferBytes = 8192;
    private const int ClientClosedBeforeConnectHResult = unchecked((int)0x800700E8); // ERROR_NO_DATA
    private static readonly TimeSpan TransferTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan MinimumReceiveInterval = TimeSpan.FromMilliseconds(100);
    private readonly NamedPipeServerStream listener;
    private int receiveInProgress;
    private long? lastReceiveTimestamp;

    private LocalStatuslinePipe(NamedPipeServerStream listener) => this.listener = listener;

    public static string Name(Guid channel)
    {
        if (channel == Guid.Empty)
            throw new ArgumentException("A nonempty local channel is required.", nameof(channel));

        return $"AITokenBar.Statusline.{channel:N}";
    }

    public static LocalStatuslinePipe Listen(Guid channel)
    {
        var path = @"\\.\pipe\" + Name(channel);
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? throw new InvalidOperationException("A Windows user SID is required.");
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor(
                $"O:{sid}D:P(A;;GA;;;{sid})", SecurityDescriptorRevision, out var descriptor, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        try
        {
            var attributes = new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                SecurityDescriptor = descriptor
            };
            var handle = CreateNamedPipe(path, PipeAccessInbound | FileFlagOverlapped | FileFlagFirstPipeInstance,
                PipeTypeMessage | PipeReadModeMessage | PipeRejectRemoteClients, 1, 0, PipeInputBufferBytes, 0,
                ref attributes);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastPInvokeError();
                handle.Dispose();
                throw new Win32Exception(error);
            }

            try
            {
                return new(new NamedPipeServerStream(PipeDirection.In, true, false, handle));
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }
        finally
        {
            _ = LocalFree(descriptor);
        }
    }

    public static async Task<bool> SendAsync(Guid channel, ProviderSnapshot sample, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sample);
        cancellationToken.ThrowIfCancellationRequested();
        var frame = StatuslineFrame.Encode(sample);
        if (frame is null)
            return false;

        using var client = new NamedPipeClientStream(".", Name(channel),
            PipeAccessRights.WriteData | PipeAccessRights.ReadPermissions | PipeAccessRights.Synchronize,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous, HandleInheritability.None);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TransferTimeout);
        try
        {
            await client.ConnectAsync(timeout.Token).ConfigureAwait(false);
            // Match the listener's account SID. A token's default object owner can instead name a group.
            using var identity = WindowsIdentity.GetCurrent();
            if (identity.User is not { } user ||
                !user.Equals(client.GetAccessControl().GetOwner(typeof(SecurityIdentifier))))
                return false;

            await client.WriteAsync(frame, timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }
    }

    public async Task<ProviderSnapshot?> ReceiveAsync(ProviderId expectedProvider, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clock);
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.CompareExchange(ref receiveInProgress, 1, 0) != 0)
            throw new InvalidOperationException("Only one receive can be active on this Statusline pipe.");

        try
        {
            if (lastReceiveTimestamp is { } previous)
            {
                var remaining = MinimumReceiveInterval - TimeProvider.System.GetElapsedTime(previous);
                if (remaining > TimeSpan.Zero)
                    await Task.Delay(remaining, cancellationToken).ConfigureAwait(false);
            }

            try
            {
                await listener.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (IOException exception) when (exception.HResult == ClientClosedBeforeConnectHResult)
            {
                // Windows still has a previous client to disconnect although .NET never observed a connection.
                if (!DisconnectNamedPipe(listener.SafePipeHandle))
                    throw new Win32Exception(Marshal.GetLastPInvokeError());

                lastReceiveTimestamp = TimeProvider.System.GetTimestamp();
                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }

            try
            {
                lastReceiveTimestamp = TimeProvider.System.GetTimestamp();
                return await ReadFrameAsync(expectedProvider, clock, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                listener.Disconnect();
            }
        }
        finally
        {
            Volatile.Write(ref receiveInProgress, 0);
        }
    }

    private async Task<ProviderSnapshot?> ReadFrameAsync(ProviderId expectedProvider, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TransferTimeout);
        // The underlying Windows handle is in message mode. One extra byte detects oversized messages
        // without changing the read mode on the read-only server handle.
        var frame = new byte[StatuslineFrame.Size + 1];
        try
        {
            var read = await listener.ReadAsync(frame, timeout.Token).ConfigureAwait(false);
            return read == StatuslineFrame.Size
                ? StatuslineFrame.Decode(frame.AsSpan(0, read), expectedProvider, clock.GetUtcNow())
                : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>Closes the channel after the owner cancels and awaits any active receive.</summary>
    public void Dispose() => listener.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        public int InheritHandle;
    }

    [DllImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW",
        ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(
        string stringSecurityDescriptor, uint revision, out IntPtr securityDescriptor, IntPtr securityDescriptorSize);

    [DllImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", ExactSpelling = true, CharSet = CharSet.Unicode,
        SetLastError = true)]
    private static extern SafePipeHandle CreateNamedPipe(string name, uint openMode, uint pipeMode,
        uint maximumInstances, uint outputBufferSize, uint inputBufferSize, uint timeout, ref SecurityAttributes attributes);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DisconnectNamedPipe(SafePipeHandle pipe);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr LocalFree(IntPtr memory);
}

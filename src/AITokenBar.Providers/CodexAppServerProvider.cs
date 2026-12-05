using System.ComponentModel;
using AITokenBar.Core.Providers;

namespace AITokenBar.Providers;

public sealed record CodexConnectionAuthorization(bool UserConsented, bool ManagedAccessVerified)
{
    internal bool CanLaunch => UserConsented && ManagedAccessVerified;
}

public sealed class CodexAppServerProvider : IQuotaProvider
{
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(12);
    private readonly CodexConnectionAuthorization authorization;
    private readonly Func<CancellationToken, ValueTask<ICodexAppServerSession?>> launch;
    private readonly TimeProvider clock;
    private int refreshing;
    private int cleanupFailed;

    // The host qualifies the official executable and its digest before constructing a connection.
    public CodexAppServerProvider(CodexConnectionAuthorization authorization, string executable,
        string approvedSha256, TimeProvider? clock = null)
        : this(authorization, token => CodexAppServerProcess.LaunchAsync(executable, approvedSha256, token),
            clock ?? TimeProvider.System)
    {
    }

    internal CodexAppServerProvider(CodexConnectionAuthorization authorization,
        Func<CancellationToken, ValueTask<ICodexAppServerSession?>> launch, TimeProvider clock)
    {
        this.authorization = authorization ?? throw new ArgumentNullException(nameof(authorization));
        this.launch = launch;
        this.clock = clock;
    }

    public ProviderId Id => ProviderId.Codex;
    public ProviderMode Mode => ProviderMode.Pull;
    public bool SupportsConnectionManagement => true;
    public event EventHandler<ProviderSnapshot>? SnapshotReceived { add { } remove { } }

    public ValueTask<ProviderAvailability> CheckAvailabilityAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(!authorization.ManagedAccessVerified || Volatile.Read(ref cleanupFailed) != 0
            ? ProviderAvailability.Unsupported
            : authorization.UserConsented ? ProviderAvailability.Available : ProviderAvailability.ConsentRequired);
    }

    public async ValueTask<ProviderRefreshResult> RefreshAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!authorization.CanLaunch || Volatile.Read(ref cleanupFailed) != 0)
            return ProviderRefreshResult.PermanentFailure;
        if (Interlocked.CompareExchange(ref refreshing, 1, 0) != 0)
            return ProviderRefreshResult.TransientFailure;

        var result = default(QuotaPayloadResult);
        try
        {
            if (Volatile.Read(ref cleanupFailed) != 0)
                return ProviderRefreshResult.PermanentFailure;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(QueryTimeout);
            await using var session = await launch(deadline.Token).ConfigureAwait(false);
            if (session is null)
                return ProviderRefreshResult.PermanentFailure;
            result = await CodexQuotaStdio.ReadAsync(session.Responses, session.Requests, clock, deadline.Token)
                .ConfigureAwait(false);
            if (result.Status != QuotaPayloadStatus.AccountChanged)
                deadline.Token.ThrowIfCancellationRequested();
            return result.Status switch
            {
                QuotaPayloadStatus.Sample when result.Snapshot is { } sample => ProviderRefreshResult.FromSnapshot(sample),
                QuotaPayloadStatus.NoData => ProviderRefreshResult.NoSample,
                QuotaPayloadStatus.AccountChanged => ProviderRefreshResult.AccountChanged,
                _ => ProviderRefreshResult.TransientFailure
            };
        }
        catch (CodexAppServerCleanupException)
        {
            Volatile.Write(ref cleanupFailed, 1);
            if (result.Status == QuotaPayloadStatus.AccountChanged)
                return ProviderRefreshResult.AccountChanged;
            cancellationToken.ThrowIfCancellationRequested();
            return ProviderRefreshResult.PermanentFailure;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ProviderRefreshResult.TransientFailure;
        }
        catch (Exception exception) when (exception is IOException or Win32Exception or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ProviderRefreshResult.TransientFailure;
        }
        finally
        {
            Volatile.Write(ref refreshing, 0);
        }
    }
}

internal interface ICodexAppServerSession : IAsyncDisposable
{
    Stream Requests { get; }
    Stream Responses { get; }
}

internal sealed class CodexAppServerCleanupException : Exception;

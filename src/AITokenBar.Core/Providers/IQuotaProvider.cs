namespace AITokenBar.Core.Providers;

public enum ProviderId
{
    Codex,
    ClaudeCode,
    Antigravity
}

public enum ProviderMode
{
    Pull,
    Passive
}

public enum ProviderAvailability
{
    Unconnected,
    ConsentRequired,
    Unsupported,
    Available
}

public enum ProviderRefreshStatus
{
    NoSample,
    SampleAvailable,
    TransientFailure,
    PermanentFailure,
    AccountChanged
}

public sealed class ProviderRefreshResult
{
    private ProviderRefreshResult(ProviderRefreshStatus status, ProviderSnapshot? snapshot = null, TimeSpan? retryAfter = null)
    {
        Status = status;
        Snapshot = snapshot;
        RetryAfter = retryAfter;
    }

    public ProviderRefreshStatus Status { get; }
    public ProviderSnapshot? Snapshot { get; }
    public TimeSpan? RetryAfter { get; }

    public static ProviderRefreshResult NoSample { get; } = new(ProviderRefreshStatus.NoSample);
    public static ProviderRefreshResult TransientFailure { get; } = new(ProviderRefreshStatus.TransientFailure);
    public static ProviderRefreshResult PermanentFailure { get; } = new(ProviderRefreshStatus.PermanentFailure);
    public static ProviderRefreshResult AccountChanged { get; } = new(ProviderRefreshStatus.AccountChanged);

    public static ProviderRefreshResult RetryLater(TimeSpan retryAfter)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(retryAfter, TimeSpan.Zero);
        return new(ProviderRefreshStatus.TransientFailure, retryAfter: retryAfter);
    }

    public static ProviderRefreshResult FromSnapshot(ProviderSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new(ProviderRefreshStatus.SampleAvailable, snapshot);
    }
}

public interface IQuotaProvider
{
    ProviderId Id { get; }
    ProviderMode Mode { get; }
    bool SupportsConnectionManagement { get; }

    event EventHandler<ProviderSnapshot>? SnapshotReceived;

    ValueTask<ProviderAvailability> CheckAvailabilityAsync(CancellationToken cancellationToken);
    ValueTask<ProviderRefreshResult> RefreshAsync(CancellationToken cancellationToken);
}

// A single-use listener for a provider connection that the caller has already authorized.
public interface IPassiveQuotaListener : IQuotaProvider
{
    Task ListenAsync(CancellationToken cancellationToken);
}

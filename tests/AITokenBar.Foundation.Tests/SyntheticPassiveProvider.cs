using AITokenBar.Core.Providers;

namespace AITokenBar.Foundation.Tests;

internal sealed class SyntheticPassiveProvider : IQuotaProvider
{
    public ProviderId Id => ProviderId.ClaudeCode;
    public ProviderMode Mode => ProviderMode.Passive;
    public bool SupportsConnectionManagement => true;
    public event EventHandler<ProviderSnapshot>? SnapshotReceived;

    public ValueTask<ProviderAvailability> CheckAvailabilityAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ProviderAvailability.Available);
    }

    public ValueTask<ProviderRefreshResult> RefreshAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ProviderRefreshResult.NoSample);
    }

    public void Push(ProviderSnapshot snapshot) => SnapshotReceived?.Invoke(this, snapshot);
}

using AITokenBar.Core.Providers;

namespace AITokenBar.Providers.Statusline;

// The host creates a new instance for each authorized connection and cancels its listener before switching scopes.
public sealed class PassiveStatuslineProvider : IPassiveQuotaListener
{
    private readonly TimeProvider clock;
    private int receiving;

    public PassiveStatuslineProvider(ProviderId id, TimeProvider? clock = null)
    {
        if (id is not (ProviderId.ClaudeCode or ProviderId.Antigravity))
            throw new ArgumentOutOfRangeException(nameof(id));

        Id = id;
        Channel = Guid.NewGuid();
        this.clock = clock ?? TimeProvider.System;
    }

    public ProviderId Id { get; }
    public Guid Channel { get; }
    public ProviderMode Mode => ProviderMode.Passive;
    public bool SupportsConnectionManagement => true;
    public event EventHandler<ProviderSnapshot>? SnapshotReceived;

    public ValueTask<ProviderAvailability> CheckAvailabilityAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Listening is a local capability check. Only a valid callback establishes an observation.
        return ValueTask.FromResult(Volatile.Read(ref receiving) == 1
            ? ProviderAvailability.Available
            : ProviderAvailability.Unconnected);
    }

    public ValueTask<ProviderRefreshResult> RefreshAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ProviderRefreshResult.NoSample);
    }

    public async Task ListenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.CompareExchange(ref receiving, -1, 0) != 0)
            throw new InvalidOperationException("A Statusline channel instance can only be listened to once.");

        try
        {
            using var listener = LocalStatuslinePipe.Listen(Channel);
            Volatile.Write(ref receiving, 1);
            while (!cancellationToken.IsCancellationRequested)
            {
                var sample = await listener.ReceiveAsync(Id, clock, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (sample is not null)
                    SnapshotReceived?.Invoke(this, sample);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            Volatile.Write(ref receiving, 2);
        }
    }
}

using AITokenBar.Core.Providers;

namespace AITokenBar.Core.Runtime;

public sealed record LowQuotaAlert(ProviderId Provider, string WindowId, string DisplayKey, double RemainingPercent);

public sealed class LowQuotaAlertPolicy
{
    private readonly Lock gate = new();
    private readonly Dictionary<ProviderId, ProviderAlerts> providers = [];

    public IReadOnlyList<LowQuotaAlert> Observe(ProviderState state, bool enabled, int thresholdPercent)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (thresholdPercent is not (5 or 10 or 15 or 20 or 25))
            throw new ArgumentOutOfRangeException(nameof(thresholdPercent));

        lock (gate)
        {
            if (!providers.TryGetValue(state.Provider, out var provider) || state.Generation > provider.Generation)
            {
                provider = new ProviderAlerts(state.Generation);
                providers[state.Provider] = provider;
            }

            if (state.Generation != provider.Generation || state.Status != ProviderStatus.Fresh
                || state.LastGood is not { } snapshot || snapshot.ObservedAtUtc <= provider.LastObservation)
                return [];

            provider.LastObservation = snapshot.ObservedAtUtc;
            return ObserveWindows(provider, snapshot, enabled, thresholdPercent);
        }
    }

    private static IReadOnlyList<LowQuotaAlert> ObserveWindows(ProviderAlerts provider, ProviderSnapshot snapshot,
        bool enabled, int thresholdPercent)
    {
        var alerts = new List<LowQuotaAlert>();
        foreach (var window in snapshot.Windows)
        {
            if (window.RemainingPercent is not { } remaining)
                continue;

            provider.Windows.TryGetValue(window.Id, out var prior);
            var resetPassed = prior.ResetAt is { } oldReset && snapshot.ObservedAtUtc >= oldReset
                && window.ResetAtUtc is { } nextReset && nextReset > snapshot.ObservedAtUtc;
            var nextResetAt = window.ResetAtUtc > snapshot.ObservedAtUtc ? window.ResetAtUtc : prior.ResetAt;
            var notified = prior.Notified && !resetPassed && remaining <= thresholdPercent;
            if (enabled && !notified && remaining <= thresholdPercent)
            {
                alerts.Add(new(snapshot.Provider, window.Id, window.DisplayKey, remaining));
                notified = true;
            }

            provider.Windows[window.Id] = (notified, nextResetAt);
        }
        return alerts;
    }

    private sealed class ProviderAlerts(long generation)
    {
        public long Generation { get; } = generation;
        public DateTimeOffset? LastObservation { get; set; }
        public Dictionary<string, (bool Notified, DateTimeOffset? ResetAt)> Windows { get; } = new(StringComparer.Ordinal);
    }
}

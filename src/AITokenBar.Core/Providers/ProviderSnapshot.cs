using System.Collections.Immutable;

namespace AITokenBar.Core.Providers;

public sealed class ProviderSnapshot
{
    private const int MaximumWindows = 16;

    public ProviderSnapshot(ProviderId provider, DateTimeOffset observedAtUtc, IEnumerable<QuotaWindow> windows)
    {
        if (!Enum.IsDefined(provider))
            throw new ArgumentOutOfRangeException(nameof(provider));

        if (observedAtUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("Quota observation time must use UTC.", nameof(observedAtUtc));

        ArgumentNullException.ThrowIfNull(windows);
        var normalized = windows.Take(MaximumWindows + 1).ToImmutableArray();
        if (normalized.Length is 0 or > MaximumWindows)
            throw new ArgumentException("Quota snapshot has an invalid number of windows.", nameof(windows));

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var window in normalized)
        {
            if (window is null || !ids.Add(window.Id))
                throw new ArgumentException("Quota snapshot contains a missing or duplicate window.", nameof(windows));
        }

        if (normalized.All(window => window.RemainingPercent is null && window.ResetAtUtc is null))
            throw new ArgumentException("Quota snapshot contains no observed quota or reset data.", nameof(windows));

        Provider = provider;
        ObservedAtUtc = observedAtUtc;
        Windows = normalized;
    }

    public ProviderId Provider { get; }
    public DateTimeOffset ObservedAtUtc { get; }
    public ImmutableArray<QuotaWindow> Windows { get; }
}

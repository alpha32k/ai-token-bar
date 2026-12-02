namespace AITokenBar.Core.Providers;

public sealed record QuotaWindow
{
    public QuotaWindow(string id, string displayKey, double? remainingPercent, DateTimeOffset? resetAtUtc = null,
        TimeSpan? duration = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayKey);
        if (id.Length > 64 || displayKey.Length > 128)
            throw new ArgumentException("Quota identifier or resource key exceeds its maximum length.");

        if (remainingPercent is { } percent && (!double.IsFinite(percent) || percent is < 0 or > 100))
            throw new ArgumentOutOfRangeException(nameof(remainingPercent));

        if (resetAtUtc is { Offset: var offset } && offset != TimeSpan.Zero)
            throw new ArgumentException("Quota reset time must use UTC.", nameof(resetAtUtc));

        if (duration is { } windowDuration && windowDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration));

        Id = id;
        DisplayKey = displayKey;
        RemainingPercent = remainingPercent;
        ResetAtUtc = resetAtUtc;
        Duration = duration;
    }

    public string Id { get; }
    public string DisplayKey { get; }
    public double? RemainingPercent { get; }
    public double? UsedPercent => 100 - RemainingPercent;
    public DateTimeOffset? ResetAtUtc { get; }
    public TimeSpan? Duration { get; }
}

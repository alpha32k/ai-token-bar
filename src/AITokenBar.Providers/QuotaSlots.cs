using AITokenBar.Core.Providers;

namespace AITokenBar.Providers;

internal readonly record struct QuotaSlot(string Id, string DisplayKey, TimeSpan Duration)
{
    internal static readonly QuotaSlot FiveHour = new("five-hour", "QuotaFiveHour", TimeSpan.FromHours(5));
    internal static readonly QuotaSlot Weekly = new("weekly", "QuotaWeekly", TimeSpan.FromDays(7));
    internal static readonly QuotaSlot GeminiWeekly = new("gemini-weekly", "QuotaGeminiWeekly", TimeSpan.FromDays(7));

    internal QuotaWindow Window(double percentage, DateTimeOffset? reset) =>
        new(Id, DisplayKey, percentage, reset, Duration);
}

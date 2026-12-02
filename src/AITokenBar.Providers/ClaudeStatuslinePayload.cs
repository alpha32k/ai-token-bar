using System.Text.Json;
using AITokenBar.Core.Providers;

namespace AITokenBar.Providers;

public static class ClaudeStatuslinePayload
{
    public static QuotaPayloadResult Parse(ReadOnlyMemory<byte> payload, DateTimeOffset observation) =>
        ProviderPayload.Parse(payload, ProviderId.ClaudeCode, observation, Read);

    private static IReadOnlyList<QuotaWindow> Read(JsonElement root, DateTimeOffset observation)
    {
        var limits = ProviderPayload.Object(root, "rate_limits");
        var windows = new List<QuotaWindow>(2);
        AddWindow(windows, ProviderPayload.Object(limits, "five_hour"), QuotaSlot.FiveHour, observation);
        AddWindow(windows, ProviderPayload.Object(limits, "seven_day"), QuotaSlot.Weekly, observation);
        return windows;
    }

    private static void AddWindow(List<QuotaWindow> windows, JsonElement element, QuotaSlot slot,
        DateTimeOffset observation)
    {
        var used = ProviderPayload.Number(element, "used_percentage", 100);
        var reset = ProviderPayload.UnixReset(element, "resets_at");
        if (used is { } percentage && !(reset <= observation))
            windows.Add(slot.Window(100 - percentage, reset));
    }
}

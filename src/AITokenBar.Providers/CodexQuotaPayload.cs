using System.Text.Json;
using AITokenBar.Core.Providers;

namespace AITokenBar.Providers;

public static class CodexQuotaPayload
{
    public static QuotaPayloadResult Parse(ReadOnlyMemory<byte> payload, DateTimeOffset observation) =>
        ProviderPayload.Parse(payload, ProviderId.Codex, observation, Read);

    internal static QuotaPayloadResult ReadResult(JsonElement result, DateTimeOffset observation) =>
        ProviderPayload.ReadResult(result, ProviderId.Codex, observation, Read);

    private static IReadOnlyList<QuotaWindow> Read(JsonElement root, DateTimeOffset observation)
    {
        var legacy = ProviderPayload.Object(root, "rateLimits");
        if (legacy.ValueKind == JsonValueKind.Undefined)
            throw new JsonException();

        var byId = ProviderPayload.Object(root, "rateLimitsByLimitId");
        var limits = byId.ValueKind == JsonValueKind.Object
            ? ProviderPayload.Object(byId, "codex")
            : legacy;
        var limitId = ProviderPayload.String(limits, "limitId");
        if (limitId is not null and not "codex")
            return [];

        var primary = ProviderPayload.Object(limits, "primary");
        var secondary = ProviderPayload.Object(limits, "secondary");
        var primarySlot = ReadSlot(primary);
        var secondarySlot = ReadSlot(secondary);
        if (primarySlot is not null && primarySlot == secondarySlot)
            throw new JsonException();

        var first = ReadWindow(primary, primarySlot, observation);
        var second = ReadWindow(secondary, secondarySlot, observation);
        if (first is null)
            return second is null ? [] : [second];
        if (second is null)
            return [first];
        return first.Duration < second.Duration ? [first, second] : [second, first];
    }

    private static QuotaSlot? ReadSlot(JsonElement element) =>
        ProviderPayload.Integer(element, "windowDurationMins") switch
        {
            300 => QuotaSlot.FiveHour,
            10080 => QuotaSlot.Weekly,
            _ => null
        };

    private static QuotaWindow? ReadWindow(JsonElement element, QuotaSlot? slot, DateTimeOffset observation)
    {
        if (slot is not { } knownSlot)
            return null;

        var used = ProviderPayload.Integer(element, "usedPercent");
        if (used is not (>= 0 and <= 100))
            throw new JsonException();

        var reset = ProviderPayload.UnixReset(element, "resetsAt");
        return reset <= observation ? null : knownSlot.Window(100 - used.Value, reset);
    }
}

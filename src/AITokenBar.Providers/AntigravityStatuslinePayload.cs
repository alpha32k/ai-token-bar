using System.Globalization;
using System.Text.Json;
using AITokenBar.Core.Providers;

namespace AITokenBar.Providers;

public static class AntigravityStatuslinePayload
{
    public static QuotaPayloadResult Parse(ReadOnlyMemory<byte> payload, DateTimeOffset observation) =>
        ProviderPayload.Parse(payload, ProviderId.Antigravity, observation, Read);

    private static IReadOnlyList<QuotaWindow> Read(JsonElement root, DateTimeOffset observation)
    {
        var quota = ProviderPayload.Object(root, "quota");
        var bucket = ProviderPayload.Object(quota, "gemini-weekly");
        if (bucket.ValueKind == JsonValueKind.Undefined)
            return [];

        if (bucket.TryGetProperty("disabled", out var disabled))
        {
            if (disabled.ValueKind == JsonValueKind.True)
                return [];
            if (disabled.ValueKind != JsonValueKind.False)
                throw new JsonException();
        }

        var fraction = ProviderPayload.Number(bucket, "remaining_fraction", 1);
        var reset = ReadReset(bucket);
        return fraction is not { } remaining || reset <= observation
            ? []
            : [QuotaSlot.GeminiWeekly.Window(100 * remaining, reset)];
    }

    private static DateTimeOffset? ReadReset(JsonElement bucket)
    {
        var reset = ProviderPayload.String(bucket, "reset_time");
        if (reset is null)
            return null;

        var value = reset.AsSpan();
        var hasUtcSuffix = value.EndsWith("Z", StringComparison.Ordinal);
        var hasOffset = value.Length >= 25 && value[^6] is '+' or '-' && value[^3] == ':';
        if (hasUtcSuffix || hasOffset)
        {
            if (DateTimeOffset.TryParseExact(value, "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal, out var instant))
                return instant;
        }

        throw new JsonException();
    }
}

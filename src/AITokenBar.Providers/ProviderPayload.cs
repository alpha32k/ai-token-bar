using System.Text.Json;
using System.Text.Unicode;
using AITokenBar.Core.Providers;

namespace AITokenBar.Providers;

internal static class ProviderPayload
{
    internal const int MaximumPayloadBytes = 128 * 1024;
    private static readonly JsonDocumentOptions Options = new()
    {
        AllowDuplicateProperties = false,
        MaxDepth = 16
    };

    internal static QuotaPayloadResult Parse(ReadOnlyMemory<byte> payload, ProviderId provider,
        DateTimeOffset observation, Func<JsonElement, DateTimeOffset, IReadOnlyList<QuotaWindow>> read)
    {
        if (payload.Length is 0 or > MaximumPayloadBytes || !Utf8.IsValid(payload.Span))
            return default;

        try
        {
            using var document = JsonDocument.Parse(payload, Options);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return default;

            return ReadResult(document.RootElement, provider, observation, read);
        }
        catch (JsonException)
        {
            return default;
        }
        catch (InvalidOperationException)
        {
            // Escaped JSON names and strings can contain unpaired UTF-16 surrogates.
            return default;
        }
        catch (ArgumentOutOfRangeException)
        {
            return default;
        }
    }

    internal static QuotaPayloadResult ReadResult(JsonElement root, ProviderId provider, DateTimeOffset observation,
        Func<JsonElement, DateTimeOffset, IReadOnlyList<QuotaWindow>> read)
    {
        var observedAtUtc = observation.ToUniversalTime();
        var windows = read(root, observedAtUtc);
        return windows.Count == 0
            ? new(QuotaPayloadStatus.NoData)
            : new(QuotaPayloadStatus.Sample, new ProviderSnapshot(provider, observedAtUtc, windows));
    }

    internal static JsonElement Optional(JsonElement parent, string name, JsonValueKind kind)
    {
        if (parent.ValueKind == JsonValueKind.Undefined || !parent.TryGetProperty(name, out var value) ||
            value.ValueKind == JsonValueKind.Null)
            return default;

        return value.ValueKind == kind ? value : throw new JsonException();
    }

    internal static JsonElement Object(JsonElement parent, string name) => Optional(parent, name, JsonValueKind.Object);

    internal static string? String(JsonElement parent, string name)
    {
        var value = Optional(parent, name, JsonValueKind.String);
        if (value.ValueKind == JsonValueKind.Undefined)
            return null;

        return value.GetString();
    }

    internal static long? Integer(JsonElement parent, string name)
    {
        var value = Optional(parent, name, JsonValueKind.Number);
        if (value.ValueKind == JsonValueKind.Undefined)
            return null;

        return value.TryGetInt64(out var integer) ? integer : throw new JsonException();
    }

    internal static double? Number(JsonElement parent, string name, double maximum)
    {
        var value = Optional(parent, name, JsonValueKind.Number);
        if (value.ValueKind == JsonValueKind.Undefined)
            return null;

        return value.TryGetDouble(out var number) && double.IsFinite(number) && number >= 0 && number <= maximum
            ? number
            : throw new JsonException();
    }

    internal static DateTimeOffset? UnixReset(JsonElement parent, string name) =>
        Integer(parent, name) is { } seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
}

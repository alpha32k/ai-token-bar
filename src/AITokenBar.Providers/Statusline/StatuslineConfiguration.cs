using System.Buffers;
using System.Text.Json;
using System.Text.Unicode;

namespace AITokenBar.Providers.Statusline;

public sealed record StatuslineConfigurationPlan(byte[] Settings, byte[] OwnedSetting);

// Pure transform for a consented configuration owner. The caller owns file coordination and policy checks.
public static class StatuslineConfiguration
{
    private const int MaximumSettingsBytes = 1024 * 1024;
    private const int MaximumOwnedSettingBytes = 4096;
    private const string Key = "statusLine";
    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 32 };

    public static StatuslineConfigurationPlan? Prepare(ReadOnlyMemory<byte> settings,
        ReadOnlyMemory<byte> proposedSetting, bool consentGranted)
    {
        if (!consentGranted || !ValidBytes(settings, MaximumSettingsBytes) ||
            !ValidBytes(proposedSetting, MaximumOwnedSettingBytes))
            return null;

        try
        {
            using var configuration = JsonDocument.Parse(settings, Options);
            using var proposal = JsonDocument.Parse(proposedSetting, Options);
            var root = configuration.RootElement;
            var setting = proposal.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty(Key, out _) ||
                setting.ValueKind != JsonValueKind.Object ||
                !setting.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String ||
                !type.ValueEquals("command") ||
                !setting.TryGetProperty("command", out var command) || command.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(command.GetString()))
                return null;

            var updated = WriteSettings(root, setting);
            return updated is null ? null : new StatuslineConfigurationPlan(updated, proposedSetting.ToArray());
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public static byte[]? Remove(ReadOnlyMemory<byte> settings, ReadOnlyMemory<byte> ownedSetting)
    {
        if (!ValidBytes(settings, MaximumSettingsBytes) || !ValidBytes(ownedSetting, MaximumOwnedSettingBytes))
            return null;

        try
        {
            using var configuration = JsonDocument.Parse(settings, Options);
            using var original = JsonDocument.Parse(ownedSetting, Options);
            var root = configuration.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(Key, out var current) ||
                current.ValueKind != JsonValueKind.Object || !JsonElement.DeepEquals(current, original.RootElement))
                return null;

            return WriteSettings(root, null);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool ValidBytes(ReadOnlyMemory<byte> data, int maximum) =>
        data.Length > 0 && data.Length <= maximum && Utf8.IsValid(data.Span);

    private static byte[]? WriteSettings(JsonElement root, JsonElement? replacement)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        foreach (var property in root.EnumerateObject())
        {
            if (!property.NameEquals(Key))
                property.WriteTo(writer);
        }
        if (replacement is { } setting)
        {
            writer.WritePropertyName(Key);
            setting.WriteTo(writer);
        }
        writer.WriteEndObject();
        writer.Flush();
        return buffer.WrittenCount <= MaximumSettingsBytes ? buffer.WrittenSpan.ToArray() : null;
    }
}

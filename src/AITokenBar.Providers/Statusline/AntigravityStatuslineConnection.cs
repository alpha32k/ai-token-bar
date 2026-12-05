using System.Text.Json;
using System.Text.Unicode;
using AITokenBar.Core.Providers;

namespace AITokenBar.Providers.Statusline;

public sealed class AntigravityStatuslineConnection
{
    private const int MaximumSettingBytes = 4096;
    private static readonly JsonDocumentOptions JsonOptions = new() { AllowDuplicateProperties = false, MaxDepth = 8 };
    private readonly byte[] ownedSetting;

    private AntigravityStatuslineConnection(PassiveStatuslineProvider listener, byte[] ownedSetting)
    {
        Listener = listener;
        this.ownedSetting = ownedSetting;
    }

    public PassiveStatuslineProvider Listener { get; }
    public ReadOnlyMemory<byte> OwnedSetting => ownedSetting;

    // Test-only transforms on synthetic settings. These methods never commit a provider file.
    public byte[]? PrepareSettings(ReadOnlyMemory<byte> settings) =>
        StatuslineConfiguration.Prepare(settings, ownedSetting, consentGranted: true)?.Settings;

    public byte[]? RestoreSettings(ReadOnlyMemory<byte> settings) =>
        StatuslineConfiguration.Remove(settings, ownedSetting);

    // A present setting includes disabled or explicit null settings. Preserve all such settings.
    public static AntigravityStatuslineConnection? Prepare(string bridgePath, ReadOnlyMemory<byte>? currentStatusline,
        StatuslinePilotApproval approval, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (!approval.AllowsPreparation || currentStatusline.HasValue)
            return null;

        var listener = new PassiveStatuslineProvider(ProviderId.Antigravity, clock);
        var command = StatuslineWindowsCommand.Create(listener.Id, StatuslineShell.CommandPrompt, bridgePath,
            listener.Channel);
        return command is null ? null : new(listener, JsonSerializer.SerializeToUtf8Bytes(new
        {
            type = "command",
            command,
            stack_with_default = true
        }));
    }

    // Compare only the extracted statusLine value. The caller controls file ownership and commit.
    public bool OwnsSetting(ReadOnlyMemory<byte> currentSetting)
    {
        if (currentSetting.Length is 0 or > MaximumSettingBytes || !Utf8.IsValid(currentSetting.Span))
            return false;

        try
        {
            using var current = JsonDocument.Parse(currentSetting, JsonOptions);
            using var expected = JsonDocument.Parse(ownedSetting, JsonOptions);
            return JsonElement.DeepEquals(current.RootElement, expected.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

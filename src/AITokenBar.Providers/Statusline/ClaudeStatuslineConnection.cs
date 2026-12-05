using System.Text.Json;
using AITokenBar.Core.Providers;

namespace AITokenBar.Providers.Statusline;

public sealed class ClaudeStatuslineConnection
{
    private ClaudeStatuslineConnection(PassiveStatuslineProvider listener, byte[] settings)
    {
        Listener = listener;
        SessionSettings = settings;
    }

    public PassiveStatuslineProvider Listener { get; }
    // Supply this as Claude Code's one-session --settings override from a disposable location.
    public ReadOnlyMemory<byte> SessionSettings { get; }

    public static ClaudeStatuslineConnection? Prepare(string bridgePath, StatuslineShell shell,
        StatuslinePilotApproval approval, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (!approval.AllowsPreparation)
            return null;

        var listener = new PassiveStatuslineProvider(ProviderId.ClaudeCode, clock);
        var command = StatuslineWindowsCommand.Create(listener.Id, shell, bridgePath, listener.Channel);
        return command is null ? null : new(listener, JsonSerializer.SerializeToUtf8Bytes(new
        {
            statusLine = new { type = "command", command }
        }));
    }
}

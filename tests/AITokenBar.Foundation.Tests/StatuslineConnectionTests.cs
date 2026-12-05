using System.IO;
using System.Text;
using System.Text.Json;
using AITokenBar.Core.Providers;
using AITokenBar.Providers.Statusline;

namespace AITokenBar.Foundation.Tests;

internal static class StatuslineConnectionTests
{
    private const string Bridge = @"C:\Pilot Fixtures\AITokenBar.StatuslineBridge.exe";
    private static readonly StatuslinePilotApproval Approved = new(true, true, true, true, true);

    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(ClaudePlanUsesOnlyTemporaryStatusline), ClaudePlanUsesOnlyTemporaryStatusline),
        (nameof(AntigravityPlanStacksAndRemovesOnlyTheOwnedSetting), AntigravityPlanStacksAndRemovesOnlyTheOwnedSetting),
        (nameof(PassivePlansRequireAllChecks), PassivePlansRequireAllChecks),
        (nameof(IndependentPlansForwardAndRotateChannels), IndependentPlansForwardAndRotateChannels)
    ];

    private static Task ClaudePlanUsesOnlyTemporaryStatusline()
    {
        foreach (var shell in new[] { StatuslineShell.GitBash, StatuslineShell.PowerShell })
        {
            var connection = ClaudeStatuslineConnection.Prepare(Bridge, shell, Approved);
            Assert.True(connection is not null);
            Assert.Equal(ProviderId.ClaudeCode, connection!.Listener.Id);
            using var json = JsonDocument.Parse(connection.SessionSettings);
            var root = json.RootElement;
            Assert.Equal(1, root.EnumerateObject().Count());
            var setting = root.GetProperty("statusLine");
            Assert.Equal("command", setting.GetProperty("type").GetString());
            Assert.Equal(StatuslineWindowsCommand.Create(ProviderId.ClaudeCode, shell, Bridge, connection.Listener.Channel),
                setting.GetProperty("command").GetString());
            Assert.Equal(2, setting.EnumerateObject().Count());
        }
        return Task.CompletedTask;
    }

    private static Task AntigravityPlanStacksAndRemovesOnlyTheOwnedSetting()
    {
        var connection = AntigravityStatuslineConnection.Prepare(Bridge, null, Approved);
        Assert.True(connection is not null);
        Assert.Equal(ProviderId.Antigravity, connection!.Listener.Id);
        using var json = JsonDocument.Parse(connection.OwnedSetting);
        Assert.True(json.RootElement.GetProperty("stack_with_default").GetBoolean());
        Assert.Equal(StatuslineWindowsCommand.Create(ProviderId.Antigravity, StatuslineShell.CommandPrompt,
            Bridge, connection.Listener.Channel), json.RootElement.GetProperty("command").GetString());
        Assert.True(connection.OwnsSetting(connection.OwnedSetting));
        ReadOnlyMemory<byte> changed = """{"type":"command","command":"existing","stack_with_default":true}"""u8.ToArray();
        Assert.True(!connection.OwnsSetting(changed));
        var original = """{"appearance":"system"}"""u8.ToArray();
        byte[] settings = connection.PrepareSettings(original)
            ?? throw new InvalidOperationException("Unable to prepare fixture settings.");
        Assert.True(connection.PrepareSettings(settings) is null);
        var restored = connection.RestoreSettings(settings)
            ?? throw new InvalidOperationException("Unable to restore fixture settings.");
        using var restoredJson = JsonDocument.Parse(restored);
        Assert.Equal("system", restoredJson.RootElement.GetProperty("appearance").GetString());
        Assert.Equal(1, restoredJson.RootElement.EnumerateObject().Count());
        Assert.True(connection.RestoreSettings("""{"statusLine":{"type":"command","command":"modified"}}"""u8.ToArray()) is null);
        Assert.True(AntigravityStatuslineConnection.Prepare(Bridge, changed, Approved) is null);
        Assert.True(AntigravityStatuslineConnection.Prepare(Bridge, "null"u8.ToArray(), Approved) is null);
        return Task.CompletedTask;
    }

    private static Task PassivePlansRequireAllChecks()
    {
        foreach (var approval in new[]
        {
            Approved with { UserConsented = false },
            Approved with { ProviderPolicyAllows = false },
            Approved with { IsolatedSession = false },
            Approved with { PreservesExistingStatusline = false },
            Approved with { BridgeVerified = false }
        })
        {
            Assert.True(ClaudeStatuslineConnection.Prepare(Bridge, StatuslineShell.GitBash, approval) is null);
            Assert.True(AntigravityStatuslineConnection.Prepare(Bridge, null, approval) is null);
        }
        Assert.True(ClaudeStatuslineConnection.Prepare(Bridge, StatuslineShell.CommandPrompt, Approved) is null);
        Assert.True(AntigravityStatuslineConnection.Prepare(@"C:\%TEMP%\AITokenBar.StatuslineBridge.exe", null, Approved) is null);
        return Task.CompletedTask;
    }

    private static async Task IndependentPlansForwardAndRotateChannels()
    {
        var claude = ClaudeStatuslineConnection.Prepare(Bridge, StatuslineShell.GitBash, Approved)!.Listener;
        var antigravity = AntigravityStatuslineConnection.Prepare(Bridge, null, Approved)!.Listener;
        Assert.True(claude.Channel != antigravity.Channel);
        await Task.WhenAll(
            ObserveAsync(claude, """{"rate_limits":{"five_hour":{"used_percentage":23}}}""", 77),
            ObserveAsync(antigravity, """{"quota":{"gemini-weekly":{"remaining_fraction":0.51}}}""", 51));
        var next = ClaudeStatuslineConnection.Prepare(Bridge, StatuslineShell.GitBash, Approved)!.Listener;
        Assert.True(next.Channel != claude.Channel);

        static async Task ObserveAsync(PassiveStatuslineProvider listener, string fixture, double expected)
        {
            using var stop = new CancellationTokenSource();
            var received = new TaskCompletionSource<ProviderSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
            listener.SnapshotReceived += (_, sample) => received.TrySetResult(sample);
            var listening = listener.ListenAsync(stop.Token);
            try
            {
                using var input = new MemoryStream(Encoding.UTF8.GetBytes(fixture));
                await StatuslineCallback.ForwardAsync(listener.Id, listener.Channel, input, TimeProvider.System, stop.Token);
                var snapshot = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(listener.Id, snapshot.Provider);
                Assert.Equal<double?>(expected, snapshot.Windows.Single().RemainingPercent);
            }
            finally
            {
                await stop.CancelAsync();
                await listening.WaitAsync(TimeSpan.FromSeconds(5));
            }
            Assert.Equal(ProviderAvailability.Unconnected, await listener.CheckAvailabilityAsync(CancellationToken.None));
        }
    }
}

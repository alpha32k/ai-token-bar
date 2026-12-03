using System.IO;
using System.Text;
using AITokenBar.Core.Providers;
using AITokenBar.Providers.Statusline;

namespace AITokenBar.Foundation.Tests;

internal static class StatuslineCallbackTests
{
    private static readonly DateTimeOffset Observation = ProviderContractTests.Observation;
    private static readonly TimeProvider Clock = new FixedClock();

    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(CallbackForwardsOnlyAllowedQuota), CallbackForwardsOnlyAllowedQuota),
        (nameof(CallbackDropsUnusableAndOversizedStdin), CallbackDropsUnusableAndOversizedStdin),
        (nameof(CallbackOnlyAcceptsPassiveProviders), CallbackOnlyAcceptsPassiveProviders),
        (nameof(PassiveProviderStopsAndRotatesChannel), PassiveProviderStopsAndRotatesChannel),
        (nameof(StatuslineConfigurationPreservesOtherSettings), StatuslineConfigurationPreservesOtherSettings),
        (nameof(StatuslineConfigurationDeclinesConflict), StatuslineConfigurationDeclinesConflict)
    ];

    private static async Task CallbackForwardsOnlyAllowedQuota()
    {
        var channel = Guid.NewGuid();
        using var listener = LocalStatuslinePipe.Listen(channel);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var receive = listener.ReceiveAsync(ProviderId.ClaudeCode, Clock, deadline.Token);
        using var input = Bytes("""
            {"session_id":"not transmitted","rate_limits":{"five_hour":{"used_percentage":20}}}
            """);
        await StatuslineCallback.ForwardAsync(ProviderId.ClaudeCode, channel, input, Clock, deadline.Token);
        var snapshot = await receive;
        Assert.Equal<double?>(80, snapshot!.Windows.Single().RemainingPercent);
        Assert.Equal(Observation, snapshot.ObservedAtUtc);
    }

    private static async Task CallbackDropsUnusableAndOversizedStdin()
    {
        var channel = Guid.NewGuid();
        using var listener = LocalStatuslinePipe.Listen(channel);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var receive = listener.ReceiveAsync(ProviderId.Antigravity, Clock, deadline.Token);
        var text = """{"quota":{"gemini-weekly":{"remaining_fraction":0.2}}}""";
        foreach (var value in new[] { "{}", "invalid", text.PadRight(128 * 1024 + 1) })
        {
            using var input = Bytes(value);
            await StatuslineCallback.ForwardAsync(ProviderId.Antigravity, channel, input, Clock, deadline.Token);
            Assert.True(!receive.IsCompleted);
        }

        using var valid = Bytes(text.PadRight(128 * 1024));
        await StatuslineCallback.ForwardAsync(ProviderId.Antigravity, channel, valid, Clock, deadline.Token);
        Assert.Equal<double?>(20, (await receive)!.Windows.Single().RemainingPercent);
    }

    private static async Task CallbackOnlyAcceptsPassiveProviders()
    {
        using var input = Bytes("{\"rateLimits\":{}}");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await StatuslineCallback.ForwardAsync(ProviderId.Codex, Guid.NewGuid(), input, Clock, deadline.Token);
        Assert.Equal(0L, input.Position);
    }

    private static async Task PassiveProviderStopsAndRotatesChannel()
    {
        var provider = new PassiveStatuslineProvider(ProviderId.Antigravity, Clock);
        var observed = new TaskCompletionSource<ProviderSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.SnapshotReceived += (_, sample) => observed.TrySetResult(sample);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var listenerLifetime = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        Assert.Equal(ProviderAvailability.Unconnected, await provider.CheckAvailabilityAsync(deadline.Token));
        var listen = provider.ListenAsync(listenerLifetime.Token);
        try
        {
            Assert.Equal(ProviderAvailability.Available, await provider.CheckAvailabilityAsync(deadline.Token));
            Assert.Equal(ProviderRefreshStatus.NoSample, (await provider.RefreshAsync(deadline.Token)).Status);
            Assert.True(!observed.Task.IsCompleted);
            using var input = Bytes("""{"quota":{"gemini-weekly":{"remaining_fraction":0.33}}}""");
            await StatuslineCallback.ForwardAsync(provider.Id, provider.Channel, input, Clock, deadline.Token);
            Assert.Equal<double?>(33, (await observed.Task.WaitAsync(deadline.Token)).Windows.Single().RemainingPercent);
        }
        finally
        {
            listenerLifetime.Cancel();
            await listen.WaitAsync(deadline.Token);
        }
        Assert.Equal(ProviderAvailability.Unconnected, await provider.CheckAvailabilityAsync(deadline.Token));
        Assert.True(new PassiveStatuslineProvider(provider.Id).Channel != provider.Channel);
    }

    private static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    private static Task StatuslineConfigurationPreservesOtherSettings()
    {
        var original = """{"theme":"dark","unrelated":{"flag":true}}"""u8.ToArray();
        var setting = """{"type":"command","command":"synthetic"}"""u8.ToArray();
        var plan = StatuslineConfiguration.Prepare(original, setting, consentGranted: true);
        Assert.True(plan is not null);
        var disconnected = StatuslineConfiguration.Remove(plan!.Settings, plan.OwnedSetting);
        Assert.True(disconnected is not null);
        using var document = System.Text.Json.JsonDocument.Parse(disconnected!);
        Assert.Equal("dark", document.RootElement.GetProperty("theme").GetString());
        Assert.True(document.RootElement.GetProperty("unrelated").GetProperty("flag").GetBoolean());
        Assert.True(!document.RootElement.TryGetProperty("statusLine", out _));
        return Task.CompletedTask;
    }

    private static Task StatuslineConfigurationDeclinesConflict()
    {
        var setting = """{"type":"command","command":"synthetic"}"""u8.ToArray();
        Assert.True(StatuslineConfiguration.Prepare("{}"u8.ToArray(), setting, consentGranted: false) is null);
        foreach (var json in new[] { """{"statusLine":false}""", """{"statusLine":null}""",
                     """{"statusLine":{"command":"existing"}}""", """{"a":1,"a":2}""" })
        {
            Assert.True(StatuslineConfiguration.Prepare(Encoding.UTF8.GetBytes(json), setting, consentGranted: true)
                is null);
        }
        var created = StatuslineConfiguration.Prepare("{}"u8.ToArray(), setting, consentGranted: true)!;
        Assert.True(StatuslineConfiguration.Remove("""{"statusLine":{"command":"replacement"}}"""u8.ToArray(),
            created.OwnedSetting) is null);
        return Task.CompletedTask;
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Observation;
    }
}

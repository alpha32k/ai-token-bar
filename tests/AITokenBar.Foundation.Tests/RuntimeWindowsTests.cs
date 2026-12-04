using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using AITokenBar.App.ViewModels;
using AITokenBar.App.Windows;
using AITokenBar.Core.Providers;
using AITokenBar.Core.Runtime;
using AITokenBar.Core.Settings;
using AITokenBar.Providers.Statusline;

namespace AITokenBar.Foundation.Tests;

internal static class RuntimeWindowsTests
{
    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(RuntimePublishesOnDispatcherAndLocalizesAlerts), RuntimePublishesOnDispatcherAndLocalizesAlerts),
        (nameof(RuntimeUsesReconnectToHandleOfflineResume), RuntimeUsesReconnectToHandleOfflineResume),
        (nameof(RuntimeDeduplicatesResumeDeliveredAfterReconnect), RuntimeDeduplicatesResumeDeliveredAfterReconnect),
        (nameof(RuntimeStopDiscardsPendingPresentation), RuntimeStopDiscardsPendingPresentation),
        (nameof(RuntimePresentsScopedStatuslineCallbacks), RuntimePresentsScopedStatuslineCallbacks),
        (nameof(RuntimeIsolatesUnavailableStatuslineChannel), RuntimeIsolatesUnavailableStatuslineChannel),
        (nameof(RuntimeClearsEndedPassiveScope), RuntimeClearsEndedPassiveScope)
    ];

    private static async Task RuntimePresentsScopedStatuslineCallbacks()
    {
        using var directory = new TemporarySettings();
        var foundation = new FoundationViewModel(directory.Open(), CultureInfo.GetCultureInfo("en"));
        await foundation.InitializeAsync();
        using var model = new NotchViewModel(foundation);
        var claude = new PassiveStatuslineProvider(ProviderId.ClaudeCode);
        var antigravity = new PassiveStatuslineProvider(ProviderId.Antigravity);
        var events = new ConcurrentQueue<Action>();
        var runtime = new ProviderRuntime([claude, antigravity], events.Enqueue);
        var claudeCard = model.Providers.Single(card => card.State.Provider == claude.Id);
        var antigravityCard = model.Providers.Single(card => card.State.Provider == antigravity.Id);
        runtime.Start(model, (_, _) => { }, online: true);
        try
        {
            await WaitUntilAsync(() => Available(claude) && Available(antigravity));
            await Forward(claude.Id, antigravity.Channel, """{"rate_limits":{"five_hour":{"used_percentage":31}}}""");
            await Forward(antigravity.Id, antigravity.Channel, """{"quota":{"gemini-weekly":{"remaining_fraction":0.52}}}""");
            await WaitUntilAsync(() =>
            {
                Dispatch(events);
                return antigravityCard.State.Status == ProviderStatus.Fresh;
            });
            Assert.Equal<double?>(52, antigravityCard.State.LastGood!.Windows.Single().RemainingPercent);
            Assert.Equal<ProviderSnapshot?>(null, claudeCard.State.LastGood);

            await Forward(claude.Id, claude.Channel, """{"rate_limits":{"five_hour":{"used_percentage":31}}}""");
            await WaitUntilAsync(() =>
            {
                Dispatch(events);
                return claudeCard.State.Status == ProviderStatus.Fresh;
            });
            Assert.Equal<double?>(69, claudeCard.State.LastGood!.Windows.Single().RemainingPercent);
        }
        finally
        {
            await runtime.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.True(!Available(claude) && !Available(antigravity));

        static bool Available(PassiveStatuslineProvider provider) =>
            provider.CheckAvailabilityAsync(CancellationToken.None).Result == ProviderAvailability.Available;

        static async Task Forward(ProviderId provider, Guid channel, string fixture)
        {
            using var input = new MemoryStream(Encoding.UTF8.GetBytes(fixture));
            await StatuslineCallback.ForwardAsync(provider, channel, input, TimeProvider.System, CancellationToken.None);
        }
    }

    private static async Task RuntimeIsolatesUnavailableStatuslineChannel()
    {
        using var directory = new TemporarySettings();
        var foundation = new FoundationViewModel(directory.Open(), CultureInfo.GetCultureInfo("en"));
        using var model = new NotchViewModel(foundation);
        var blocked = new PassiveStatuslineProvider(ProviderId.ClaudeCode);
        var active = new PassiveStatuslineProvider(ProviderId.Antigravity);
        using var occupied = LocalStatuslinePipe.Listen(blocked.Channel);
        var events = new ConcurrentQueue<Action>();
        var runtime = new ProviderRuntime([blocked, active], events.Enqueue);
        var blockedCard = model.Providers.Single(card => card.State.Provider == blocked.Id);
        var activeCard = model.Providers.Single(card => card.State.Provider == active.Id);
        runtime.Start(model, (_, _) => { }, online: true);
        try
        {
            await WaitUntilAsync(() =>
            {
                Dispatch(events);
                return activeCard.State.Status == ProviderStatus.Waiting;
            });
            Assert.Equal(ProviderStatus.Unconnected, blockedCard.State.Status);
            Assert.Equal<ProviderSnapshot?>(null, blockedCard.State.LastGood);
            Assert.True(await LocalStatuslinePipe.SendAsync(active.Channel,
                new ProviderSnapshot(active.Id, DateTimeOffset.UtcNow,
                    [new("gemini-weekly", "QuotaGeminiWeekly", 52, null, TimeSpan.FromDays(7))]),
                CancellationToken.None));
            await WaitUntilAsync(() =>
            {
                Dispatch(events);
                return activeCard.State.Status == ProviderStatus.Fresh;
            });
        }
        finally
        {
            await runtime.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task RuntimeClearsEndedPassiveScope()
    {
        var claude = new PassiveStatuslineProvider(ProviderId.ClaudeCode);
        var antigravity = new PassiveStatuslineProvider(ProviderId.Antigravity);
        var coordinator = new ProviderRefreshCoordinator([claude, antigravity]);
        using var stop = new CancellationTokenSource();
        var loop = coordinator.RunAsync(stop.Token);
        try
        {
            var claudeSample = new ProviderSnapshot(claude.Id, DateTimeOffset.UtcNow,
                [new("five-hour", "QuotaFiveHour", 61, null, TimeSpan.FromHours(5))]);
            var originalGeneration = coordinator.GetState(claude.Id).Generation;
            Assert.True(await LocalStatuslinePipe.SendAsync(claude.Channel, claudeSample, stop.Token));
            await WaitUntilAsync(() => coordinator.GetState(claude.Id).Status == ProviderStatus.Fresh);

            coordinator.ClearAccount(claude.Id);
            Assert.Equal(ProviderStatus.Unconnected, coordinator.GetState(claude.Id).Status);
            Assert.Equal<ProviderSnapshot?>(null, coordinator.GetState(claude.Id).LastGood);
            await WaitUntilAsync(() => claude.CheckAvailabilityAsync(stop.Token).Result == ProviderAvailability.Unconnected);
            Assert.True(!await LocalStatuslinePipe.SendAsync(claude.Channel, claudeSample, stop.Token));
            Assert.True(!coordinator.AcceptPassiveSnapshot(claudeSample, originalGeneration));
            await coordinator.RefreshAsync(RefreshTrigger.Manual, claude.Id, stop.Token);
            Assert.Equal(ProviderStatus.Unconnected, coordinator.GetState(claude.Id).Status);

            Assert.True(await LocalStatuslinePipe.SendAsync(antigravity.Channel,
                new ProviderSnapshot(antigravity.Id, DateTimeOffset.UtcNow,
                    [new("gemini-weekly", "QuotaGeminiWeekly", 48, null, TimeSpan.FromDays(7))]), stop.Token));
            await WaitUntilAsync(() => coordinator.GetState(antigravity.Id).Status == ProviderStatus.Fresh);
        }
        finally
        {
            await stop.CancelAsync();
            await loop.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task RuntimePublishesOnDispatcherAndLocalizesAlerts()
    {
        using var directory = new TemporarySettings();
        var foundation = new FoundationViewModel(directory.Open(), CultureInfo.GetCultureInfo("en"));
        await foundation.InitializeAsync();
        await foundation.ApplySettingsAsync(foundation.Settings with { LowQuotaEnabled = true, QuotaDisplay = QuotaDisplay.Used });
        using var model = new NotchViewModel(foundation);
        var source = new SyntheticPullProvider();
        var events = new ConcurrentQueue<Action>();
        var notices = new List<(string Title, string Message)>();
        var runtime = new ProviderRuntime([source], events.Enqueue);
        runtime.Start(model, (title, text) => notices.Add((title, text)), online: true);
        try
        {
            await WaitUntilAsync(() => events.Count >= 2);
            Assert.Equal(ProviderStatus.Unconnected, model.Providers[0].State.Status);
            Dispatch(events);
            Assert.Equal(ProviderStatus.Fresh, model.Providers[0].State.Status);
            Assert.Equal(1, notices.Count);
            Assert.Equal("Low quota", notices[0].Title);
            Assert.Equal("Codex · 5-hour limit · 8% remaining", notices[0].Message);

            source.Percent = 20;
            await runtime.ManualRefreshAsync(source.Id);
            Dispatch(events);
            await foundation.ApplySettingsAsync(foundation.Settings with { Language = AppLanguage.Turkish });
            source.Percent = 9;
            await runtime.ManualRefreshAsync(source.Id);
            Dispatch(events);
            Assert.Equal(2, notices.Count);
            Assert.Equal("Düşük kota", notices[1].Title);
            Assert.Equal("Codex · 5 saatlik kota · %9 kaldı", notices[1].Message);
        }
        finally
        {
            await runtime.StopAsync();
        }
    }

    private static async Task RuntimeUsesReconnectToHandleOfflineResume()
    {
        using var directory = new TemporarySettings();
        var foundation = new FoundationViewModel(directory.Open(), CultureInfo.GetCultureInfo("en"));
        using var model = new NotchViewModel(foundation);
        var source = new SyntheticPullProvider();
        var clock = new ManualClock();
        var runtime = new ProviderRuntime([source], action => action(), clock);
        runtime.Start(model, (_, _) => { }, online: false);
        try
        {
            await runtime.ResumeAsync(online: false);
            Assert.Equal(0, source.ReadCount);
            await runtime.ResumeAsync(online: true);
            await runtime.NetworkChangedAsync(online: true);
            Assert.Equal(1, source.ReadCount);
            clock.Advance(2);
            await runtime.ResumeAsync(online: true);
            Assert.Equal(2, source.ReadCount);
            await runtime.PanelOpenedAsync();
            Assert.Equal(2, source.ReadCount);
        }
        finally
        {
            await runtime.StopAsync();
        }
    }

    private static async Task RuntimeDeduplicatesResumeDeliveredAfterReconnect()
    {
        using var directory = new TemporarySettings();
        var foundation = new FoundationViewModel(directory.Open(), CultureInfo.GetCultureInfo("en"));
        using var model = new NotchViewModel(foundation);
        var clock = new ManualClock();
        var source = new SyntheticPullProvider();
        var runtime = new ProviderRuntime([source], action => action(), clock);
        runtime.Start(model, (_, _) => { }, online: false);
        try
        {
            await runtime.NetworkChangedAsync(online: true);
            Assert.Equal(1, source.ReadCount);
            await runtime.ResumeAsync(online: true);
            Assert.Equal(1, source.ReadCount);
            clock.Advance(2);
            await runtime.ResumeAsync(online: true);
            Assert.Equal(2, source.ReadCount);
        }
        finally
        {
            await runtime.StopAsync();
        }
    }

    private static async Task RuntimeStopDiscardsPendingPresentation()
    {
        using var directory = new TemporarySettings();
        var foundation = new FoundationViewModel(directory.Open(), CultureInfo.GetCultureInfo("en"));
        using var model = new NotchViewModel(foundation);
        var source = new SyntheticPullProvider();
        var events = new ConcurrentQueue<Action>();
        var runtime = new ProviderRuntime([source], events.Enqueue);
        runtime.Start(model, (_, _) => throw new InvalidOperationException("A stopped runtime cannot notify."), online: true);
        await WaitUntilAsync(() => events.Count >= 2);
        await runtime.StopAsync();
        Dispatch(events);
        await runtime.ManualRefreshAsync(source.Id);
        Assert.Equal(1, source.ReadCount);
        Assert.Equal(ProviderStatus.Unconnected, model.Providers[0].State.Status);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition())
            await Task.Delay(5, timeout.Token);
    }

    private static void Dispatch(ConcurrentQueue<Action> events)
    {
        while (events.TryDequeue(out var action))
            action();
    }

    private sealed class SyntheticPullProvider : IQuotaProvider
    {
        private static readonly DateTimeOffset Epoch = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        private int reads;

        public ProviderId Id => ProviderId.Codex;
        public ProviderMode Mode => ProviderMode.Pull;
        public bool SupportsConnectionManagement => false;
        public int ReadCount => Volatile.Read(ref reads);
        public int Percent { get; set; } = 8;
        public event EventHandler<ProviderSnapshot>? SnapshotReceived { add { } remove { } }

        public ValueTask<ProviderAvailability> CheckAvailabilityAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(ProviderAvailability.Available);
        }

        public ValueTask<ProviderRefreshResult> RefreshAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var time = Epoch.AddSeconds(Interlocked.Increment(ref reads));
            return ValueTask.FromResult(ProviderRefreshResult.FromSnapshot(
                new ProviderSnapshot(Id, time, [new QuotaWindow("five-hour", "QuotaFiveHour", Percent)])));
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private long seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Interlocked.Read(ref seconds);
        public void Advance(int increment) => Interlocked.Add(ref seconds, increment);
    }
}

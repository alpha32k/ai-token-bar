using System.Collections.Concurrent;
using System.Globalization;
using AITokenBar.App.ViewModels;
using AITokenBar.App.Windows;
using AITokenBar.Core.Providers;
using AITokenBar.Core.Settings;

namespace AITokenBar.Foundation.Tests;

internal static class RuntimeWindowsTests
{
    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(RuntimePublishesOnDispatcherAndLocalizesAlerts), RuntimePublishesOnDispatcherAndLocalizesAlerts),
        (nameof(RuntimeUsesReconnectToHandleOfflineResume), RuntimeUsesReconnectToHandleOfflineResume),
        (nameof(RuntimeDeduplicatesResumeDeliveredAfterReconnect), RuntimeDeduplicatesResumeDeliveredAfterReconnect),
        (nameof(RuntimeStopDiscardsPendingPresentation), RuntimeStopDiscardsPendingPresentation)
    ];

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

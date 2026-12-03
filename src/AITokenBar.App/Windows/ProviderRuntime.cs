using System.ComponentModel;
using AITokenBar.App.ViewModels;
using AITokenBar.Core.Providers;
using AITokenBar.Core.Runtime;

namespace AITokenBar.App.Windows;

public sealed class ProviderRuntime
{
    private static readonly TimeSpan ResumeCoalescing = TimeSpan.FromSeconds(1);
    private readonly Lock gate = new();
    private readonly HashSet<ProviderId> providers;
    private readonly ProviderRefreshCoordinator coordinator;
    private readonly Action<Action> dispatch;
    private readonly LowQuotaAlertPolicy alerts = new();
    private readonly TimeProvider clock;
    private RuntimeSession? session;
    private Task stopped = Task.CompletedTask;
    private long? lastReconnect;
    private int refreshIntervalMinutes;
    private bool online;
    private bool started;

    public ProviderRuntime(IEnumerable<IQuotaProvider> providers, Action<Action> dispatch, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(dispatch);
        var source = providers.ToArray();
        this.providers = source.Select(provider => provider.Id).ToHashSet();
        this.clock = clock ?? TimeProvider.System;
        coordinator = new ProviderRefreshCoordinator(source, this.clock);
        this.dispatch = dispatch;
    }

    public bool HasProviders => providers.Count != 0;

    public void Start(NotchViewModel model, Action<string, string> showNotification, bool online)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(showNotification);
        if (!HasProviders)
            return;

        lock (gate)
        {
            if (started)
                throw new InvalidOperationException("The provider runtime has already started.");

            started = true;
            this.online = online;
            var current = new RuntimeSession(model, showNotification);
            Volatile.Write(ref session, current);
            model.PropertyChanged += ModelChanged;
            coordinator.StateChanged += ProviderChanged;
            refreshIntervalMinutes = model.Settings.RefreshIntervalMinutes;
            coordinator.SetRefreshInterval(refreshIntervalMinutes);
            _ = coordinator.SetOnlineAsync(online, current.Lifetime.Token);
            current.Scheduler = coordinator.RunAsync(current.Lifetime.Token);
        }
    }

    public Task ManualRefreshAsync(ProviderId? provider) => RefreshAsync(RefreshTrigger.Manual, provider);
    public Task PanelOpenedAsync() => RefreshAsync(RefreshTrigger.Hover);

    public Task NetworkChangedAsync(bool online)
    {
        lock (gate)
        {
            if (session is not { } current || this.online == online)
                return Task.CompletedTask;
            return SetOnlineAsync(current, online);
        }
    }

    public Task ResumeAsync(bool online)
    {
        lock (gate)
        {
            if (session is not { } current)
                return Task.CompletedTask;
            if (this.online != online)
                return SetOnlineAsync(current, online);

            if (!online || lastReconnect is { } reconnect && clock.GetElapsedTime(reconnect) < ResumeCoalescing)
                return Task.CompletedTask;

            return coordinator.RefreshAsync(RefreshTrigger.Resume, cancellationToken: current.Lifetime.Token);
        }
    }

    private Task SetOnlineAsync(RuntimeSession current, bool online)
    {
        this.online = online;
        lastReconnect = online ? clock.GetTimestamp() : null;
        return coordinator.SetOnlineAsync(online, current.Lifetime.Token);
    }

    public Task StopAsync()
    {
        lock (gate)
        {
            if (session is not { } current)
                return stopped;

            Volatile.Write(ref session, null);
            current.Model.PropertyChanged -= ModelChanged;
            coordinator.StateChanged -= ProviderChanged;
            stopped = StopSessionAsync(current);
            return stopped;
        }
    }

    private static async Task StopSessionAsync(RuntimeSession current)
    {
        try
        {
            await current.Lifetime.CancelAsync().ConfigureAwait(false);
        }
        finally
        {
            await current.Scheduler.ConfigureAwait(false);
            current.Lifetime.Dispose();
        }
    }

    private Task RefreshAsync(RefreshTrigger trigger, ProviderId? provider = null)
    {
        lock (gate)
        {
            return session is { } current && (provider is null || providers.Contains(provider.Value))
                ? coordinator.RefreshAsync(trigger, provider, current.Lifetime.Token) : Task.CompletedTask;
        }
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(NotchViewModel.Settings) || sender is not NotchViewModel model)
            return;

        lock (gate)
        {
            var interval = model.Settings.RefreshIntervalMinutes;
            if (session is not { } current || !ReferenceEquals(model, current.Model) || interval == refreshIntervalMinutes)
                return;
            refreshIntervalMinutes = interval;
            coordinator.SetRefreshInterval(interval);
        }
    }

    private void ProviderChanged(ProviderId provider)
    {
        if (Volatile.Read(ref session) is not { } current)
            return;

        dispatch(() =>
        {
            if (!ReferenceEquals(current, Volatile.Read(ref session)))
                return;
            var state = coordinator.GetState(provider);
            current.Model.PresentProvider(state);
            var settings = current.Model.Settings;
            foreach (var alert in alerts.Observe(state, settings.LowQuotaEnabled, settings.LowQuotaThresholdPercent))
                PresentAlert(current, alert);
        });
    }

    private static void PresentAlert(RuntimeSession current, LowQuotaAlert alert)
    {
        if (ProviderCardViewModel.WindowOrder(alert.Provider, alert.DisplayKey) < 0)
            return;

        var strings = current.Model.Strings;
        var title = strings["LowQuotaNoticeTitle"];
        var label = strings[alert.DisplayKey];
        if (ProviderCardViewModel.GroupKey(alert.DisplayKey) is { } group)
            label = string.Format(strings.Culture, strings["QuotaNoticeGroup"], strings[group], label);

        var rounded = Math.Round(alert.RemainingPercent, 1, MidpointRounding.AwayFromZero);
        var percent = (rounded / 100).ToString(rounded % 1 == 0 ? "P0" : "P1", strings.Culture);
        var message = string.Format(strings.Culture, strings["LowQuotaNoticeMessage"], strings[alert.Provider.ToString()], label, percent);
        current.ShowNotification(title, message);
    }

    private sealed record RuntimeSession(NotchViewModel Model, Action<string, string> ShowNotification)
    {
        public CancellationTokenSource Lifetime { get; } = new();
        public Task Scheduler { get; set; } = Task.CompletedTask;
    }
}

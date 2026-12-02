using System.ComponentModel;
using System.Reflection;
using AITokenBar.App.Localization;
using AITokenBar.App.Windows;
using AITokenBar.Core.Providers;
using AITokenBar.Core.Settings;

namespace AITokenBar.App.ViewModels;

public enum UpdateVisualState { Idle, Available, Confirming, Updating, Failed }

public sealed record SettingChoice(object Value, string Label);

public sealed class NotchViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly FoundationViewModel foundation;
    private readonly Action<ProviderId?>? refresh;
    private readonly Action<ProviderId, bool>? connection;
    private readonly Action? checkUpdates;
    private readonly Action? runUpdate;
    private readonly HashSet<Task> pendingSaves = [];
    private IReadOnlyList<DisplayArea> displays = [];
    private UpdateVisualState beforeConfirmation;
    private bool acceptingEdits = true;

    public NotchViewModel(FoundationViewModel foundation, Action<ProviderId?>? refresh = null,
        Action<ProviderId, bool>? connection = null, Action? checkUpdates = null, Action? runUpdate = null)
    {
        this.foundation = foundation;
        this.refresh = refresh;
        this.connection = connection;
        this.checkUpdates = checkUpdates;
        this.runUpdate = runUpdate;
        Providers = Enum.GetValues<ProviderId>().Select(id => new ProviderCardViewModel(id, foundation.Strings, refresh is not null)).ToArray();
        foundation.PropertyChanged += FoundationChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public AppSettings Settings => foundation.Settings;
    public AppStrings Strings => foundation.Strings;
    public IReadOnlyList<ProviderCardViewModel> Providers { get; }
    public string Version { get; } = typeof(NotchViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
    public string Developer => "alpha32k";
    public string License => "MIT";
    public string Repository => "alpha32k/ai-token-bar";
    public Uri RepositoryUrl { get; } = new("https://github.com/alpha32k/ai-token-bar");
    public Uri IssuesUrl { get; } = new("https://github.com/alpha32k/ai-token-bar/issues");
    public string? SettingsMessage => foundation.PersistenceStatus is SettingsStatus.Unavailable or SettingsStatus.UnsupportedVersion
        ? Strings["SettingsUnavailable"] : null;
    public bool CanRefresh => refresh is not null && Providers.Any(provider => provider.CanRefresh);
    public bool CanManageConnections => connection is not null;
    public bool CanCheckUpdates => checkUpdates is not null;
    public UpdateVisualState UpdateState { get; private set; }
    public bool IsUpdateHighlighted => UpdateState is UpdateVisualState.Available or UpdateVisualState.Confirming;
    public bool IsUpdating => UpdateState == UpdateVisualState.Updating;
    public ProviderCardViewModel? ConsentProvider { get; private set; }
    public string? ConsentTitle => ConsentProvider is { } provider
        ? string.Format(Strings.Culture, Strings["ProviderConnectTitle"], provider.Name) : null;

    public IEnumerable<SettingChoice> RefreshChoices => new[] { 1, 2, 5, 10, 15 }
        .Select(minutes => new SettingChoice(minutes, string.Format(Strings.Culture, Strings["Minutes"], minutes)));
    public IEnumerable<SettingChoice> ThresholdChoices => new[] { 5, 10, 15, 20, 25 }
        .Select(value => new SettingChoice(value, (value / 100.0).ToString("P0", Strings.Culture)));
    public IEnumerable<SettingChoice> ThemeChoices => EnumChoices<AppTheme>("Theme");
    public IEnumerable<SettingChoice> LanguageChoices => EnumChoices<AppLanguage>("Language");
    public IEnumerable<SettingChoice> DisplayModeChoices => EnumChoices<QuotaDisplay>("Quota");
    public IEnumerable<SettingChoice> ResetChoices => EnumChoices<ResetTimeDisplay>("Reset");
    public IEnumerable<SettingChoice> MonitorChoices => displays.Select((display, index) => new SettingChoice(display.Id,
        string.Format(Strings.Culture, Strings[display.IsPrimary ? "PrimaryDisplayChoice" : "DisplayChoice"], index + 1)));
    public string? EffectiveMonitorId { get; private set; }

    public async Task ApplyAsync(AppSettings settings)
    {
        if (!acceptingEdits || settings == Settings)
            return;

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pendingSaves.Add(completion.Task);
        try
        {
            await foundation.ApplySettingsAsync(settings);
        }
        finally
        {
            pendingSaves.Remove(completion.Task);
            completion.SetResult();
        }
    }

    public Task FlushAsync() => Task.WhenAll(pendingSaves.ToArray());

    public Task PrepareToExitAsync()
    {
        acceptingEdits = false;
        return FlushAsync();
    }

    public Task SaveNotchPositionAsync(double horizontalPosition, string? monitorId) => ApplyAsync(Settings with
    {
        NotchHorizontalPosition = horizontalPosition,
        SelectedMonitorId = monitorId
    });

    public void SetDisplays(IReadOnlyList<DisplayArea> current)
    {
        displays = current;
        EffectiveMonitorId = DisplayTopology.Select(displays, Settings.SelectedMonitorId).Id;
        Notify(nameof(MonitorChoices));
        Notify(nameof(EffectiveMonitorId));
    }

    public void PresentProvider(ProviderState state)
    {
        var card = Providers.Single(provider => provider.Id == state.Provider);
        var wasExpandable = card.CanExpand;
        card.Present(state, Strings, Settings);
        if (!wasExpandable && card.CanExpand && Settings.RememberSections && SavedExpansion(card.Id))
            card.IsExpanded = true;
        if (!card.CanExpand)
            card.IsExpanded = false;
        Notify(nameof(CanRefresh));
    }

    public async Task ToggleSectionAsync(ProviderCardViewModel card)
    {
        if (!card.CanExpand)
            return;
        card.IsExpanded = !card.IsExpanded;
        if (Settings.RememberSections && card.State.Status != ProviderStatus.Unconnected)
            await SaveExpandedSectionsAsync();
    }

    public Task SetRememberSectionsAsync(bool enabled) => ApplyAsync(Settings with
    {
        RememberSections = enabled,
        Sections = enabled ? GetExpandedSections() : Settings.Sections
    });

    public void RequestRefresh(ProviderCardViewModel? provider)
    {
        if ((provider is null && CanRefresh) || provider?.CanRefresh == true)
            refresh?.Invoke(provider?.Id);
    }

    public void RequestConnection(ProviderCardViewModel provider)
    {
        if (connection is null)
            return;

        if (provider.State.Status is ProviderStatus.Unconnected or ProviderStatus.ConsentRequired)
        {
            ConsentProvider = provider;
            Notify(nameof(ConsentProvider));
            Notify(nameof(ConsentTitle));
        }
        else
            connection(provider.Id, false);
    }

    public void FinishConnectionConsent(bool accept)
    {
        var provider = ConsentProvider;
        ConsentProvider = null;
        Notify(nameof(ConsentProvider));
        Notify(nameof(ConsentTitle));
        if (accept && provider is not null)
            connection?.Invoke(provider.Id, true);
    }

    public void RequestUpdateCheck() => checkUpdates?.Invoke();

    public void SetUpdateState(UpdateVisualState state)
    {
        UpdateState = state;
        Notify(nameof(UpdateState));
        Notify(nameof(IsUpdateHighlighted));
        Notify(nameof(IsUpdating));
    }

    public void OpenUpdateConfirmation()
    {
        if (UpdateState is UpdateVisualState.Available or UpdateVisualState.Failed)
        {
            beforeConfirmation = UpdateState;
            SetUpdateState(UpdateVisualState.Confirming);
        }
    }

    public void ConfirmUpdate(bool accept)
    {
        if (UpdateState != UpdateVisualState.Confirming)
            return;

        SetUpdateState(beforeConfirmation);
        if (accept)
            runUpdate?.Invoke();
    }

    public void Dispose() => foundation.PropertyChanged -= FoundationChanged;

    private Task SaveExpandedSectionsAsync() => ApplyAsync(Settings with { Sections = GetExpandedSections() });

    private SectionPreferences GetExpandedSections() => new(
        GetExpansion(ProviderId.Codex), GetExpansion(ProviderId.ClaudeCode), GetExpansion(ProviderId.Antigravity));

    private bool GetExpansion(ProviderId id)
    {
        var card = Providers.Single(provider => provider.Id == id);
        return card.CanExpand ? card.IsExpanded : SavedExpansion(id);
    }

    private bool SavedExpansion(ProviderId id) => id switch
    {
        ProviderId.Codex => Settings.Sections.Codex,
        ProviderId.ClaudeCode => Settings.Sections.ClaudeCode,
        _ => Settings.Sections.Antigravity
    };

    private IEnumerable<SettingChoice> EnumChoices<T>(string prefix) where T : struct, Enum =>
        Enum.GetValues<T>().Select(value => new SettingChoice(value, Strings[prefix + value]));

    private void FoundationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FoundationViewModel.Settings))
        {
            if (displays.Count != 0)
            {
                EffectiveMonitorId = DisplayTopology.Select(displays, Settings.SelectedMonitorId).Id;
                Notify(nameof(EffectiveMonitorId));
            }
            foreach (var provider in Providers)
                provider.Present(provider.State, Strings, Settings);
            Notify(nameof(Settings));
        }
        if (e.PropertyName == nameof(FoundationViewModel.Strings))
        {
            Notify(nameof(Strings));
            Notify(nameof(ConsentTitle));
            Notify(nameof(RefreshChoices));
            Notify(nameof(ThresholdChoices));
            Notify(nameof(ThemeChoices));
            Notify(nameof(LanguageChoices));
            Notify(nameof(DisplayModeChoices));
            Notify(nameof(ResetChoices));
            Notify(nameof(MonitorChoices));
        }
        Notify(nameof(SettingsMessage));
    }

    private void Notify(string propertyName) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

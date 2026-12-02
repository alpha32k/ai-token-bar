using System.ComponentModel;
using AITokenBar.App.Localization;
using AITokenBar.Core.Providers;
using AITokenBar.Core.Settings;

namespace AITokenBar.App.ViewModels;

public sealed record QuotaRowViewModel(string Label, string Percent, double? Fill, string? Reset,
    string? ResetTooltip, string? GroupLabel, string ColorKey, bool IsStale)
{
    public bool HasQuota => Fill.HasValue;
}

public sealed class ProviderCardViewModel : INotifyPropertyChanged
{
    private AppStrings strings;
    private bool isExpanded;

    public ProviderCardViewModel(ProviderId id, AppStrings strings)
    {
        State = new ProviderState(id);
        this.strings = strings;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ProviderId Id => State.Provider;
    public ProviderState State { get; private set; }
    public string Name => strings[Id.ToString()];
    public bool IsRefreshing => State.IsRefreshing;
    public bool CanExpand => State.Status is ProviderStatus.Waiting or ProviderStatus.Fresh or ProviderStatus.Stale or ProviderStatus.Error;
    public bool CanRefresh => CanExpand && !IsRefreshing;
    public string RefreshAction => string.Format(strings.Culture, strings["ProviderRefresh"], Name);
    public string SectionAction => string.Format(strings.Culture, strings[IsExpanded ? "CollapseProvider" : "ExpandProvider"], Name);
    public bool IsStale => State.Status == ProviderStatus.Stale;
    public string ConnectionCaption => State.Status is ProviderStatus.Unconnected or ProviderStatus.ConsentRequired
        ? strings["Connect"] : strings["Disconnect"];
    public bool AllowsStatusline => Id != ProviderId.Codex && State.Status != ProviderStatus.Unsupported;
    public bool IsExpanded
    {
        get => isExpanded;
        internal set
        {
            if (isExpanded == value)
                return;
            isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SectionAction)));
        }
    }

    public string? StatusText => State.Status switch
    {
        ProviderStatus.Unconnected => strings.NotConnected,
        ProviderStatus.ConsentRequired => strings["ConsentRequired"],
        ProviderStatus.Unsupported => strings["ProviderUnsupported"],
        ProviderStatus.Waiting => strings["Waiting"],
        ProviderStatus.Stale => strings["Stale"],
        ProviderStatus.Error => strings["QuotaUnavailable"],
        _ => null
    };

    public string? LastSuccessful => State.LastGood is { } snapshot
        ? string.Format(strings.Culture, strings["LastSuccessful"], snapshot.ObservedAtUtc.ToLocalTime().ToString("g", strings.Culture))
        : null;

    public IReadOnlyList<QuotaRowViewModel> Rows { get; private set; } = [];

    internal void Present(ProviderState state, AppStrings localized, AppSettings settings)
    {
        State = state;
        strings = localized;

        var windows = state.LastGood?.Windows;
        if (windows is null && state.Status is ProviderStatus.Waiting or ProviderStatus.Error && Id != ProviderId.Antigravity)
            Rows = [CreateRow("QuotaFiveHour", null, settings), CreateRow("QuotaWeekly", null, settings)];
        else
            Rows = windows is { } observed ? CreateRows(observed, settings) : [];

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private IReadOnlyList<QuotaRowViewModel> CreateRows(IEnumerable<QuotaWindow> windows, AppSettings settings)
    {
        var groups = new HashSet<string>(StringComparer.Ordinal);
        return windows.Where(window => WindowOrder(window.DisplayKey) >= 0)
            .OrderBy(window => WindowOrder(window.DisplayKey))
            .Select(window =>
            {
                var group = window.DisplayKey switch
                {
                    "QuotaGeminiFiveHour" or "QuotaGeminiWeekly" => "GeminiGroup",
                    "QuotaPartnerFiveHour" or "QuotaPartnerWeekly" => "PartnerGroup",
                    _ => null
                };
                var groupLabel = group is not null && groups.Add(group) ? strings[group] : null;
                return CreateRow(window.DisplayKey, window, settings, groupLabel);
            }).ToArray();
    }

    private int WindowOrder(string key) => (Id, key) switch
    {
        (ProviderId.Antigravity, "QuotaGeminiFiveHour") => 0,
        (ProviderId.Antigravity, "QuotaGeminiWeekly") => 1,
        (ProviderId.Antigravity, "QuotaPartnerFiveHour") => 2,
        (ProviderId.Antigravity, "QuotaPartnerWeekly") => 3,
        (ProviderId.Codex or ProviderId.ClaudeCode, "QuotaFiveHour") => 0,
        (ProviderId.Codex or ProviderId.ClaudeCode, "QuotaWeekly") => 1,
        _ => -1
    };

    private QuotaRowViewModel CreateRow(string key, QuotaWindow? window, AppSettings settings, string? groupLabel = null)
    {
        var value = settings.QuotaDisplay == QuotaDisplay.Remaining ? window?.RemainingPercent : window?.UsedPercent;
        var percent = value is { } number ? (number / 100).ToString("0.#%", strings.Culture) : strings["UnavailableValue"];
        var reset = window?.ResetAtUtc is { } time && settings.ResetTimeDisplay != ResetTimeDisplay.Hidden
            ? string.Format(strings.Culture, strings["ResetAt"], time.ToLocalTime().ToString("g", strings.Culture))
            : null;
        var colorKey = Id switch
        {
            ProviderId.Codex => "CodexBarBrush",
            ProviderId.ClaudeCode => "ClaudeBarBrush",
            _ => key is "QuotaPartnerFiveHour" or "QuotaPartnerWeekly" ? "ClaudeBarBrush" : "GeminiBarBrush"
        };
        var label = strings[key];
        if (settings.QuotaDisplay == QuotaDisplay.Used)
            label = string.Format(strings.Culture, strings["QuotaRowUsed"], label);
        return new(label, percent, value,
            settings.ResetTimeDisplay == ResetTimeDisplay.Always ? reset : null,
            settings.ResetTimeDisplay == ResetTimeDisplay.Hover ? reset : null, groupLabel, colorKey, IsStale);
    }
}

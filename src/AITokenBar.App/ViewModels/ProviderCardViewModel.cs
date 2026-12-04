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
    private readonly bool refreshAvailable;
    private bool isExpanded;
    private DateTimeOffset? visibleObservation;

    public ProviderCardViewModel(ProviderId id, AppStrings strings, bool refreshAvailable)
    {
        State = new ProviderState(id);
        this.strings = strings;
        this.refreshAvailable = refreshAvailable;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ProviderId Id => State.Provider;
    public ProviderState State { get; private set; }
    public string Name => strings[Id.ToString()];
    public bool IsRefreshing => State.IsRefreshing;
    public bool CanExpand => State.Status is ProviderStatus.Waiting or ProviderStatus.Fresh or ProviderStatus.Stale or ProviderStatus.Error;
    public bool CanRefresh => refreshAvailable && CanExpand && !IsRefreshing;
    public string RefreshAction => string.Format(strings.Culture, strings["ProviderRefresh"], Name);
    public string SectionAction => string.Format(strings.Culture, strings[IsExpanded ? "CollapseProvider" : "ExpandProvider"], Name);
    public bool IsStale => State.Status == ProviderStatus.Stale;
    public string ConnectionCaption => State.Status is ProviderStatus.Unconnected or ProviderStatus.ConsentRequired
        ? strings["Connect"] : strings["Disconnect"];
    public bool AllowsStatusline => Id != ProviderId.Codex && State.Status != ProviderStatus.Unsupported;
    public string ConnectionAction => string.Format(strings.Culture, strings["ProviderAction"], Name, ConnectionCaption);
    public string ConnectionUnavailableReason => strings[Id switch
    {
        ProviderId.Codex => "CodexConnectionUnavailable",
        ProviderId.ClaudeCode => "ClaudeConnectionUnavailable",
        ProviderId.Antigravity => "AntigravityConnectionUnavailable",
        _ => throw new InvalidOperationException("Unknown provider.")
    }];
    public string UnavailableValue => strings["UnavailableValue"];
    public bool ShowsUnavailableValue => CanExpand && Rows.Count == 0;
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
        ProviderStatus.Stale when visibleObservation is not null => strings["Stale"],
        ProviderStatus.Stale => strings["QuotaUnavailable"],
        ProviderStatus.Error => strings["QuotaUnavailable"],
        ProviderStatus.Fresh when visibleObservation is null => strings["QuotaUnavailable"],
        _ => null
    };

    public string? LastSuccessful => visibleObservation is { } observation
        ? string.Format(strings.Culture, strings["LastSuccessful"], observation.ToLocalTime().ToString("g", strings.Culture))
        : null;

    public IReadOnlyList<QuotaRowViewModel> Rows { get; private set; } = [];

    internal void Present(ProviderState state, AppStrings localized, AppSettings settings)
    {
        State = state;
        strings = localized;

        var supported = state.LastGood?.Windows.Where(window => WindowOrder(Id, window.DisplayKey) >= 0).ToArray() ?? [];
        visibleObservation = supported.Any(window => window.RemainingPercent is not null || window.ResetAtUtc is not null)
            ? state.LastGood?.ObservedAtUtc : null;
        if (!CanExpand)
            Rows = [];
        else if (Id != ProviderId.Antigravity)
            Rows =
            [
                CreateRow("QuotaFiveHour", supported.FirstOrDefault(window => window.DisplayKey == "QuotaFiveHour"), settings),
                CreateRow("QuotaWeekly", supported.FirstOrDefault(window => window.DisplayKey == "QuotaWeekly"), settings)
            ];
        else
            Rows = CreateRows(supported, settings);

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private IReadOnlyList<QuotaRowViewModel> CreateRows(IEnumerable<QuotaWindow> windows, AppSettings settings)
    {
        var groups = new HashSet<string>(StringComparer.Ordinal);
        return windows.OrderBy(window => WindowOrder(Id, window.DisplayKey))
            .Select(window =>
            {
                var group = GroupKey(window.DisplayKey);
                var groupLabel = group is not null && groups.Add(group) ? strings[group] : null;
                return CreateRow(window.DisplayKey, window, settings, groupLabel);
            }).ToArray();
    }

    internal static string? GroupKey(string key) => key switch
    {
        "QuotaGeminiFiveHour" or "QuotaGeminiWeekly" => "GeminiGroup",
        "QuotaPartnerFiveHour" or "QuotaPartnerWeekly" => "PartnerGroup",
        _ => null
    };

    internal static int WindowOrder(ProviderId provider, string key) => (provider, key) switch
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
        var percent = value is { } number ? FormatPercentage(number) : UnavailableValue;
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

    private string FormatPercentage(double number)
    {
        var rounded = Math.Round(number, 1, MidpointRounding.AwayFromZero);
        return (rounded / 100).ToString(rounded % 1 == 0 ? "P0" : "P1", strings.Culture);
    }
}

namespace AITokenBar.Core.Settings;

public enum AppLanguage
{
    System,
    Turkish,
    English
}

public enum AppTheme
{
    System,
    Dark,
    Light
}

public enum QuotaDisplay
{
    Remaining,
    Used
}

public enum ResetTimeDisplay
{
    Hover,
    Always,
    Hidden
}

public sealed record SectionPreferences(bool Codex = false, bool ClaudeCode = false, bool Antigravity = false);

public sealed record AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public AppLanguage Language { get; init; } = AppLanguage.System;
    public AppTheme Theme { get; init; } = AppTheme.System;
    public QuotaDisplay QuotaDisplay { get; init; } = QuotaDisplay.Remaining;
    public ResetTimeDisplay ResetTimeDisplay { get; init; } = ResetTimeDisplay.Hover;
    public int RefreshIntervalMinutes { get; init; } = 5;
    public bool LowQuotaEnabled { get; init; }
    public int LowQuotaThresholdPercent { get; init; } = 10;
    public bool RememberSections { get; init; } = true;
    public SectionPreferences Sections { get; init; } = new();
    public bool AnimationEnabled { get; init; } = true;
    public string? SelectedMonitorId { get; init; }
    public double NotchHorizontalPosition { get; init; } = 0.5;
    public bool NotchHidden { get; init; }
    public bool StartupEnabled { get; init; } = true;

    public bool IsValid() =>
        SchemaVersion == CurrentSchemaVersion
        && Enum.IsDefined(Language)
        && Enum.IsDefined(Theme)
        && Enum.IsDefined(QuotaDisplay)
        && Enum.IsDefined(ResetTimeDisplay)
        && RefreshIntervalMinutes is 1 or 2 or 5 or 10 or 15
        && LowQuotaThresholdPercent is 5 or 10 or 15 or 20 or 25
        && Sections is not null
        && NotchHorizontalPosition is >= 0 and <= 1
        && (SelectedMonitorId is null || IsValidMonitorId(SelectedMonitorId));

    private static bool IsValidMonitorId(string id) =>
        id.Length <= 512 && !string.IsNullOrWhiteSpace(id) && !id.Any(char.IsControl);
}

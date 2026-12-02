using System.Windows;
using System.Windows.Media;
using AITokenBar.Core.Settings;
using Microsoft.Win32;

namespace AITokenBar.App.Windows;

internal static class ThemePalette
{
    public static void Apply(ResourceDictionary resources, AppTheme theme)
    {
        const string personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        var dark = theme == AppTheme.Dark
            || theme == AppTheme.System && Registry.GetValue(personalize, "AppsUseLightTheme", 1) is 0;
        if (SystemParameters.HighContrast)
        {
            ApplyContrast(resources);
            return;
        }

        Set(resources, "ShellBrush", dark ? "#181B20" : "#FAFBFC");
        Set(resources, "RaisedBrush", dark ? "#20242B" : "#FFFFFF");
        Set(resources, "TextBrush", dark ? "#F1F3F6" : "#19202B");
        Set(resources, "SubtleTextBrush", dark ? "#AEB8C7" : "#505D70");
        Set(resources, "EdgeBrush", dark ? "#383F4A" : "#CFD5DE");
        Set(resources, "TrackBrush", dark ? "#303640" : "#E4E8EE");
        Set(resources, "HoverBrush", dark ? "#2D3541" : "#EDF1F6");
        Set(resources, "AccentBrush", dark ? "#78AEFF" : "#1762C4");
        Set(resources, "UpdateBrush", "#3B82F6");
        Set(resources, "CodexBarBrush", dark ? "#22C55E" : "#168441");
        Set(resources, "ClaudeBarBrush", dark ? "#FB923C" : "#A94B13");
        Set(resources, "GeminiBarBrush", dark ? "#60A5FA" : "#2563EB");
    }

    private static void ApplyContrast(ResourceDictionary resources)
    {
        foreach (var key in new[] { "ShellBrush", "RaisedBrush", "TrackBrush" })
            resources[key] = SystemColors.WindowBrush;
        foreach (var key in new[] { "TextBrush", "SubtleTextBrush", "EdgeBrush" })
            resources[key] = SystemColors.WindowTextBrush;
        foreach (var key in new[] { "HoverBrush", "AccentBrush", "UpdateBrush", "CodexBarBrush", "ClaudeBarBrush", "GeminiBarBrush" })
            resources[key] = SystemColors.HotTrackBrush;
    }

    private static void Set(ResourceDictionary resources, string key, string token)
    {
        var color = (Color)ColorConverter.ConvertFromString(token);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        resources[key] = brush;
    }
}

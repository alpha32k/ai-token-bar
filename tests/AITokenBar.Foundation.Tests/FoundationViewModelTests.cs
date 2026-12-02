using System.Globalization;
using System.IO;
using AITokenBar.App.Localization;
using AITokenBar.App.ViewModels;
using AITokenBar.Core.Settings;

namespace AITokenBar.Foundation.Tests;

internal static class FoundationViewModelTests
{
    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(TurkishSystemLocaleAndEnglishFallback), TurkishSystemLocaleAndEnglishFallback),
        (nameof(ExplicitLanguageAppliesAndAutosaves), ExplicitLanguageAppliesAndAutosaves),
        (nameof(ReentrantEditKeepsLatestSettingsOnDisk), ReentrantEditKeepsLatestSettingsOnDisk),
        (nameof(InvalidEditDoesNotApply), InvalidEditDoesNotApply)
    ];

    private static Task TurkishSystemLocaleAndEnglishFallback()
    {
        var turkish = new AppStrings(AppLanguage.System, CultureInfo.GetCultureInfo("tr-TR"));
        var fallback = new AppStrings(AppLanguage.System, CultureInfo.GetCultureInfo("de-DE"));
        Assert.Equal("tr", turkish.Culture.Name);
        Assert.Equal("en", fallback.Culture.Name);
        Assert.Equal("Bağlı değil", turkish.NotConnected);
        Assert.Equal("Not connected", fallback.NotConnected);
        Assert.Equal("AI Token Bar", fallback.Title);
        return Task.CompletedTask;
    }

    private static async Task ExplicitLanguageAppliesAndAutosaves()
    {
        using var directory = new TemporarySettings();
        var viewModel = new FoundationViewModel(directory.Open(), CultureInfo.GetCultureInfo("en-US"));
        await viewModel.InitializeAsync();
        var changes = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        var save = viewModel.ApplySettingsAsync(viewModel.Settings with
        {
            Language = AppLanguage.Turkish,
            AnimationEnabled = false
        });
        Assert.Equal("Bağlı değil", viewModel.Strings.NotConnected);
        Assert.True(!viewModel.Settings.AnimationEnabled);
        Assert.True(changes.Contains(nameof(viewModel.Settings)) && changes.Contains(nameof(viewModel.Strings)));
        await save;
        Assert.Equal(SettingsStatus.Saved, viewModel.PersistenceStatus);
        Assert.True(File.Exists(directory.MainPath));
        Assert.Equal(viewModel.Settings, (await directory.Open().LoadAsync()).Settings);

        await viewModel.ApplySettingsAsync(viewModel.Settings with { Language = AppLanguage.English });
        Assert.Equal("Not connected", viewModel.Strings.NotConnected);
    }

    private static async Task ReentrantEditKeepsLatestSettingsOnDisk()
    {
        using var directory = new TemporarySettings();
        var viewModel = new FoundationViewModel(directory.Open(), CultureInfo.GetCultureInfo("en-US"));
        await viewModel.InitializeAsync();
        Task? laterSave = null;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.Settings) && viewModel.Settings.Theme == AppTheme.Dark)
                laterSave = viewModel.ApplySettingsAsync(viewModel.Settings with { Theme = AppTheme.Light });
        };

        var earlierSave = viewModel.ApplySettingsAsync(viewModel.Settings with { Theme = AppTheme.Dark });
        Assert.True(laterSave is not null);
        await Task.WhenAll(earlierSave, laterSave!);
        Assert.Equal(AppTheme.Light, viewModel.Settings.Theme);
        Assert.Equal(viewModel.Settings, (await directory.Open().LoadAsync()).Settings);
    }

    private static async Task InvalidEditDoesNotApply()
    {
        using var directory = new TemporarySettings();
        var viewModel = new FoundationViewModel(directory.Open(), CultureInfo.GetCultureInfo("tr-TR"));
        await viewModel.InitializeAsync();
        await viewModel.ApplySettingsAsync(viewModel.Settings with { LowQuotaThresholdPercent = 101 });
        Assert.Equal(10, viewModel.Settings.LowQuotaThresholdPercent);
        Assert.Equal(SettingsStatus.InvalidSettings, viewModel.PersistenceStatus);
        Assert.True(!File.Exists(directory.MainPath));
    }
}

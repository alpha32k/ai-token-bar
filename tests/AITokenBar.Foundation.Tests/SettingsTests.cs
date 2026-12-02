using System.IO;
using System.Text.Json;
using AITokenBar.Core.Settings;

namespace AITokenBar.Foundation.Tests;

internal static class SettingsTests
{
    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(ApprovedDefaults), ApprovedDefaults),
        (nameof(RoundTripAndBackup), RoundTripAndBackup),
        (nameof(BackupRepairsMain), BackupRepairsMain),
        (nameof(InvalidFilesReturnDefaults), InvalidFilesReturnDefaults),
        (nameof(PartialCurrentSchemaUsesDefaults), PartialCurrentSchemaUsesDefaults),
        (nameof(FutureSchemaIsPreserved), FutureSchemaIsPreserved),
        (nameof(FutureBackupIsPreserved), FutureBackupIsPreserved),
        (nameof(InvalidSettingsAreRejected), InvalidSettingsAreRejected),
        (nameof(LockedMainPreservesCommittedFiles), LockedMainPreservesCommittedFiles),
        (nameof(ConcurrentSavesProduceCompleteFiles), ConcurrentSavesProduceCompleteFiles),
        (nameof(CancelledWriteLeavesFilesUntouched), CancelledWriteLeavesFilesUntouched)
    ];

    private static async Task ApprovedDefaults()
    {
        using var directory = new TemporarySettings();
        var read = await directory.Open().LoadAsync();
        var settings = read.Settings;
        Assert.Equal(SettingsStatus.Defaults, read.Status);
        Assert.Equal(1, settings.SchemaVersion);
        Assert.Equal(AppLanguage.System, settings.Language);
        Assert.Equal(AppTheme.System, settings.Theme);
        Assert.Equal(QuotaDisplay.Remaining, settings.QuotaDisplay);
        Assert.Equal(ResetTimeDisplay.Hover, settings.ResetTimeDisplay);
        Assert.Equal(5, settings.RefreshIntervalMinutes);
        Assert.Equal(10, settings.LowQuotaThresholdPercent);
        Assert.True(!settings.LowQuotaEnabled && settings.RememberSections && settings.AnimationEnabled);
        Assert.True(settings.StartupEnabled && !settings.NotchHidden);
        Assert.Equal<string?>(null, settings.SelectedMonitorId);
        Assert.Equal(0.5, settings.NotchHorizontalPosition);
        Assert.Equal(new SectionPreferences(), settings.Sections);
        Assert.Equal(0, Directory.GetFiles(directory.DirectoryPath).Length);
    }

    private static async Task RoundTripAndBackup()
    {
        using var directory = new TemporarySettings();
        var store = directory.Open();
        var original = new AppSettings
        {
            Language = AppLanguage.Turkish,
            Theme = AppTheme.Dark,
            QuotaDisplay = QuotaDisplay.Used,
            ResetTimeDisplay = ResetTimeDisplay.Always,
            RememberSections = false,
            Sections = new SectionPreferences(Codex: true, ClaudeCode: false, Antigravity: true),
            NotchHorizontalPosition = 0.72,
            SelectedMonitorId = "display-2",
            NotchHidden = true,
            StartupEnabled = false,
            AnimationEnabled = false,
            RefreshIntervalMinutes = 15,
            LowQuotaThresholdPercent = 25,
            LowQuotaEnabled = true
        };
        var changed = original with { Theme = AppTheme.Light, ResetTimeDisplay = ResetTimeDisplay.Hidden };
        Assert.Equal(SettingsStatus.Saved, await store.SaveAsync(original));
        var first = await File.ReadAllTextAsync(directory.MainPath);
        Assert.Equal(SettingsStatus.Saved, await store.SaveAsync(changed));
        var read = await directory.Open().LoadAsync();
        Assert.Equal(SettingsStatus.Loaded, read.Status);
        Assert.Equal(changed, read.Settings);
        Assert.Equal(first, await File.ReadAllTextAsync(directory.BackupPath));

        using var json = JsonDocument.Parse(first);
        var names = json.RootElement.EnumerateObject().Select(property => property.Name).Order().ToArray();
        var expected = new[]
        {
            "animationEnabled", "language", "lowQuotaEnabled", "lowQuotaThresholdPercent", "notchHidden",
            "notchHorizontalPosition", "quotaDisplay", "refreshIntervalMinutes", "rememberSections",
            "resetTimeDisplay", "schemaVersion", "sections", "selectedMonitorId", "startupEnabled", "theme"
        };
        Assert.True(names.SequenceEqual(expected));
    }

    private static async Task BackupRepairsMain()
    {
        using var directory = new TemporarySettings();
        var store = directory.Open();
        var original = new AppSettings { Language = AppLanguage.Turkish };
        await store.SaveAsync(original);
        await store.SaveAsync(original with { Language = AppLanguage.English });
        await File.WriteAllTextAsync(directory.MainPath, "{ invalid");
        await File.WriteAllTextAsync(Path.Combine(directory.DirectoryPath, "settings.abandoned.tmp"), "{ interrupted");
        var before = await File.ReadAllTextAsync(directory.BackupPath);
        var recovered = await store.LoadAsync();
        Assert.Equal(SettingsStatus.Recovered, recovered.Status);
        Assert.Equal(original, recovered.Settings);
        Assert.Equal(before, await File.ReadAllTextAsync(directory.BackupPath));
        Assert.Equal(original, (await store.LoadAsync()).Settings);
    }

    private static async Task InvalidFilesReturnDefaults()
    {
        using var directory = new TemporarySettings();
        var store = directory.Open();
        await File.WriteAllTextAsync(directory.BackupPath, "{}");
        var invalid = new[]
        {
            "[]", "{\"schemaVersion\":1,\"language\":18}", "{\"schemaVersion\":1,\"language\":\"bogus\"}",
            "{\"schemaVersion\":1,\"quotaHistory\":[8]}", "{\"schemaVersion\":1,\"sections\":null}",
            "{\"schemaVersion\":1,\"theme\":\"light\",\"theme\":\"dark\"}",
            new string(' ', 16_385)
        };
        foreach (var payload in invalid)
        {
            await File.WriteAllTextAsync(directory.MainPath, payload);
            Assert.Equal(new SettingsLoadResult(new AppSettings(), SettingsStatus.DefaultsAfterInvalid), await store.LoadAsync());
            Assert.Equal(payload, await File.ReadAllTextAsync(directory.MainPath));
        }
    }

    private static async Task PartialCurrentSchemaUsesDefaults()
    {
        using var directory = new TemporarySettings();
        await File.WriteAllTextAsync(directory.MainPath, "{\"schemaVersion\":1,\"language\":\"turkish\"}");
        var read = await directory.Open().LoadAsync();
        Assert.Equal(SettingsStatus.Loaded, read.Status);
        Assert.Equal(new AppSettings { Language = AppLanguage.Turkish }, read.Settings);
    }

    private static async Task FutureSchemaIsPreserved()
    {
        using var directory = new TemporarySettings();
        const string future = "{\"schemaVersion\":2,\"futureValue\":true}";
        await File.WriteAllTextAsync(directory.MainPath, future);
        var store = directory.Open();
        Assert.Equal(SettingsStatus.UnsupportedVersion, (await store.LoadAsync()).Status);
        Assert.Equal(SettingsStatus.UnsupportedVersion, await store.SaveAsync(new AppSettings()));
        Assert.Equal(future, await File.ReadAllTextAsync(directory.MainPath));
    }

    private static async Task FutureBackupIsPreserved()
    {
        using var directory = new TemporarySettings();
        const string future = "{\"schemaVersion\":2}";
        var store = directory.Open();
        await store.SaveAsync(new AppSettings());
        await File.WriteAllTextAsync(directory.BackupPath, future);
        Assert.Equal(SettingsStatus.Loaded, (await store.LoadAsync()).Status);
        Assert.Equal(SettingsStatus.UnsupportedVersion, await store.SaveAsync(new AppSettings { Theme = AppTheme.Dark }));
        Assert.Equal(future, await File.ReadAllTextAsync(directory.BackupPath));
        await File.WriteAllTextAsync(directory.MainPath, "corrupt");
        Assert.Equal(SettingsStatus.UnsupportedVersion, (await store.LoadAsync()).Status);
    }

    private static async Task InvalidSettingsAreRejected()
    {
        using var directory = new TemporarySettings();
        var store = directory.Open();
        var defaults = new AppSettings();
        AppSettings[] invalid =
        [
            defaults with { RefreshIntervalMinutes = 3 },
            defaults with { LowQuotaThresholdPercent = 16 },
            defaults with { NotchHorizontalPosition = double.NaN },
            defaults with { NotchHorizontalPosition = 1.1 },
            defaults with { SelectedMonitorId = "\n" },
            defaults with { Language = (AppLanguage)99 },
            defaults with { SchemaVersion = 0 }
        ];
        foreach (var settings in invalid)
            Assert.Equal(SettingsStatus.InvalidSettings, await store.SaveAsync(settings));
        Assert.True(!File.Exists(directory.MainPath));
    }

    private static async Task LockedMainPreservesCommittedFiles()
    {
        using var directory = new TemporarySettings();
        var store = directory.Open();
        await store.SaveAsync(new AppSettings());
        await store.SaveAsync(new AppSettings { Theme = AppTheme.Dark });
        var previous = await File.ReadAllTextAsync(directory.MainPath);
        var backup = await File.ReadAllTextAsync(directory.BackupPath);
        using (var handle = new FileStream(directory.MainPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var result = await store.SaveAsync(new AppSettings { Theme = AppTheme.Light });
            Assert.Equal(SettingsStatus.Unavailable, result);
        }
        Assert.Equal(previous, await File.ReadAllTextAsync(directory.MainPath));
        Assert.Equal(backup, await File.ReadAllTextAsync(directory.BackupPath));
        Assert.Equal(2, Directory.GetFiles(directory.DirectoryPath).Length);
    }

    private static async Task ConcurrentSavesProduceCompleteFiles()
    {
        using var directory = new TemporarySettings();
        var saves = Enumerable.Range(0, 12).Select(index => Task.Run(async () =>
            await directory.Open().SaveAsync(new AppSettings { SelectedMonitorId = $"display-{index}" })));
        var results = await Task.WhenAll(saves);
        Assert.True(results.All(result => result == SettingsStatus.Saved));
        Assert.Equal(SettingsStatus.Loaded, (await directory.Open().LoadAsync()).Status);
        Assert.Equal(2, Directory.GetFiles(directory.DirectoryPath).Length);
        await File.WriteAllTextAsync(directory.MainPath, "broken");
        Assert.Equal(SettingsStatus.Recovered, (await directory.Open().LoadAsync()).Status);
    }

    private static async Task CancelledWriteLeavesFilesUntouched()
    {
        using var directory = new TemporarySettings();
        var store = directory.Open();
        await store.SaveAsync(new AppSettings());
        var before = await File.ReadAllTextAsync(directory.MainPath);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        try
        {
            await store.SaveAsync(new AppSettings { Theme = AppTheme.Dark }, cancellation.Token);
            throw new InvalidOperationException("Expected cancellation.");
        }
        catch (OperationCanceledException)
        {
            Assert.Equal(before, await File.ReadAllTextAsync(directory.MainPath));
            Assert.True(!File.Exists(directory.BackupPath));
        }
    }
}

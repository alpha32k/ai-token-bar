using System.IO;
using AITokenBar.Core.Runtime;

namespace AITokenBar.Foundation.Tests;

internal static class DiagnosticTests
{
    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(ErrorLogExpiresOnlyOwnedFilesAndBoundsEntries), ErrorLogExpiresOnlyOwnedFilesAndBoundsEntries)
    ];

    private static async Task ErrorLogExpiresOnlyOwnedFilesAndBoundsEntries()
    {
        using var temp = new TemporarySettings();
        var path = Path.Combine(temp.DirectoryPath, "logs");
        Directory.CreateDirectory(path);
        await File.WriteAllTextAsync(Path.Combine(path, "errors-2026-11-25.log"), "old example");
        await File.WriteAllTextAsync(Path.Combine(path, "errors-2026-11-26.log"), "retained example");
        await File.WriteAllTextAsync(Path.Combine(path, "unrelated.txt"), "preserve");
        var log = new LocalErrorLog(path, new FixedClock());
        await log.PruneAsync();
        await log.RecordAsync(LocalError.SettingsUnavailable);
        Assert.True(!File.Exists(Path.Combine(path, "errors-2026-11-25.log")));
        Assert.True(File.Exists(Path.Combine(path, "errors-2026-11-26.log")));
        Assert.True(File.Exists(Path.Combine(path, "unrelated.txt")));
        var current = Path.Combine(path, "errors-2026-12-02.log");
        Assert.Equal("2026-12-02T12:00:00.0000000Z SettingsUnavailable", (await File.ReadAllTextAsync(current)).Trim());
        await File.WriteAllBytesAsync(current, new byte[64 * 1024]);
        await log.RecordAsync(LocalError.SettingsUnavailable);
        Assert.Equal(64L * 1024, new FileInfo(current).Length);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ProviderContractTests.Observation;
    }
}

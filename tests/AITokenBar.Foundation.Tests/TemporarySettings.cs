using System.IO;
using AITokenBar.Core.Settings;

namespace AITokenBar.Foundation.Tests;

internal sealed class TemporarySettings : IDisposable
{
    public string DirectoryPath { get; } = Directory.CreateTempSubdirectory("AITokenBar-tests-").FullName;
    public string MainPath => Path.Combine(DirectoryPath, "settings.json");
    public string BackupPath => Path.Combine(DirectoryPath, "settings.backup.json");
    public SettingsStore Open() => new(DirectoryPath);

    public void Dispose() => Directory.Delete(DirectoryPath, recursive: true);
}

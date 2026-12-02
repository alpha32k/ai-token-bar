using System.Text.Json;
using System.Text.Json.Serialization;

namespace AITokenBar.Core.Settings;

public enum SettingsStatus
{
    Defaults,
    Loaded,
    Recovered,
    DefaultsAfterInvalid,
    Saved,
    InvalidSettings,
    UnsupportedVersion,
    Unavailable
}

public sealed record SettingsLoadResult(AppSettings Settings, SettingsStatus Status);

public sealed class SettingsStore
{
    private const int MaximumFileBytes = 16 * 1024;
    private static readonly SemaphoreSlim Access = new(1);
    private static readonly JsonDocumentOptions DocumentOptions = new() { AllowDuplicateProperties = false, MaxDepth = 8 };
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
        MaxDepth = 8,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    private readonly string directory;
    private readonly string mainPath;
    private readonly string backupPath;

    public SettingsStore(string directory)
    {
        this.directory = Path.GetFullPath(directory);
        mainPath = Path.Combine(this.directory, "settings.json");
        backupPath = Path.Combine(this.directory, "settings.backup.json");
    }

    public async Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        await Access.WaitAsync(cancellationToken).ConfigureAwait(false);
        var settings = new AppSettings();
        try
        {
            var main = await ReadAsync(mainPath, cancellationToken).ConfigureAwait(false);
            if (main.Settings is { } current)
                return new(current, SettingsStatus.Loaded);

            if (main.Status == FileStatus.UnsupportedVersion)
                return new(settings, SettingsStatus.UnsupportedVersion);

            var backup = await ReadAsync(backupPath, cancellationToken).ConfigureAwait(false);
            if (backup.Settings is { } previous)
            {
                settings = previous;
                await CommitAsync(previous, mainExists: main.Status != FileStatus.Missing, keepPreviousMain: false, cancellationToken)
                    .ConfigureAwait(false);
                return new(settings, SettingsStatus.Recovered);
            }

            if (backup.Status == FileStatus.UnsupportedVersion)
                return new(settings, SettingsStatus.UnsupportedVersion);

            return new(settings, main.Status == FileStatus.Missing && backup.Status == FileStatus.Missing
                ? SettingsStatus.Defaults
                : SettingsStatus.DefaultsAfterInvalid);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(settings, SettingsStatus.Unavailable);
        }
        finally
        {
            Access.Release();
        }
    }

    public async Task<SettingsStatus> SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        cancellationToken.ThrowIfCancellationRequested();
        if (!settings.IsValid())
            return SettingsStatus.InvalidSettings;

        await Access.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var main = await ReadAsync(mainPath, cancellationToken).ConfigureAwait(false);
            if (main.Status == FileStatus.UnsupportedVersion)
                return SettingsStatus.UnsupportedVersion;

            var backup = await ReadAsync(backupPath, cancellationToken).ConfigureAwait(false);
            if (backup.Status == FileStatus.UnsupportedVersion)
                return SettingsStatus.UnsupportedVersion;

            await CommitAsync(settings, mainExists: main.Status != FileStatus.Missing, keepPreviousMain: main.Settings is not null,
                cancellationToken).ConfigureAwait(false);
            return SettingsStatus.Saved;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return SettingsStatus.Unavailable;
        }
        finally
        {
            Access.Release();
        }
    }

    private static async Task<FileReadResult> ReadAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                bufferSize: 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (input.Length is <= 0 or > MaximumFileBytes)
                return new(FileStatus.Invalid);

            var bytes = new byte[(int)input.Length];
            await input.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
            using var json = JsonDocument.Parse(bytes, DocumentOptions);
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty("schemaVersion", out var schema)
                || schema.ValueKind != JsonValueKind.Number
                || !schema.TryGetInt32(out var version)
                || version < 1)
                return new(FileStatus.Invalid);

            if (version != AppSettings.CurrentSchemaVersion)
                return new(FileStatus.UnsupportedVersion);

            var settings = json.RootElement.Deserialize<AppSettings>(SerializerOptions);
            return settings is not null && settings.IsValid()
                ? new(FileStatus.Valid, settings)
                : new(FileStatus.Invalid);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(FileStatus.Missing);
        }
        catch (Exception exception) when (exception is JsonException or EndOfStreamException)
        {
            return new(FileStatus.Invalid);
        }
    }

    private async Task CommitAsync(AppSettings settings, bool mainExists, bool keepPreviousMain,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $"settings.{Guid.NewGuid():N}.tmp");
        var temporaryCreated = false;
        try
        {
            await using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 4096, FileOptions.Asynchronous))
            {
                temporaryCreated = true;
                await JsonSerializer.SerializeAsync(output, settings, SerializerOptions, cancellationToken).ConfigureAwait(false);
                await Task.Run(() => output.Flush(flushToDisk: true), cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (mainExists)
                File.Replace(temporaryPath, mainPath, keepPreviousMain ? backupPath : null);
            else
                File.Move(temporaryPath, mainPath);

            temporaryCreated = false;
        }
        finally
        {
            if (temporaryCreated)
                DeleteTemporaryFile(temporaryPath);
        }
    }

    private static void DeleteTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover staging file is ignored on subsequent reads.
        }
    }

    private enum FileStatus
    {
        Missing,
        Invalid,
        UnsupportedVersion,
        Valid
    }

    private readonly record struct FileReadResult(FileStatus Status, AppSettings? Settings = null);
}

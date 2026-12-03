using System.Globalization;
using System.Text;

namespace AITokenBar.Core.Runtime;

public enum LocalError
{
    SettingsUnavailable,
    InvalidSettingsDefaultsUsed
}

public sealed class LocalErrorLog(string directory, TimeProvider? clock = null)
{
    private const string Prefix = "errors-";
    private const string DateFormat = "yyyy-MM-dd";
    private const int MaximumDayBytes = 64 * 1024;
    private readonly string path = Path.GetFullPath(directory);
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim gate = new(1);
    private DateOnly? lastPruned;

    public Task PruneAsync() => AccessAsync(null);

    public Task RecordAsync(LocalError error)
    {
        if (!Enum.IsDefined(error))
            throw new ArgumentOutOfRangeException(nameof(error));
        return AccessAsync(error);
    }

    private async Task AccessAsync(LocalError? error)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (HasReparseAncestor(path))
                return;

            var now = time.GetUtcNow().UtcDateTime;
            var day = DateOnly.FromDateTime(now);
            if (day != lastPruned && Directory.Exists(path))
            {
                PruneFiles(day);
                lastPruned = day;
            }

            if (error is null)
                return;

            Directory.CreateDirectory(path);
            var file = Path.Combine(path, $"{Prefix}{day.ToString(DateFormat, CultureInfo.InvariantCulture)}.log");
            if (HasReparseAncestor(file))
                return;

            var entry = Encoding.UTF8.GetBytes($"{now:O} {error}\n");
            await using var stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.Read,
                bufferSize: 4096, FileOptions.Asynchronous);
            if (stream.Length <= MaximumDayBytes - entry.Length)
                await stream.WriteAsync(entry).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Diagnostics must never prevent settings or application startup.
        }
        finally
        {
            gate.Release();
        }
    }

    private void PruneFiles(DateOnly day)
    {
        foreach (var file in Directory.EnumerateFiles(path, "errors-*.log"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (DateOnly.TryParseExact(name.AsSpan(Prefix.Length), DateFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var fileDate) && day.DayNumber - fileDate.DayNumber >= 7 &&
                !HasReparseAncestor(file))
                File.Delete(file);
        }
    }

    private static bool HasReparseAncestor(string path)
    {
        for (string? part = path; part is not null; part = Path.GetDirectoryName(part))
        {
            try
            {
                if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                    return true;
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
            }
        }
        return false;
    }
}

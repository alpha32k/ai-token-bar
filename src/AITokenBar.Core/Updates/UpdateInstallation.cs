using System.Security.Cryptography;
using System.Text;

namespace AITokenBar.Core.Updates;

internal sealed record UpdatePackage(string Version, byte[] Manifest, byte[] Signature, Func<Stream> OpenSetup);

internal sealed class UpdateInstallation : IDisposable
{
    private const string OwnershipFile = ".owner";
    private const string RootName = "AITokenBar.UpdatePrototype";
    private const string ManifestName = "manifest.json";
    private const string SignatureName = "manifest.sig";
    private static ReadOnlySpan<byte> OwnerMarker => "AITokenBar.UpdatePrototype/1\n"u8;
    private readonly FileStream _lock;
    private readonly string _root;
    private readonly string _versions;
    internal SemaphoreSlim Operations { get; } = new(1);

    private UpdateInstallation(string root)
    {
        _root = root;
        _versions = Path.Combine(root, "versions");
        RequireDirectory(_versions);
        var lockedPath = Path.Combine(root, ".lock");
        CheckRegularIfPresent(lockedPath);
        _lock = new FileStream(lockedPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    internal string ActivePath => Path.Combine(_root, "active");
    private string JournalPath => Path.Combine(_root, "journal");

    internal static UpdateInstallation Create(string trustedParent)
    {
        var root = OwnedPath(trustedParent);
        if (GetAttributes(root) is not null)
            throw new IOException("Update root already exists.");

        Directory.CreateDirectory(root);
        RequireDirectory(root);
        CreateFile(Path.Combine(root, OwnershipFile), OwnerMarker);
        Directory.CreateDirectory(Path.Combine(root, "versions"));
        return Open(trustedParent);
    }

    internal static UpdateInstallation Open(string trustedParent)
    {
        var root = OwnedPath(trustedParent);
        RequireDirectory(root);
        if (!ReadBounded(Path.Combine(root, OwnershipFile), 128).AsSpan().SequenceEqual(OwnerMarker))
            throw new IOException("Unrecognized update root.");

        return new(root);
    }

    internal string ReadActive()
    {
        var fields = Encoding.ASCII.GetString(ReadBounded(ActivePath, 129)).Split('\n');
        if (fields is not [var version, ""] || UpdateVersion.Parse(version) is not { IsStable: true })
            throw new IOException("Invalid active version.");

        return version;
    }

    internal void SetActive(string version)
    {
        var asset = AssetPath(version);
        RequireRegular(asset);
        WriteAtomic(ActivePath, Encoding.ASCII.GetBytes(version + "\n"));
    }

    internal UpdateJournal? ReadJournal() => GetAttributes(JournalPath) is null
        ? null
        : UpdateJournal.Decode(ReadBounded(JournalPath, UpdateJournal.MaximumBytes));

    internal void SaveJournal(UpdateJournal journal) => WriteAtomic(JournalPath, journal.Encode());

    internal string AssetPath(string version) => Path.Combine(VersionDirectory(version), UpdateReleaseCatalog.SetupName);

    internal async Task<bool> VerifyVersionAsync(string version, byte[] pin, CancellationToken cancellation = default)
    {
        using var setup = await OpenVerifiedSetupAsync(version, pin, cancellation).ConfigureAwait(false);
        return setup is not null;
    }

    internal async Task<FileStream?> OpenVerifiedSetupAsync(string version, byte[] pin,
        CancellationToken cancellation = default)
    {
        var path = VersionDirectory(version);
        RequireDirectory(path);
        var manifest = ReadBounded(Path.Combine(path, ManifestName), UpdateReleaseCatalog.MaximumManifestBytes);
        var signature = ReadBounded(Path.Combine(path, SignatureName), UpdateReleaseCatalog.SignatureBytes);
        var verified = UpdateManifestVerifier.VerifyInstalled(manifest, signature, pin, version);
        if (verified is null)
            return null;

        var setup = OpenRead(AssetPath(version));
        var valid = false;
        try
        {
            if (!await verified.VerifySetupAsync(setup, cancellation).ConfigureAwait(false))
                return null;

            setup.Position = 0;
            valid = true;
            return setup;
        }
        finally
        {
            if (!valid)
                setup.Dispose();
        }
    }

    internal async Task<bool> StageAsync(UpdatePackage package, byte[] pin, CancellationToken cancellation = default)
    {
        if (package.Manifest.Length is 0 or > UpdateReleaseCatalog.MaximumManifestBytes ||
            package.Signature.Length != UpdateReleaseCatalog.SignatureBytes)
            return false;

        var manifestBytes = package.Manifest.ToArray();
        var signatureBytes = package.Signature.ToArray();
        var manifest = UpdateManifestVerifier.VerifyInstalled(manifestBytes, signatureBytes, pin, package.Version);
        if (manifest is null)
            return false;

        var destination = VersionDirectory(package.Version);
        if (GetAttributes(destination) is not null)
        {
            RequireDirectory(destination);
            var existing = ReadBounded(Path.Combine(destination, ManifestName), UpdateReleaseCatalog.MaximumManifestBytes);
            return existing.AsSpan().SequenceEqual(manifestBytes) &&
                await VerifyVersionAsync(package.Version, pin, cancellation).ConfigureAwait(false);
        }

        var privateStage = Path.Combine(_versions, $".stage-{Guid.NewGuid():N}");
        Directory.CreateDirectory(privateStage);
        var stagedSetup = Path.Combine(privateStage, UpdateReleaseCatalog.SetupName);
        try
        {
            await using (var source = package.OpenSetup())
            {
                if (!await CopyExactlyAsync(source, stagedSetup, manifest.SetupSize, cancellation).ConfigureAwait(false))
                    return false;
            }

            using (var setup = OpenRead(stagedSetup))
            {
                if (!await manifest.VerifySetupAsync(setup, cancellation).ConfigureAwait(false))
                    return false;
            }

            CreateFile(Path.Combine(privateStage, ManifestName), manifestBytes);
            CreateFile(Path.Combine(privateStage, SignatureName), signatureBytes);
            cancellation.ThrowIfCancellationRequested();
            Directory.Move(privateStage, destination);
            return true;
        }
        finally
        {
            DiscardStage(privateStage);
        }
    }

    internal bool HasFailed(UpdateVersion candidate)
    {
        var file = FailureMarker(candidate);
        if (GetAttributes(file) is null)
            return false;
        if (!ReadBounded(file, 129).AsSpan().SequenceEqual(Encoding.ASCII.GetBytes(candidate.PrecedenceKey + "\n")))
            throw new IOException("Invalid update failure record.");
        return true;
    }

    internal void RecordFailure(UpdateVersion candidate)
    {
        WriteAtomic(FailureMarker(candidate), Encoding.ASCII.GetBytes(candidate.PrecedenceKey + "\n"));
    }

    private string FailureMarker(UpdateVersion candidate)
    {
        var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(candidate.PrecedenceKey)));
        return Path.Combine(_root, "failed-" + key);
    }

    private static async Task<bool> CopyExactlyAsync(Stream source, string destination, long size,
        CancellationToken cancellation)
    {
        if (!source.CanRead || (source.CanSeek && source.Position != 0))
            return false;

        using var output = NewWriteStream(destination);
        var buffer = new byte[64 * 1024];
        var remaining = size;
        while (remaining > 0)
        {
            var count = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(remaining, buffer.Length)),
                cancellation).ConfigureAwait(false);
            if (count == 0)
                return false;

            await output.WriteAsync(buffer.AsMemory(0, count), cancellation).ConfigureAwait(false);
            remaining -= count;
        }

        if (await source.ReadAsync(buffer.AsMemory(0, 1), cancellation).ConfigureAwait(false) != 0)
            return false;

        output.Flush(flushToDisk: true);
        return true;
    }

    private string VersionDirectory(string version)
    {
        if (UpdateVersion.Parse(version) is not { IsStable: true })
            throw new IOException("Invalid version directory.");

        RequireDirectory(_versions);
        var directoryName = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(version)));
        var directory = Path.Combine(_versions, directoryName);
        if (GetAttributes(directory) is not null)
            RequireDirectory(directory);

        return directory;
    }

    private static string OwnedPath(string trustedParent)
    {
        if (!Path.IsPathFullyQualified(trustedParent))
            throw new IOException("Update parent must be absolute.");

        var parent = Path.GetFullPath(trustedParent);
        if (OperatingSystem.IsWindows() && (parent.Length < 3 || parent[1] != ':' ||
            !char.IsAsciiLetter(parent[0]) || new DriveInfo(Path.GetPathRoot(parent)!).DriveType != DriveType.Fixed))
            throw new IOException("Update parent must be on a fixed local drive.");

        for (var directory = new DirectoryInfo(parent); directory is not null; directory = directory.Parent)
            RequireDirectory(directory.FullName);

        return Path.Combine(parent, RootName);
    }

    private static byte[] ReadBounded(string path, int maximum)
    {
        using var stream = OpenRead(path);
        if (stream.Length is <= 0 || stream.Length > maximum)
            throw new IOException("Update record has invalid length.");

        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1)
            throw new IOException("Update record grew while reading.");

        return bytes;
    }

    private static FileStream OpenRead(string path)
    {
        RequireRegular(path);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private static FileStream NewWriteStream(string path) =>
        new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);

    private static void CreateFile(string path, ReadOnlySpan<byte> bytes)
    {
        using var stream = NewWriteStream(path);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private static void WriteAtomic(string path, ReadOnlySpan<byte> bytes)
    {
        CheckRegularIfPresent(path);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".write-{Guid.NewGuid():N}");
        try
        {
            CreateFile(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (GetAttributes(temporary) is not null)
                File.Delete(temporary);
        }
    }

    private static void DiscardStage(string directory)
    {
        if (GetAttributes(directory) is null)
            return;

        // A partial stage only contains these names. Preserve unexpected entries.
        RequireDirectory(directory);
        foreach (var name in new[] { UpdateReleaseCatalog.SetupName, ManifestName, SignatureName })
        {
            var path = Path.Combine(directory, name);
            CheckRegularIfPresent(path);
            File.Delete(path);
        }

        Directory.Delete(directory);
    }

    private static void CheckRegularIfPresent(string path)
    {
        if (GetAttributes(path) is not null)
            RequireRegular(path);
    }

    private static void RequireRegular(string path)
    {
        if (GetAttributes(path) is not { } attributes ||
            (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("Update file is missing or not a regular file.");
    }

    private static void RequireDirectory(string path)
    {
        if (GetAttributes(path) is not { } attributes || (attributes & FileAttributes.Directory) == 0 ||
            (attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Update directory is missing or unsafe.");
    }

    private static FileAttributes? GetAttributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public void Dispose() => _lock.Dispose();
}

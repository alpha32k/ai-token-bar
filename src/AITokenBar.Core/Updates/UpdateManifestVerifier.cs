using System.Buffers;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AITokenBar.Core.Updates;

public static class UpdateManifestVerifier
{
    private const int Schema = 1;
    private const string Product = "AITokenBar";
    private const string Platform = "windows";
    private const string Architecture = "x64";

    public static byte[] CreateUnsigned(string version, long setupSize, ReadOnlySpan<byte> sha256)
    {
        if (UpdateVersion.Parse(version) is not { IsStable: true } ||
            setupSize is <= 0 or > UpdateReleaseCatalog.MaximumSetupBytes || sha256.Length != 32)
            throw new ArgumentException("A stable version, bounded setup size and SHA-256 digest are required.");

        return WriteCanonical(version, setupSize, Convert.ToHexStringLower(sha256)).WrittenSpan.ToArray();
    }

    // The caller supplies the SubjectPublicKeyInfo pin bundled by the installed verifier.
    public static VerifiedUpdateManifest? Verify(ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> pinnedPublicKey, string expectedVersion, string installedVersion)
    {
        var installed = UpdateVersion.Parse(installedVersion);
        if (UpdateVersion.Parse(expectedVersion) is not { IsStable: true } candidate || installed is null ||
            candidate.CompareStableCandidateTo(installed) <= 0)
            return null;

        return VerifyInstalled(manifest, signature, pinnedPublicKey, expectedVersion);
    }

    internal static VerifiedUpdateManifest? VerifyInstalled(ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> pinnedPublicKey, string expectedVersion)
    {
        if (manifest.Length is 0 or > UpdateReleaseCatalog.MaximumManifestBytes ||
            signature.Length != UpdateReleaseCatalog.SignatureBytes || pinnedPublicKey.Length is 0 or > 1024 ||
            UpdateVersion.Parse(expectedVersion) is not { IsStable: true })
            return null;

        // Take one bounded copy so the parser receives the bytes checked by the verifier.
        var bytes = manifest.ToArray();
        try
        {
            using var key = RSA.Create();
            key.ImportSubjectPublicKeyInfo(pinnedPublicKey, out var bytesRead);
            if (bytesRead != pinnedPublicKey.Length || key.KeySize != UpdateReleaseCatalog.SignatureBytes * 8 ||
                !key.VerifyData(bytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
                return null;

            return ReadVerifiedBytes(bytes, expectedVersion);
        }
        catch (CryptographicException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static VerifiedUpdateManifest? ReadVerifiedBytes(byte[] bytes, string expectedVersion)
    {
        using var document = JsonDocument.Parse(bytes, new() { AllowDuplicateProperties = false, MaxDepth = 5 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || ReadInteger(root, "schema") != Schema ||
            ReadText(root, "product") != Product || ReadText(root, "version") != expectedVersion ||
            ReadText(root, "platform") != Platform || ReadText(root, "architecture") != Architecture ||
            ReadText(root, "repository") != UpdateReleaseCatalog.Repository ||
            !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array ||
            assets.GetArrayLength() != 1)
            return null;

        var setup = assets[0];
        if (setup.ValueKind != JsonValueKind.Object || ReadText(setup, "name") != UpdateReleaseCatalog.SetupName ||
            ReadInteger(setup, "size") is not (> 0 and <= UpdateReleaseCatalog.MaximumSetupBytes) ||
            ReadText(setup, "sha256") is not { Length: 64 } digest ||
            !digest.All(character => char.IsAsciiDigit(character) || character is >= 'a' and <= 'f'))
            return null;

        var size = ReadInteger(setup, "size")!.Value;
        var canonical = WriteCanonical(expectedVersion, size, digest);
        return bytes.AsSpan().SequenceEqual(canonical.WrittenSpan)
            ? new(expectedVersion, size, Convert.FromHexString(digest))
            : null;
    }

    private static ArrayBufferWriter<byte> WriteCanonical(string version, long size, string digest)
    {
        var buffer = new ArrayBufferWriter<byte>();
        // All strings have already been restricted to constants, SemVer ASCII, or lowercase hexadecimal.
        using var writer = new Utf8JsonWriter(buffer, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        writer.WriteStartObject();
        writer.WriteNumber("schema", Schema);
        writer.WriteString("product", Product);
        writer.WriteString("version", version);
        writer.WriteString("platform", Platform);
        writer.WriteString("architecture", Architecture);
        writer.WriteString("repository", UpdateReleaseCatalog.Repository);
        writer.WriteStartArray("assets");
        writer.WriteStartObject();
        writer.WriteString("name", UpdateReleaseCatalog.SetupName);
        writer.WriteNumber("size", size);
        writer.WriteString("sha256", digest);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        return buffer;
    }

    private static string? ReadText(JsonElement element, string property) =>
        element.TryGetProperty(property, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() : null;

    private static long? ReadInteger(JsonElement element, string property) =>
        element.TryGetProperty(property, out var item) && item.ValueKind == JsonValueKind.Number &&
        item.TryGetInt64(out var number) ? number : null;
}

public sealed class VerifiedUpdateManifest
{
    private readonly byte[] _sha256;

    internal VerifiedUpdateManifest(string version, long size, byte[] sha256)
    {
        Version = version;
        SetupSize = size;
        _sha256 = sha256;
    }

    public string Version { get; }
    public long SetupSize { get; }

    // The caller supplies the entire staged asset starting at byte zero and owns the stream.
    public async ValueTask<bool> VerifySetupAsync(Stream setup, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!setup.CanRead || (setup.CanSeek && setup.Position != 0))
            return false;

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        var remaining = SetupSize;
        while (remaining > 0)
        {
            var count = await setup.ReadAsync(buffer.AsMemory(0, (int)Math.Min(remaining, buffer.Length)),
                cancellationToken).ConfigureAwait(false);
            if (count == 0)
                return false;

            hash.AppendData(buffer.AsSpan(0, count));
            remaining -= count;
        }

        var extra = await setup.ReadAsync(buffer.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
        return extra == 0 && CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), _sha256);
    }
}

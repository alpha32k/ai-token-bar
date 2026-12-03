using System.Globalization;
using System.Text.Json;
using System.Text.Unicode;

namespace AITokenBar.Core.Updates;

public enum UpdateReleaseStatus
{
    InvalidMetadata,
    NoUpdate,
    UpdateAvailable
}

public readonly record struct UpdateReleaseResult(UpdateReleaseStatus Status, UpdateRelease? Release = null);

public sealed class UpdateRelease
{
    internal UpdateRelease(string version, Uri setupUri, Uri manifestUri, Uri signatureUri)
    {
        Version = version;
        SetupUri = setupUri;
        ManifestUri = manifestUri;
        SignatureUri = signatureUri;
    }

    public string Version { get; }
    public Uri SetupUri { get; }
    public Uri ManifestUri { get; }
    public Uri SignatureUri { get; }
}

public static class UpdateReleaseCatalog
{
    internal const string Repository = "alpha32k/ai-token-bar";
    internal const string SetupName = "Setup.exe";
    internal const int MaximumManifestBytes = 4096;
    internal const int SignatureBytes = 384;
    internal const long MaximumSetupBytes = 1024 * 1024 * 1024;

    private const string ManifestName = "manifest.json";
    private const string SignatureName = "manifest.sig";
    private const int MaximumMetadataBytes = 1024 * 1024;
    private const int MaximumPageSize = 100;
    private const string BrowserReleaseRoot = "https://github.com/" + Repository + "/releases/download/";

    public static Uri Endpoint { get; } = new("https://api.github.com/repos/" + Repository + "/releases");

    // Selects from one GitHub release page. The caller controls pagination.
    public static UpdateReleaseResult Select(ReadOnlyMemory<byte> metadata, string installedVersion)
    {
        var installed = UpdateVersion.Parse(installedVersion);
        if (installed is null || metadata.Length is 0 or > MaximumMetadataBytes || !Utf8.IsValid(metadata.Span))
            return default;

        try
        {
            using var document = JsonDocument.Parse(metadata, new() { AllowDuplicateProperties = false, MaxDepth = 16 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() > MaximumPageSize)
                return default;

            return SelectHighest(root, installed);
        }
        catch (JsonException)
        {
            return default;
        }
        catch (InvalidOperationException)
        {
            return default;
        }
    }

    private static UpdateReleaseResult SelectHighest(JsonElement page, UpdateVersion installed)
    {
        UpdateVersion? highest = null;
        JsonElement selected = default;
        string? selectedTag = null;
        var ambiguous = false;
        foreach (var release in page.EnumerateArray())
        {
            if (release.ValueKind != JsonValueKind.Object || ReadInteger(release, "id") is not { } id || id <= 0 ||
                !IsBoolean(release, "draft") || !IsBoolean(release, "prerelease"))
                return default;

            if (ReadText(release, "url") != Endpoint.AbsoluteUri + "/" + id.ToString(CultureInfo.InvariantCulture))
                return default;

            var tag = ReadText(release, "tag_name");
            if (tag is null || release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean())
                continue;

            var candidate = UpdateVersion.Parse(tag.StartsWith('v') ? tag[1..] : tag);
            if (candidate is not { IsStable: true } || candidate.CompareStableCandidateTo(installed) <= 0)
                continue;

            var comparison = highest is null ? 1 : candidate.CompareStableCandidateTo(highest);
            if (comparison == 0)
                ambiguous = true;
            if (comparison <= 0)
                continue;

            highest = candidate;
            selected = release;
            selectedTag = tag;
            ambiguous = false;
        }

        if (highest is null)
            return new(UpdateReleaseStatus.NoUpdate);

        var releaseInfo = ambiguous ? null : ParseAssets(selected, selectedTag!, highest.Text);
        return releaseInfo is null ? default : new(UpdateReleaseStatus.UpdateAvailable, releaseInfo);
    }

    private static UpdateRelease? ParseAssets(JsonElement release, string tag, string version)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array ||
            assets.GetArrayLength() != 3)
            return null;

        var escapedTag = Uri.EscapeDataString(tag);
        var urls = new Dictionary<string, Uri>(StringComparer.Ordinal);
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object || ReadText(asset, "state") != "uploaded")
                return null;

            var name = ReadText(asset, "name");
            var size = ReadInteger(asset, "size");
            var validSize = name switch
            {
                SetupName => size is > 0 and <= MaximumSetupBytes,
                ManifestName => size is > 0 and <= MaximumManifestBytes,
                SignatureName => size == SignatureBytes,
                _ => false
            };
            if (!validSize)
                return null;

            var expected = BrowserReleaseRoot + escapedTag + "/" + name;
            var reported = ReadText(asset, "browser_download_url");
            if (reported != expected && reported != BrowserReleaseRoot + tag + "/" + name)
                return null;

            if (!urls.TryAdd(name!, new(expected)))
                return null;
        }

        return new(version, urls[SetupName], urls[ManifestName], urls[SignatureName]);
    }

    private static string? ReadText(JsonElement element, string property) =>
        element.TryGetProperty(property, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() : null;

    private static long? ReadInteger(JsonElement element, string property) =>
        element.TryGetProperty(property, out var item) && item.ValueKind == JsonValueKind.Number &&
        item.TryGetInt64(out var number) ? number : null;

    private static bool IsBoolean(JsonElement element, string property) =>
        element.TryGetProperty(property, out var item) && item.ValueKind is JsonValueKind.False or JsonValueKind.True;
}

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AITokenBar.Core.Updates;

namespace AITokenBar.Foundation.Tests;

internal static class UpdateTests
{
    private const string Repository = "alpha32k/ai-token-bar";
    private static readonly byte[] Setup = "synthetic setup"u8.ToArray();

    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(SelectsHighestStableVersion), SelectsHighestStableVersion),
        (nameof(StableSupersedesInstalledPrerelease), StableSupersedesInstalledPrerelease),
        (nameof(RejectsInvalidAndAmbiguousReleaseMetadata), RejectsInvalidAndAmbiguousReleaseMetadata),
        (nameof(RejectsWrongReleaseRepositoryAndAssets), RejectsWrongReleaseRepositoryAndAssets),
        (nameof(VerifiesCanonicalManifestAndExactAssetStream), VerifiesCanonicalManifestAndExactAssetStream),
        (nameof(RejectsInvalidSignaturesAndKeySizes), RejectsInvalidSignaturesAndKeySizes),
        (nameof(RejectsSignedMalformedOrMismatchedManifest), RejectsSignedMalformedOrMismatchedManifest),
        (nameof(RejectsSignedManifestReplay), RejectsSignedManifestReplay),
        (nameof(RejectsAlteredTruncatedOrExtendedSetup), RejectsAlteredTruncatedOrExtendedSetup),
        (nameof(VerifySetupHonorsCancellation), VerifySetupHonorsCancellation),
        (nameof(UpdateCommitRequiresRollbackCopyAndHealth), UpdateCommitRequiresRollbackCopyAndHealth),
        (nameof(UpdateInterruptionRequiresRestoringAfterActivation), UpdateInterruptionRequiresRestoringAfterActivation),
        (nameof(UpdateRestoreFailureRequiresManualRecovery), UpdateRestoreFailureRequiresManualRecovery)
    ];

    private static Task SelectsHighestStableVersion()
    {
        var result = Select("1.8.0", Release("v1.9.0", 1), Release("v1.10.0", 2),
            Release("v2.0.0", 3, draft: true), Release("v3.0.0", 4, prerelease: true),
            Release("v4.0.0-rc.1", 5), Release("v01.2.0", 6), Release("v5.0", 7));
        Assert.Equal(UpdateReleaseStatus.UpdateAvailable, result.Status);
        Assert.Equal("1.10.0", result.Release!.Version);
        Assert.Equal("https://github.com/alpha32k/ai-token-bar/releases/download/v1.10.0/Setup.exe",
            result.Release.SetupUri.AbsoluteUri);
        return Task.CompletedTask;
    }

    private static Task StableSupersedesInstalledPrerelease()
    {
        var release = Release("v1.2.3+build.7", 1);
        Assert.Equal(UpdateReleaseStatus.UpdateAvailable, Select("1.2.3-alpha.3", release).Status);
        Assert.Equal("1.2.3+build.7", Select("1.2.3-alpha.3", release).Release!.Version);
        Assert.Equal(UpdateReleaseStatus.NoUpdate, Select("1.2.3+build.6", release).Status);
        Assert.Equal(UpdateReleaseStatus.NoUpdate, Select("1.3.0", release).Status);
        Assert.Equal(UpdateReleaseStatus.NoUpdate, Select("1.2.3", Release("v1.2.4-rc.01", 1)).Status);
        return Task.CompletedTask;
    }

    private static Task RejectsInvalidAndAmbiguousReleaseMetadata()
    {
        Assert.Equal(UpdateReleaseStatus.InvalidMetadata, Select("1.0.0-01", Release("v2.0.0", 1)).Status);
        Assert.Equal(UpdateReleaseStatus.InvalidMetadata, Select("1.0.0", Release("v2.0.0", 1),
            Release("2.0.0+rebuild", 2)).Status);
        foreach (var invalid in new[] { "{}"u8.ToArray(), "["u8.ToArray(), new byte[1024 * 1024 + 1],
                     "[{\"draft\":false,\"draft\":true}]"u8.ToArray() })
            Assert.Equal(UpdateReleaseStatus.InvalidMetadata, UpdateReleaseCatalog.Select(invalid, "1.0.0").Status);
        return Task.CompletedTask;
    }

    private static Task RejectsWrongReleaseRepositoryAndAssets()
    {
        foreach (var release in new[]
        {
            Release("v2.0.0", 2, repository: "other/ai-token-bar"),
            Release("v2.0.0", 2, assets: ["Setup.exe", "manifest.json"]),
            Release("v2.0.0", 2, assets: ["Setup.exe", "manifest.json", "manifest.sig", "../run.exe"]),
            Release("v2.0.0", 2, assets: ["Setup.exe", "manifest.json", "manifest.json"]),
            Release("v2.0.0", 2, assetHost: "other.example")
        })
            Assert.Equal(UpdateReleaseStatus.InvalidMetadata, Select("1.0.0", Release("v1.5.0", 1), release).Status);
        return Task.CompletedTask;
    }

    private static async Task VerifiesCanonicalManifestAndExactAssetStream()
    {
        using var key = RSA.Create(3072);
        var manifest = CanonicalManifest();
        var checkedManifest = Verify(key, manifest);
        Assert.True(checkedManifest is not null);
        Assert.Equal("2.0.0", checkedManifest!.Version);
        Assert.Equal(Setup.LongLength, checkedManifest.SetupSize);
        using var stream = new MemoryStream(Setup);
        Assert.True(await checkedManifest.VerifySetupAsync(stream));
        Assert.True(stream.CanRead);
    }

    private static Task RejectsInvalidSignaturesAndKeySizes()
    {
        using var key = RSA.Create(3072);
        using var wrongKey = RSA.Create(3072);
        using var weakKey = RSA.Create(2048);
        var manifest = CanonicalManifest();
        var sig = Sign(key, manifest);
        Assert.True(UpdateManifestVerifier.Verify(manifest, sig, wrongKey.ExportSubjectPublicKeyInfo(), "2.0.0", "1.0.0") is null);
        Assert.True(UpdateManifestVerifier.Verify(manifest, sig[..^1], key.ExportSubjectPublicKeyInfo(), "2.0.0", "1.0.0") is null);
        Assert.True(UpdateManifestVerifier.Verify(manifest, key.SignData(manifest, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1), key.ExportSubjectPublicKeyInfo(), "2.0.0", "1.0.0") is null);
        Assert.True(UpdateManifestVerifier.Verify(manifest, sig, [1, 2, 3], "2.0.0", "1.0.0") is null);
        Assert.True(Verify(weakKey, manifest) is null);
        manifest[4] ^= 1;
        Assert.True(UpdateManifestVerifier.Verify(manifest, sig, key.ExportSubjectPublicKeyInfo(), "2.0.0", "1.0.0") is null);
        return Task.CompletedTask;
    }

    private static Task RejectsSignedMalformedOrMismatchedManifest()
    {
        using var key = RSA.Create(3072);
        var manifest = Encoding.UTF8.GetString(CanonicalManifest());
        foreach (var invalid in new[]
        {
            "\uFEFF" + manifest, " " + manifest, manifest + "\n", manifest.Replace("\"schema\":1", "\"schema\":2"),
            manifest.Replace("\"schema\":1", "\"schema\":1,\"schema\":1"),
            manifest.Replace("\"schema\":1", "\"schema\":1,\"unknown\":true"),
            manifest.Replace("\"schema\":1,\"product\":\"AITokenBar\"", "\"product\":\"AITokenBar\",\"schema\":1"),
            manifest.Replace("AITokenBar", "OtherApp"), manifest.Replace("2.0.0", "2.0.1"),
            manifest.Replace("windows", "linux"), manifest.Replace("x64", "arm64"),
            manifest.Replace(Repository, "other/repo"), manifest.Replace("Setup.exe", "../Setup.exe"),
            manifest.Replace("\"size\":15", "\"size\":0"),
            manifest.Replace("\"size\":15", "\"size\":1073741825"),
            manifest.Replace(Convert.ToHexStringLower(SHA256.HashData(Setup)), "bad")
        })
            Assert.True(Verify(key, Encoding.UTF8.GetBytes(invalid)) is null);
        return Task.CompletedTask;
    }

    private static Task RejectsSignedManifestReplay()
    {
        using var key = RSA.Create(3072);
        var manifest = CanonicalManifest();
        var signature = Sign(key, manifest);
        var pin = key.ExportSubjectPublicKeyInfo();
        Assert.True(UpdateManifestVerifier.Verify(manifest, signature, pin, "2.0.0", "2.0.0") is null);
        Assert.True(UpdateManifestVerifier.Verify(manifest, signature, pin, "2.0.0", "3.0.0") is null);
        Assert.True(UpdateManifestVerifier.Verify(manifest, signature, pin, "2.0.0", "2.0.0-beta.1") is not null);
        return Task.CompletedTask;
    }

    private static async Task RejectsAlteredTruncatedOrExtendedSetup()
    {
        using var key = RSA.Create(3072);
        var checkedManifest = Verify(key, CanonicalManifest())!;
        foreach (var bad in new[] { "synthetic Setup"u8.ToArray(), Setup[..^1], [.. Setup, (byte)0] })
        {
            using var stream = new MemoryStream(bad);
            Assert.True(!await checkedManifest.VerifySetupAsync(stream));
        }

        using var offset = new MemoryStream([(byte)0, .. Setup]);
        offset.Position = 1;
        Assert.True(!await checkedManifest.VerifySetupAsync(offset));
    }

    private static async Task VerifySetupHonorsCancellation()
    {
        using var key = RSA.Create(3072);
        var checkedManifest = Verify(key, CanonicalManifest())!;
        using var cancellation = new CancellationTokenSource();
        using var stream = new MemoryStream(Setup);
        cancellation.Cancel();
        try
        {
            await checkedManifest.VerifySetupAsync(stream, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        throw new InvalidOperationException("Expected the canceled setup verification to throw.");
    }

    private static Task UpdateCommitRequiresRollbackCopyAndHealth()
    {
        Assert.Equal<UpdateTransactionStage?>(null,
            UpdateTransaction.Next(UpdateTransactionStage.Preparing, UpdateTransactionEvent.ActivationStarting));
        var prepared = After(UpdateTransactionStage.Preparing, UpdateTransactionEvent.RollbackCopyVerified);
        Assert.Equal(UpdateTransactionStage.RollbackReady, prepared);
        var activating = After(prepared, UpdateTransactionEvent.ActivationStarting);
        Assert.Equal(UpdateTransactionStage.Activating, activating);
        Assert.Equal<UpdateTransactionStage?>(null,
            UpdateTransaction.Next(activating, UpdateTransactionEvent.HealthConfirmed));
        var started = After(activating, UpdateTransactionEvent.CandidateStarted);
        Assert.Equal(UpdateTransactionStage.AwaitingHealth, started);
        var committed = After(started, UpdateTransactionEvent.HealthConfirmed);
        Assert.Equal(UpdateTransactionStage.Committed, committed);
        Assert.Equal<UpdateTransactionStage?>(null,
            UpdateTransaction.Next(committed, UpdateTransactionEvent.Failed));
        return Task.CompletedTask;
    }

    private static Task UpdateInterruptionRequiresRestoringAfterActivation()
    {
        Assert.Equal(UpdateTransactionStage.Aborted,
            After(UpdateTransactionStage.RollbackReady, UpdateTransactionEvent.Interrupted));
        Assert.Equal(UpdateTransactionStage.Aborted,
            After(UpdateTransactionStage.Preparing, UpdateTransactionEvent.Failed));
        Assert.Equal(UpdateTransactionStage.Restoring,
            After(UpdateTransactionStage.Activating, UpdateTransactionEvent.Interrupted));
        Assert.Equal(UpdateTransactionStage.Restoring,
            After(UpdateTransactionStage.AwaitingHealth, UpdateTransactionEvent.Failed));
        Assert.Equal(UpdateTransactionStage.Restoring,
            After(UpdateTransactionStage.Restoring, UpdateTransactionEvent.Interrupted));
        Assert.Equal(UpdateTransactionStage.Restored,
            After(UpdateTransactionStage.Restoring, UpdateTransactionEvent.PreviousVersionRestored));
        return Task.CompletedTask;
    }

    private static Task UpdateRestoreFailureRequiresManualRecovery()
    {
        var recovery = After(UpdateTransactionStage.Restoring, UpdateTransactionEvent.Failed);
        Assert.Equal(UpdateTransactionStage.RecoveryRequired, recovery);
        Assert.Equal<UpdateTransactionStage?>(null,
            UpdateTransaction.Next(recovery, UpdateTransactionEvent.ActivationStarting));
        Assert.Equal<UpdateTransactionStage?>(null,
            UpdateTransaction.Next(recovery, UpdateTransactionEvent.PreviousVersionRestored));
        return Task.CompletedTask;
    }

    private static UpdateTransactionStage After(UpdateTransactionStage stage, UpdateTransactionEvent occurrence) =>
        UpdateTransaction.Next(stage, occurrence) ?? throw new InvalidOperationException("Expected a transition.");

    private static UpdateReleaseResult Select(string installed, params object[] releases) =>
        UpdateReleaseCatalog.Select(JsonSerializer.SerializeToUtf8Bytes(releases), installed);

    private static object Release(string tag, int id, bool draft = false, bool prerelease = false,
        string repository = Repository, string[]? assets = null, string assetHost = "github.com") => new
    {
        id, tag_name = tag, draft, prerelease, url = $"https://api.github.com/repos/{repository}/releases/{id}",
        assets = (assets ?? ["Setup.exe", "manifest.json", "manifest.sig"]).Select(name => new
        {
            name, size = name == "manifest.sig" ? 384 : name == "Setup.exe" ? Setup.Length : 280, state = "uploaded",
            browser_download_url = $"https://{assetHost}/{repository}/releases/download/{Uri.EscapeDataString(tag)}/{name}"
        }).ToArray()
    };

    private static byte[] CanonicalManifest() => Encoding.UTF8.GetBytes(
        "{\"schema\":1,\"product\":\"AITokenBar\",\"version\":\"2.0.0\",\"platform\":\"windows\",\"architecture\":\"x64\",\"repository\":\"alpha32k/ai-token-bar\",\"assets\":[{\"name\":\"Setup.exe\",\"size\":15,\"sha256\":\"" +
        Convert.ToHexStringLower(SHA256.HashData(Setup)) + "\"}]}");

    private static byte[] Sign(RSA key, byte[] manifest) => key.SignData(manifest, HashAlgorithmName.SHA256,
        RSASignaturePadding.Pss);

    private static VerifiedUpdateManifest? Verify(RSA key, byte[] manifest) =>
        UpdateManifestVerifier.Verify(manifest, Sign(key, manifest), key.ExportSubjectPublicKeyInfo(), "2.0.0", "1.0.0");
}

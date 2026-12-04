using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using AITokenBar.Core.Updates;

namespace AITokenBar.Foundation.Tests;

internal static class UpdateRecoveryTests
{
    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(SignedUpdateCommitsAfterHealth), SignedUpdateCommitsAfterHealth),
        (nameof(FailedHealthRestoresVerifiedPreviousVersion), FailedHealthRestoresVerifiedPreviousVersion),
        (nameof(UnstoppedCandidateRequiresManualRecovery), UnstoppedCandidateRequiresManualRecovery),
        (nameof(InterruptedActivationRecoversFromDisk), InterruptedActivationRecoversFromDisk),
        (nameof(CorruptRollbackCopyRequiresRecoveryWithoutRepointing), CorruptRollbackCopyRequiresRecoveryWithoutRepointing),
        (nameof(UnsignedPayloadAndUnownedRootAreRejected), UnsignedPayloadAndUnownedRootAreRejected),
        (nameof(LateManifestMutationCannotPoisonStaging), LateManifestMutationCannotPoisonStaging),
        (nameof(KnownFailureSurvivesLaterFailedUpdate), KnownFailureSurvivesLaterFailedUpdate),
        (nameof(RecoveryWaitsForActiveTransaction), RecoveryWaitsForActiveTransaction),
        (nameof(LaunchErrorRestoresPreviousVersion), LaunchErrorRestoresPreviousVersion),
        (nameof(ChangedRollbackCopyPreventsActivation), ChangedRollbackCopyPreventsActivation),
        (nameof(HostilePointerAndConcurrentWriterAreRejected), HostilePointerAndConcurrentWriterAreRejected)
    ];

    private static async Task SignedUpdateCommitsAfterHealth()
    {
        using var fixture = new Fixture();
        await fixture.Seed();
        using (var install = UpdateInstallation.Open(fixture.Path))
        {
            var runner = new UpdateRunner(install, fixture.Pin);
            var result = await runner.ApplyAsync(fixture.Bundle("2.0.0"), false, (version, _) =>
            {
                Assert.Equal("2.0.0", version);
                Assert.Equal("2.0.0", install.ReadActive());
                Assert.Equal(UpdateTransactionStage.AwaitingHealth, install.ReadJournal()!.Stage);
                return Task.FromResult(true);
            }, TimeSpan.FromSeconds(1));
            Assert.Equal(UpdateRunResult.Committed, result);
        }

        using var reopened = UpdateInstallation.Open(fixture.Path);
        Assert.Equal("2.0.0", reopened.ReadActive());
        Assert.Equal(UpdateTransactionStage.Committed, reopened.ReadJournal()!.Stage);
        Assert.True(await reopened.VerifyVersionAsync("1.0.0", fixture.Pin));
        Assert.Equal("compatible user preferences", File.ReadAllText(fixture.SettingsPath));
    }

    private static async Task FailedHealthRestoresVerifiedPreviousVersion()
    {
        using var fixture = new Fixture();
        await fixture.Seed();
        using var install = UpdateInstallation.Open(fixture.Path);
        var runner = new UpdateRunner(install, fixture.Pin);
        var bundle = fixture.Bundle("2.0.0");
        Assert.Equal(UpdateRunResult.Restored, await runner.ApplyAsync(bundle, false,
            async (_, cancellation) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellation);
                return false;
            }, TimeSpan.FromMilliseconds(50)));
        Assert.Equal("1.0.0", install.ReadActive());
        Assert.Equal(UpdateTransactionStage.Restored, install.ReadJournal()!.Stage);
        Assert.Equal(UpdateRunResult.RetryRequired, await runner.ApplyAsync(bundle, false, Healthy, TimeSpan.FromSeconds(1)));
        Assert.Equal(UpdateRunResult.Committed, await runner.ApplyAsync(bundle, true, Healthy, TimeSpan.FromSeconds(1)));
    }

    private static async Task UnstoppedCandidateRequiresManualRecovery()
    {
        using var fixture = new Fixture();
        await fixture.Seed();
        using var install = UpdateInstallation.Open(fixture.Path);
        var runner = new UpdateRunner(install, fixture.Pin, (_, _) => throw new InvalidOperationException("Unexpected restart."));
        var result = await runner.ApplyAsync(fixture.Bundle("2.0.0"), false,
            (_, _) => new TaskCompletionSource<bool>().Task, TimeSpan.FromMilliseconds(20));
        Assert.Equal(UpdateRunResult.ManualRecovery, result);
        Assert.Equal("2.0.0", install.ReadActive());
        Assert.Equal(UpdateTransactionStage.RecoveryRequired, install.ReadJournal()!.Stage);
    }

    private static async Task InterruptedActivationRecoversFromDisk()
    {
        using var fixture = new Fixture();
        await fixture.Seed();
        using (var install = UpdateInstallation.Open(fixture.Path))
        {
            Assert.True(await install.StageAsync(fixture.Bundle("2.0.0"), fixture.Pin));
            install.SaveJournal(new("1.0.0", "2.0.0", UpdateTransactionStage.Activating));
            install.SetActive("2.0.0");
        }

        using var restarted = UpdateInstallation.Open(fixture.Path);
        Assert.Equal(UpdateRunResult.Restored, await new UpdateRunner(restarted, fixture.Pin).RecoverAsync());
        Assert.Equal("1.0.0", restarted.ReadActive());
        Assert.Equal(UpdateTransactionStage.Restored, restarted.ReadJournal()!.Stage);
    }

    private static async Task CorruptRollbackCopyRequiresRecoveryWithoutRepointing()
    {
        using var fixture = new Fixture();
        await fixture.Seed();
        using (var install = UpdateInstallation.Open(fixture.Path))
        {
            Assert.True(await install.StageAsync(fixture.Bundle("2.0.0"), fixture.Pin));
            install.SaveJournal(new("1.0.0", "2.0.0", UpdateTransactionStage.Restoring));
            install.SetActive("2.0.0");
            File.WriteAllText(install.AssetPath("1.0.0"), "mutated rollback copy");
        }

        using var restarted = UpdateInstallation.Open(fixture.Path);
        Assert.Equal(UpdateRunResult.ManualRecovery, await new UpdateRunner(restarted, fixture.Pin).RecoverAsync());
        Assert.Equal("2.0.0", restarted.ReadActive());
        Assert.Equal(UpdateTransactionStage.RecoveryRequired, restarted.ReadJournal()!.Stage);
    }

    private static async Task UnsignedPayloadAndUnownedRootAreRejected()
    {
        using var fixture = new Fixture();
        Assert.Throws<IOException>(() => UpdateInstallation.Open(fixture.Path));
        await fixture.Seed();
        using var install = UpdateInstallation.Open(fixture.Path);
        var runner = new UpdateRunner(install, fixture.Pin);
        var invalid = fixture.Bundle("2.0.0") with { Signature = new byte[384] };
        Assert.Equal(UpdateRunResult.Rejected, await runner.ApplyAsync(invalid, false, Healthy, TimeSpan.FromSeconds(1)));
        var altered = fixture.Bundle("2.0.0") with { OpenSetup = () => new MemoryStream("modified"u8.ToArray()) };
        Assert.Equal(UpdateRunResult.Rejected, await runner.ApplyAsync(altered, false, Healthy, TimeSpan.FromSeconds(1)));
        Assert.Equal("1.0.0", install.ReadActive());
        Assert.True(install.ReadJournal() is null);
    }

    private static async Task HostilePointerAndConcurrentWriterAreRejected()
    {
        using var fixture = new Fixture();
        await fixture.Seed();
        using var install = UpdateInstallation.Open(fixture.Path);
        Assert.Throws<IOException>(() => UpdateInstallation.Open(fixture.Path));
        File.WriteAllText(install.ActivePath, "..\\..\\Unowned\n");
        Assert.Equal(UpdateRunResult.ManualRecovery, await new UpdateRunner(install, fixture.Pin).RecoverAsync());
        Assert.Equal("..\\..\\Unowned\n", File.ReadAllText(install.ActivePath));
        Assert.Throws<IOException>(() => install.AssetPath("..\\Unowned"));
    }

    private static async Task LateManifestMutationCannotPoisonStaging()
    {
        using var fixture = new Fixture();
        await fixture.Seed();
        using var install = UpdateInstallation.Open(fixture.Path);
        var runner = new UpdateRunner(install, fixture.Pin);
        var source = fixture.Bundle("2.0.0");
        var altered = source with { OpenSetup = () =>
        {
            source.Manifest[0] = 0;
            source.Signature[0] ^= 1;
            return source.OpenSetup();
        } };
        Assert.Equal(UpdateRunResult.Committed, await runner.ApplyAsync(altered, false, Healthy, TimeSpan.FromSeconds(1)));
        Assert.True(await install.VerifyVersionAsync("2.0.0", fixture.Pin));
    }

    private static async Task KnownFailureSurvivesLaterFailedUpdate()
    {
        using var fixture = new Fixture();
        await fixture.Seed();
        using (var install = UpdateInstallation.Open(fixture.Path))
        {
            var runner = new UpdateRunner(install, fixture.Pin);
            foreach (var version in new[] { "2.0.0", "3.0.0" })
                Assert.Equal(UpdateRunResult.Restored, await runner.ApplyAsync(fixture.Bundle(version), false,
                    (_, _) => Task.FromResult(false), TimeSpan.FromSeconds(1)));
        }

        using var restarted = UpdateInstallation.Open(fixture.Path);
        var restored = await new UpdateRunner(restarted, fixture.Pin).ApplyAsync(fixture.Bundle("2.0.0"),
            false, Healthy, TimeSpan.FromSeconds(1));
        Assert.Equal(UpdateRunResult.RetryRequired, restored);
        Assert.Equal("1.0.0", restarted.ReadActive());
    }

    private static Task<bool> Healthy(string version, CancellationToken cancellation) => Task.FromResult(true);

    private static async Task RecoveryWaitsForActiveTransaction()
    {
        using var fixture = new Fixture();
        await fixture.Seed();
        using var install = UpdateInstallation.Open(fixture.Path);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var health = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var installing = new UpdateRunner(install, fixture.Pin).ApplyAsync(fixture.Bundle("2.0.0"), false, (_, _) =>
        {
            waiting.SetResult();
            return health.Task;
        }, TimeSpan.FromSeconds(5), deadline.Token);
        await waiting.Task.WaitAsync(deadline.Token);
        var recovery = new UpdateRunner(install, fixture.Pin).RecoverAsync(deadline.Token);
        Assert.True(!recovery.IsCompleted);
        health.SetResult(true);
        Assert.Equal(UpdateRunResult.Committed, await installing);
        Assert.Equal(UpdateRunResult.Ready, await recovery);
        Assert.Equal("2.0.0", install.ReadActive());
    }

    private static async Task LaunchErrorRestoresPreviousVersion()
    {
        using var fixture = new Fixture();
        await fixture.Seed();
        using var install = UpdateInstallation.Open(fixture.Path);
        var result = await new UpdateRunner(install, fixture.Pin).ApplyAsync(fixture.Bundle("2.0.0"), false,
            (_, _) => throw new Win32Exception(2), TimeSpan.FromSeconds(1));
        Assert.Equal(UpdateRunResult.Restored, result);
        Assert.Equal("1.0.0", install.ReadActive());
    }

    private static async Task ChangedRollbackCopyPreventsActivation()
    {
        using var fixture = new Fixture();
        await fixture.Seed();
        using var install = UpdateInstallation.Open(fixture.Path);
        var package = fixture.Bundle("2.0.0");
        var altered = package with { OpenSetup = () =>
        {
            File.WriteAllText(install.AssetPath("1.0.0"), "changed during staging");
            return package.OpenSetup();
        } };
        var result = await new UpdateRunner(install, fixture.Pin).ApplyAsync(altered, false,
            (_, _) => throw new Exception("The candidate must never launch."), TimeSpan.FromSeconds(1));
        Assert.Equal(UpdateRunResult.ManualRecovery, result);
        Assert.Equal("1.0.0", install.ReadActive());
        Assert.True(install.ReadJournal() is null);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TemporarySettings _temporary = new();
        private readonly RSA _key = RSA.Create(3072);

        public string Path => _temporary.DirectoryPath;
        public string SettingsPath => _temporary.MainPath;
        public byte[] Pin => _key.ExportSubjectPublicKeyInfo();

        public async Task Seed()
        {
            File.WriteAllText(SettingsPath, "compatible user preferences");
            using var install = UpdateInstallation.Create(Path);
            Assert.True(await install.StageAsync(Bundle("1.0.0"), Pin));
            install.SetActive("1.0.0");
        }

        public UpdatePackage Bundle(string version)
        {
            var bytes = Encoding.UTF8.GetBytes($"isolated signed fixture {version}");
            var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var manifest = Encoding.UTF8.GetBytes(
                FormattableString.Invariant($"{{\"schema\":1,\"product\":\"AITokenBar\",\"version\":\"{version}\",\"platform\":\"windows\",\"architecture\":\"x64\",\"repository\":\"alpha32k/ai-token-bar\",\"assets\":[{{\"name\":\"Setup.exe\",\"size\":{bytes.Length},\"sha256\":\"{digest}\"}}]}}"));
            var signature = _key.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            return new(version, manifest, signature, () => new MemoryStream(bytes));
        }

        public void Dispose()
        {
            _key.Dispose();
            _temporary.Dispose();
        }
    }
}

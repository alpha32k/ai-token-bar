using System.Security.Cryptography;
using System.Text;
using AITokenBar.Core.Updates;
using AITokenBar.Updater;

if (args.Length != 0)
    return 64;

using var key = RSA.Create(3072);
var pin = key.ExportSubjectPublicKeyInfo();
var root = Directory.CreateTempSubdirectory("AITokenBar-update-integration-");
try
{
    using var install = UpdateInstallation.Create(root.FullName);
    Require(await install.StageAsync(Load("1.0.0"), pin), "signed initial fixture");
    install.SetActive("1.0.0");

    var attempted = new List<string>();
    async Task<bool> Probe(string version, CancellationToken cancellation)
    {
        attempted.Add(version);
        return await UpdateProcessHealth.ProbeAsync(install, version, pin, TimeSpan.FromSeconds(4), cancellation);
    }

    var runner = new UpdateRunner(install, pin, Probe);
    var committed = await runner.ApplyAsync(Load("2.0.0"), false, Probe, TimeSpan.FromSeconds(10));
    Require(committed == UpdateRunResult.Committed && install.ReadActive() == "2.0.0",
        "candidate executable started, returned the matching health response and committed");
    Require(attempted.SequenceEqual(["2.0.0"]), "only the candidate started for commit");
    Console.WriteLine("PASS signed executable startup and commit");

    attempted.Clear();
    var restored = await runner.ApplyAsync(Load("3.0.0"), false, Probe, TimeSpan.FromSeconds(10));
    Require(restored == UpdateRunResult.Restored && install.ReadActive() == "2.0.0",
        "candidate quit without acknowledging health, then the previous executable restarted");
    Require(attempted.SequenceEqual(["3.0.0", "2.0.0"]), "failed candidate and verified previous process both started");
    Console.WriteLine("PASS signed executable crash and previous-version restart");

    var retry = await runner.ApplyAsync(Load("3.0.0"), false, Probe, TimeSpan.FromSeconds(10));
    Require(retry == UpdateRunResult.RetryRequired && attempted.Count == 2, "failed executable is not started again automatically");
    Console.WriteLine("PASS durable retry guard");

    attempted.Clear();
    var timedOut = await runner.ApplyAsync(Load("4.0.0"), false, Probe, TimeSpan.FromSeconds(10));
    Require(timedOut == UpdateRunResult.Restored && install.ReadActive() == "2.0.0",
        "a silent candidate is stopped before the previous executable restarts");
    Require(attempted.SequenceEqual(["4.0.0", "2.0.0"]), "the health timeout restarted the previous executable");
    using var stoppedCandidate = File.Open(install.AssetPath("4.0.0"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    Console.WriteLine("PASS silent signed candidate stopped before rollback");
}
finally
{
    root.Delete(recursive: true);
}

return 0;

UpdatePackage Load(string version)
{
    var filename = Path.Combine(AppContext.BaseDirectory, "fixtures", $"AITokenBar.UpdateFixture.{version}.exe");
    var bytes = File.ReadAllBytes(filename);
    var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
    var manifest = Encoding.UTF8.GetBytes(
        FormattableString.Invariant($"{{\"schema\":1,\"product\":\"AITokenBar\",\"version\":\"{version}\",\"platform\":\"windows\",\"architecture\":\"x64\",\"repository\":\"alpha32k/ai-token-bar\",\"assets\":[{{\"name\":\"Setup.exe\",\"size\":{bytes.Length},\"sha256\":\"{digest}\"}}]}}"));
    var signature = key.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
    return new(version, manifest, signature, () => new MemoryStream(bytes));
}

static void Require(bool condition, string scenario)
{
    if (!condition)
        throw new InvalidOperationException($"Update integration check failed: {scenario}.");
}

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using AITokenBar.Core.Providers;
using AITokenBar.Providers.Statusline;

namespace AITokenBar.Foundation.Tests;

internal static class StatuslineCallbackTests
{
    private static readonly DateTimeOffset Observation = ProviderContractTests.Observation;
    private static readonly TimeProvider Clock = new FixedClock();

    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(CallbackForwardsOnlyAllowedQuota), CallbackForwardsOnlyAllowedQuota),
        (nameof(CallbackDropsUnusableAndOversizedStdin), CallbackDropsUnusableAndOversizedStdin),
        (nameof(CallbackOnlyAcceptsPassiveProviders), CallbackOnlyAcceptsPassiveProviders),
        (nameof(PassiveProviderStopsAndRotatesChannel), PassiveProviderStopsAndRotatesChannel),
        (nameof(StatuslineConfigurationPreservesOtherSettings), StatuslineConfigurationPreservesOtherSettings),
        (nameof(StatuslineConfigurationDeclinesConflict), StatuslineConfigurationDeclinesConflict),
        (nameof(WindowsCommandsAreScopedAndQuoted), WindowsCommandsAreScopedAndQuoted),
        (nameof(WindowsShellsForwardRealBridgeStdin), WindowsShellsForwardRealBridgeStdin)
    ];

    private static async Task CallbackForwardsOnlyAllowedQuota()
    {
        var channel = Guid.NewGuid();
        using var listener = LocalStatuslinePipe.Listen(channel);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var receive = listener.ReceiveAsync(ProviderId.ClaudeCode, Clock, deadline.Token);
        using var input = Bytes("""
            {"session_id":"not transmitted","rate_limits":{"five_hour":{"used_percentage":20}}}
            """);
        await StatuslineCallback.ForwardAsync(ProviderId.ClaudeCode, channel, input, Clock, deadline.Token);
        var snapshot = await receive;
        Assert.Equal<double?>(80, snapshot!.Windows.Single().RemainingPercent);
        Assert.Equal(Observation, snapshot.ObservedAtUtc);
    }

    private static async Task CallbackDropsUnusableAndOversizedStdin()
    {
        var channel = Guid.NewGuid();
        using var listener = LocalStatuslinePipe.Listen(channel);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var receive = listener.ReceiveAsync(ProviderId.Antigravity, Clock, deadline.Token);
        var text = """{"quota":{"gemini-weekly":{"remaining_fraction":0.2}}}""";
        foreach (var value in new[] { "{}", "invalid", text.PadRight(128 * 1024 + 1) })
        {
            using var input = Bytes(value);
            await StatuslineCallback.ForwardAsync(ProviderId.Antigravity, channel, input, Clock, deadline.Token);
            Assert.True(!receive.IsCompleted);
        }

        using var valid = Bytes(text.PadRight(128 * 1024));
        await StatuslineCallback.ForwardAsync(ProviderId.Antigravity, channel, valid, Clock, deadline.Token);
        Assert.Equal<double?>(20, (await receive)!.Windows.Single().RemainingPercent);
    }

    private static async Task CallbackOnlyAcceptsPassiveProviders()
    {
        using var input = Bytes("{\"rateLimits\":{}}");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await StatuslineCallback.ForwardAsync(ProviderId.Codex, Guid.NewGuid(), input, Clock, deadline.Token);
        Assert.Equal(0L, input.Position);
    }

    private static async Task PassiveProviderStopsAndRotatesChannel()
    {
        var provider = new PassiveStatuslineProvider(ProviderId.Antigravity, Clock);
        var observed = new TaskCompletionSource<ProviderSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.SnapshotReceived += (_, sample) => observed.TrySetResult(sample);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var listenerLifetime = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        Assert.Equal(ProviderAvailability.Unconnected, await provider.CheckAvailabilityAsync(deadline.Token));
        var listen = provider.ListenAsync(listenerLifetime.Token);
        try
        {
            Assert.Equal(ProviderAvailability.Available, await provider.CheckAvailabilityAsync(deadline.Token));
            Assert.Equal(ProviderRefreshStatus.NoSample, (await provider.RefreshAsync(deadline.Token)).Status);
            Assert.True(!observed.Task.IsCompleted);
            using var input = Bytes("""{"quota":{"gemini-weekly":{"remaining_fraction":0.33}}}""");
            await StatuslineCallback.ForwardAsync(provider.Id, provider.Channel, input, Clock, deadline.Token);
            Assert.Equal<double?>(33, (await observed.Task.WaitAsync(deadline.Token)).Windows.Single().RemainingPercent);
        }
        finally
        {
            listenerLifetime.Cancel();
            await listen.WaitAsync(deadline.Token);
        }
        Assert.Equal(ProviderAvailability.Unconnected, await provider.CheckAvailabilityAsync(deadline.Token));
        Assert.True(new PassiveStatuslineProvider(provider.Id).Channel != provider.Channel);
    }

    private static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    private static Task StatuslineConfigurationPreservesOtherSettings()
    {
        var original = """{"theme":"dark","unrelated":{"flag":true}}"""u8.ToArray();
        var setting = """{"type":"command","command":"synthetic"}"""u8.ToArray();
        var plan = StatuslineConfiguration.Prepare(original, setting, consentGranted: true);
        Assert.True(plan is not null);
        var disconnected = StatuslineConfiguration.Remove(plan!.Settings, plan.OwnedSetting);
        Assert.True(disconnected is not null);
        using var document = System.Text.Json.JsonDocument.Parse(disconnected!);
        Assert.Equal("dark", document.RootElement.GetProperty("theme").GetString());
        Assert.True(document.RootElement.GetProperty("unrelated").GetProperty("flag").GetBoolean());
        Assert.True(!document.RootElement.TryGetProperty("statusLine", out _));
        return Task.CompletedTask;
    }

    private static Task StatuslineConfigurationDeclinesConflict()
    {
        var setting = """{"type":"command","command":"synthetic"}"""u8.ToArray();
        Assert.True(StatuslineConfiguration.Prepare("{}"u8.ToArray(), setting, consentGranted: false) is null);
        foreach (var json in new[] { """{"statusLine":false}""", """{"statusLine":null}""",
                     """{"statusLine":{"command":"existing"}}""", """{"a":1,"a":2}""" })
        {
            Assert.True(StatuslineConfiguration.Prepare(Encoding.UTF8.GetBytes(json), setting, consentGranted: true)
                is null);
        }
        var created = StatuslineConfiguration.Prepare("{}"u8.ToArray(), setting, consentGranted: true)!;
        Assert.True(StatuslineConfiguration.Remove("""{"statusLine":{"command":"replacement"}}"""u8.ToArray(),
            created.OwnedSetting) is null);
        return Task.CompletedTask;
    }

    private static Task WindowsCommandsAreScopedAndQuoted()
    {
        var channel = Guid.ParseExact("0123456789abcdef0123456789abcdef", "N");
        const string bridge = @"C:\AI Token Bar\AITokenBar.StatuslineBridge.exe";
        Assert.Equal($""" "C:/AI Token Bar/AITokenBar.StatuslineBridge.exe" claude {channel:N} """.Trim(),
            StatuslineWindowsCommand.Create(ProviderId.ClaudeCode, StatuslineShell.GitBash, bridge, channel));
        Assert.Equal($"""& 'C:/AI Token Bar/AITokenBar.StatuslineBridge.exe' claude {channel:N}""",
            StatuslineWindowsCommand.Create(ProviderId.ClaudeCode, StatuslineShell.PowerShell, bridge, channel));
        Assert.Equal($""" "C:\AI Token Bar\AITokenBar.StatuslineBridge.exe" antigravity {channel:N} """.Trim(),
            StatuslineWindowsCommand.Create(ProviderId.Antigravity, StatuslineShell.CommandPrompt, bridge, channel));

        foreach (var invalid in new[] { @"C:\%TEMP%\AITokenBar.StatuslineBridge.exe",
            @"C:\AI & Bar\AITokenBar.StatuslineBridge.exe", @"C:\AI (Test)\AITokenBar.StatuslineBridge.exe",
            @"\\server\app\AITokenBar.StatuslineBridge.exe", @"C:\app\..\AITokenBar.StatuslineBridge.exe",
            @"C:\app\not-the-bridge.exe", @"C:AITokenBar.StatuslineBridge.exe" })
        {
            Assert.True(StatuslineWindowsCommand.Create(ProviderId.Antigravity, StatuslineShell.CommandPrompt,
                invalid, channel) is null);
        }
        Assert.True(StatuslineWindowsCommand.Create(ProviderId.Codex, StatuslineShell.PowerShell, bridge, channel) is null);
        Assert.True(StatuslineWindowsCommand.Create(ProviderId.Antigravity, StatuslineShell.PowerShell, bridge, channel)
            is null);
        return Task.CompletedTask;
    }

    private static async Task WindowsShellsForwardRealBridgeStdin()
    {
        var bridge = Path.Combine(AppContext.BaseDirectory, "AITokenBar.StatuslineBridge.exe");
        Assert.True(File.Exists(bridge));
        var system = Environment.SystemDirectory;
        await Run(ProviderId.Antigravity, StatuslineShell.CommandPrompt, Path.Combine(system, "cmd.exe"),
            "/d /v:off /c ", """{"quota":{"gemini-weekly":{"remaining_fraction":0.5}}}""");
        await Run(ProviderId.ClaudeCode, StatuslineShell.PowerShell,
            Path.Combine(system, @"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -NonInteractive -Command ", """{"rate_limits":{"five_hour":{"used_percentage":50}}}""");
        if (Environment.GetEnvironmentVariable("AITOKENBAR_TEST_GIT_BASH") is { Length: > 0 } bash)
        {
            await Run(ProviderId.ClaudeCode, StatuslineShell.GitBash, bash,
                "", """{"rate_limits":{"five_hour":{"used_percentage":50}}}""");
        }

        async Task Run(ProviderId provider, StatuslineShell shell, string executable, string prefix, string payload)
        {
            var approval = new StatuslinePilotApproval(true, true, true, true, true);
            PassiveStatuslineProvider passive;
            string command;
            if (provider == ProviderId.ClaudeCode)
            {
                var plan = ClaudeStatuslineConnection.Prepare(bridge, shell, approval)
                    ?? throw new InvalidOperationException("Claude fixture setup failed.");
                passive = plan.Listener;
                using var settings = JsonDocument.Parse(plan.SessionSettings);
                command = settings.RootElement.GetProperty("statusLine").GetProperty("command").GetString()!;
            }
            else
            {
                var plan = AntigravityStatuslineConnection.Prepare(bridge, null, approval)
                    ?? throw new InvalidOperationException("Antigravity fixture setup failed.");
                passive = plan.Listener;
                using var setting = JsonDocument.Parse(plan.OwnedSetting);
                command = setting.RootElement.GetProperty("command").GetString()!;
            }
            using var listener = LocalStatuslinePipe.Listen(passive.Channel);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var receive = listener.ReceiveAsync(provider, Clock, deadline.Token);
            var info = new ProcessStartInfo(executable)
            {
                Arguments = prefix + command,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false)
            };
            if (shell == StatuslineShell.GitBash)
            {
                info.Arguments = string.Empty;
                info.ArgumentList.Add("--noprofile");
                info.ArgumentList.Add("--norc");
                info.ArgumentList.Add("-c");
                info.ArgumentList.Add(command);
            }
            var runtime = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory();
            info.Environment["DOTNET_ROOT_X64"] = Path.GetFullPath(Path.Combine(runtime, "..", "..", ".."));
            using var process = Process.Start(info)!;
            try
            {
                await process.StandardInput.WriteAsync(payload.AsMemory(), deadline.Token);
                process.StandardInput.Close();
                await process.WaitForExitAsync(deadline.Token);
                Assert.Equal(0, process.ExitCode);
                Assert.Equal(string.Empty, await process.StandardOutput.ReadToEndAsync(deadline.Token));
                Assert.Equal(string.Empty, await process.StandardError.ReadToEndAsync(deadline.Token));
                Assert.Equal<double?>(50, (await receive)!.Windows.Single().RemainingPercent);
            }
            finally
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
                deadline.Cancel();
                try { await receive; }
                catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
            }
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Observation;
    }
}

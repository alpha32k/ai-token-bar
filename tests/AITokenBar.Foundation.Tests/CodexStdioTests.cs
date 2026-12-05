using System.IO;
using System.Text;
using System.Text.Json;
using AITokenBar.Core.Providers;
using AITokenBar.Core.Runtime;
using AITokenBar.Providers;

namespace AITokenBar.Foundation.Tests;

internal static class CodexStdioTests
{
    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(CodexStdioUsesOnlyQuotaMethods), CodexStdioUsesOnlyQuotaMethods),
        (nameof(CodexStdioAcceptsInitialRoutingReadiness), CodexStdioAcceptsInitialRoutingReadiness),
        (nameof(CodexStdioFailsClosedOnAccountChange), CodexStdioFailsClosedOnAccountChange),
        (nameof(CodexHandlerRequiresExplicitAuthorization), CodexHandlerRequiresExplicitAuthorization),
        (nameof(CodexHandlerClearsQuotaAndRequiresReconnect), CodexHandlerClearsQuotaAndRequiresReconnect),
        (nameof(CodexHandlerRejectsConcurrentReadAndDisposesOnCancellation), CodexHandlerRejectsConcurrentReadAndDisposesOnCancellation),
        (nameof(CodexHandlerStopsPollingOnUnverifiedProcessCleanup), CodexHandlerStopsPollingOnUnverifiedProcessCleanup),
        (nameof(CodexProcessUsesScopedStdioAndStopsFixture), CodexProcessUsesScopedStdioAndStopsFixture),
        (nameof(CodexProcessCancellationStopsSilentFixture), CodexProcessCancellationStopsSilentFixture)
    ];

    private static async Task CodexStdioUsesOnlyQuotaMethods()
    {
        using var responses = Lines("""
            {"id":0,"result":{}}
            {"method":"unrelated/notification","params":{"discard":true}}
            {"id":1,"result":{"rateLimits":{"primary":{"windowDurationMins":300,"usedPercent":23}}}}
            """);
        using var requests = new MemoryStream();
        var result = await CodexQuotaStdio.ReadAsync(responses, requests, TimeProvider.System, CancellationToken.None);
        Assert.Equal<double?>(77, result.Snapshot!.Windows.Single().RemainingPercent);
        var lines = Encoding.UTF8.GetString(requests.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        string[] expected = ["initialize", "initialized", "account/rateLimits/read"];
        for (var index = 0; index < expected.Length; index++)
        {
            using var document = JsonDocument.Parse(lines[index]);
            Assert.Equal(expected[index], document.RootElement.GetProperty("method").GetString());
        }
        using var quotaRequest = JsonDocument.Parse(lines[2]);
        Assert.True(quotaRequest.RootElement.GetProperty("params").GetProperty("excludeResetCreditDetails").GetBoolean());
    }

    private static async Task CodexStdioAcceptsInitialRoutingReadiness()
    {
        using var responses = Lines("""
            {"id":0,"result":{}}
            {"method":"account/updated","params":{"authMode":"chatgpt","reason":"workspaceRoutingReady"}}
            {"id":1,"result":{"rateLimits":{"primary":{"windowDurationMins":300,"usedPercent":23}}}}
            """);
        using var requests = new MemoryStream();
        var result = await CodexQuotaStdio.ReadAsync(responses, requests, TimeProvider.System, CancellationToken.None);
        Assert.Equal<double?>(77, result.Snapshot?.Windows.Single().RemainingPercent);
    }

    private static async Task CodexStdioFailsClosedOnAccountChange()
    {
        foreach (var intervening in new[]
        {
            """{"method":"account/updated","params":{}}""",
            """{"method":"account/updated","params":{"authMode":"chatgpt","reason":"unknown"}}""",
            """{"method":"account/updated","params":{"authMode":"apikey","reason":"workspaceRoutingReady"}}""",
            """{"method":"account/updated","params":{"authMode":"chatgpt","reason":"workspaceRoutingReady"},"id":2}""",
            """
            {"method":"account/updated","params":{"authMode":"chatgpt","reason":"workspaceRoutingReady"}}
            {"method":"account/updated","params":{"authMode":"chatgpt","reason":"workspaceRoutingReady"}}
            """,
            """{"id":1,"error":{"code":-32603,"message":"discard"}}""",
            """{"method":"account/updated","method":"other"}""",
            new string(' ', 128 * 1024 + 1)
        })
        {
            using var responses = Lines("{\"id\":0,\"result\":{}}\n" + intervening +
                "\n{\"id\":1,\"result\":{\"rateLimits\":{\"primary\":{\"windowDurationMins\":300,\"usedPercent\":24}}}}");
            using var requests = new MemoryStream();
            var result = await CodexQuotaStdio.ReadAsync(responses, requests, TimeProvider.System, CancellationToken.None);
            Assert.Equal(QuotaPayloadStatus.Invalid, result.Status);
        }
    }

    private const string SampleResponse = """{"id":1,"result":{"rateLimits":{"primary":{"windowDurationMins":300,"usedPercent":23}}}}""";
    private const string AccountUpdate = """{"method":"account/updated","params":{"authMode":"chatgpt","reason":null}}""";

    private static async Task CodexHandlerRequiresExplicitAuthorization()
    {
        var launchCount = 0;
        ValueTask<ICodexAppServerSession?> Launch(CancellationToken token)
        {
            launchCount++;
            return new((ICodexAppServerSession?)null);
        }

        foreach (var authorization in new[] { new CodexConnectionAuthorization(false, true), new CodexConnectionAuthorization(true, false) })
        {
            var provider = new CodexAppServerProvider(authorization, Launch, TimeProvider.System);
            Assert.True(await provider.CheckAvailabilityAsync(CancellationToken.None) != ProviderAvailability.Available);
            Assert.Equal(ProviderRefreshStatus.PermanentFailure,
                (await provider.RefreshAsync(CancellationToken.None)).Status);
        }
        Assert.Equal(0, launchCount);
    }

    private static async Task CodexHandlerClearsQuotaAndRequiresReconnect()
    {
        var launches = 0;
        ValueTask<ICodexAppServerSession?> Launch(CancellationToken token)
        {
            launches++;
            return new(new FixtureSession(Lines("{\"id\":0,\"result\":{}}\n" +
                (launches == 2 ? AccountUpdate + "\n" : "") + SampleResponse)));
        }

        var provider = new CodexAppServerProvider(new(true, true), Launch, TimeProvider.System);
        var coordinator = new ProviderRefreshCoordinator([provider]);
        await coordinator.RefreshAsync(RefreshTrigger.Manual, provider.Id);
        Assert.Equal(0, launches);
        coordinator.SetAccountConnected(provider.Id, true);
        await coordinator.RefreshAsync(RefreshTrigger.Manual, provider.Id);
        Assert.Equal<double?>(77, coordinator.GetState(provider.Id).LastGood?.Windows.Single().RemainingPercent);

        await coordinator.RefreshAsync(RefreshTrigger.Manual, provider.Id);
        Assert.Equal(ProviderStatus.Unconnected, coordinator.GetState(provider.Id).Status);
        Assert.Equal<ProviderSnapshot?>(null, coordinator.GetState(provider.Id).LastGood);
        await coordinator.RefreshAsync(RefreshTrigger.Manual, provider.Id);
        Assert.Equal(2, launches);

        coordinator.SetAccountConnected(provider.Id, true);
        await coordinator.RefreshAsync(RefreshTrigger.Manual, provider.Id);
        Assert.Equal(3, launches);
        Assert.Equal(ProviderStatus.Fresh, coordinator.GetState(provider.Id).Status);
    }

    private static async Task CodexHandlerRejectsConcurrentReadAndDisposesOnCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        using var blocked = new BlockedReadStream();
        var session = new FixtureSession(blocked);
        var provider = new CodexAppServerProvider(new(true, true), _ => new(session), TimeProvider.System);
        var launch = provider.RefreshAsync(cancellation.Token);
        await blocked.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(ProviderRefreshStatus.TransientFailure,
            (await provider.RefreshAsync(CancellationToken.None)).Status);
        await cancellation.CancelAsync();
        try
        {
            await launch.AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            throw new InvalidOperationException("Cancellation was not propagated.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        Assert.True(session.Disposed);
    }

    private static async Task CodexHandlerStopsPollingOnUnverifiedProcessCleanup()
    {
        var launches = 0;
        ValueTask<ICodexAppServerSession?> Launch(CancellationToken token)
        {
            launches++;
            return new(new FixtureSession(Lines("{\"id\":0,\"result\":{}}\n" + SampleResponse), failsCleanup: true));
        }

        var provider = new CodexAppServerProvider(new(true, true), Launch, TimeProvider.System);
        var result = await provider.RefreshAsync(CancellationToken.None);
        Assert.Equal(ProviderRefreshStatus.PermanentFailure, result.Status);
        Assert.Equal<ProviderSnapshot?>(null, result.Snapshot);
        Assert.Equal(ProviderAvailability.Unsupported, await provider.CheckAvailabilityAsync(CancellationToken.None));
        Assert.Equal(ProviderRefreshStatus.PermanentFailure, (await provider.RefreshAsync(CancellationToken.None)).Status);
        Assert.Equal(1, launches);
    }

    private sealed class FixtureSession(Stream stdout, bool failsCleanup = false) : ICodexAppServerSession
    {
        public Stream Responses => stdout;
        public Stream Requests { get; } = new MemoryStream();
        public bool Disposed { get; private set; }

        public async ValueTask DisposeAsync()
        {
            await Requests.DisposeAsync();
            await Responses.DisposeAsync();
            Disposed = true;
            if (failsCleanup)
                throw new CodexAppServerCleanupException();
        }
    }

    private static async Task CodexProcessUsesScopedStdioAndStopsFixture()
    {
        var configured = CodexAppServerProcess.CreateEnvironmentBlock().Split('\0', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(configured.Select(entry => entry[..entry.IndexOf('=')]).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(
            ["SystemRoot", "USERPROFILE", "LOCALAPPDATA", "APPDATA", "TEMP", "TMP"]));

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var script = """
            [void][Console]::ReadLine()
            [Console]::WriteLine('{"id":0,"result":{}}')
            [void][Console]::ReadLine()
            [void][Console]::ReadLine()
            [Console]::Error.Write('synthetic diagnostic')
            [Console]::WriteLine('{"id":1,"result":{"rateLimits":{"primary":{"windowDurationMins":300,"usedPercent":23}}}}')
            [void][Console]::ReadLine()
            Start-Sleep -Seconds 30
            """;
        var arguments = "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var provider = new CodexAppServerProvider(new(true, true),
            token => new((ICodexAppServerSession?)CodexAppServerProcess.Start(shell, arguments, token)), TimeProvider.System);
        var quota = await provider.RefreshAsync(deadline.Token).AsTask().WaitAsync(deadline.Token);
        Assert.Equal<double?>(77, quota.Snapshot?.Windows.Single().RemainingPercent);
    }

    private static async Task CodexProcessCancellationStopsSilentFixture()
    {
        using var stop = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var provider = new CodexAppServerProvider(new(true, true), token =>
        {
            var child = CodexAppServerProcess.Start(shell, "-NoProfile -NonInteractive -Command Start-Sleep -Seconds 30", token);
            started.TrySetResult();
            return new((ICodexAppServerSession?)child);
        }, TimeProvider.System);
        var refresh = provider.RefreshAsync(stop.Token).AsTask();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await stop.CancelAsync();
        try
        {
            await refresh.WaitAsync(TimeSpan.FromSeconds(5));
            throw new InvalidOperationException("Expected cancellation of the native child.");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        Assert.Equal(ProviderAvailability.Available, await provider.CheckAvailabilityAsync(CancellationToken.None));
    }

    private sealed class BlockedReadStream : MemoryStream
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
    }

    private static MemoryStream Lines(string content) => new(Encoding.UTF8.GetBytes(content + "\n"));
}

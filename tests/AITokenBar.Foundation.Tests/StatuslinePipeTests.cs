using System.IO.Pipes;
using AITokenBar.Core.Providers;
using AITokenBar.Providers;
using AITokenBar.Providers.Statusline;

namespace AITokenBar.Foundation.Tests;

internal static class StatuslinePipeTests
{
    private static readonly DateTimeOffset Observation = ProviderContractTests.Observation;

    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(PipeTransportsOnlyNormalizedClaudeQuota), PipeTransportsOnlyNormalizedClaudeQuota),
        (nameof(PipeRejectsQuotaForDifferentProvider), PipeRejectsQuotaForDifferentProvider),
        (nameof(PipeRejectsMalformedAndOversizedFrames), PipeRejectsMalformedAndOversizedFrames),
        (nameof(PipeObservesAtReceiptAndReusesListener), PipeObservesAtReceiptAndReusesListener),
        (nameof(PipeReleasesSilentClient), PipeReleasesSilentClient),
        (nameof(PipeKeepsChannelsSeparate), PipeKeepsChannelsSeparate),
        (nameof(PipeCanBeCancelledAndFailsQuicklyWithoutReceiver), PipeCanBeCancelledAndFailsQuicklyWithoutReceiver)
    ];

    private static async Task PipeTransportsOnlyNormalizedClaudeQuota()
    {
        var channel = Guid.NewGuid();
        using var listener = LocalStatuslinePipe.Listen(channel);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var sample = ClaudeStatuslinePayload.Parse(ProviderContractTests.Bytes("""
            {"session_id":"discard-me","rate_limits":{"five_hour":{"used_percentage":25,"resets_at":1800000000}}}
            """), Observation).Snapshot!;
        var receive = listener.ReceiveAsync(ProviderId.ClaudeCode, new TestClock(Observation), deadline.Token);
        Assert.True(await LocalStatuslinePipe.SendAsync(channel, sample, deadline.Token));
        var received = await receive;
        Assert.True(received is not null);
        Assert.Equal(ProviderId.ClaudeCode, received!.Provider);
        Assert.Equal(Observation, received.ObservedAtUtc);
        Assert.Equal(sample.Windows[0], received.Windows.Single());
    }

    private static async Task PipeRejectsQuotaForDifferentProvider()
    {
        var channel = Guid.NewGuid();
        using var listener = LocalStatuslinePipe.Listen(channel);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var sample = AntigravityStatuslinePayload.Parse(ProviderContractTests.Bytes("""
            {"quota":{"gemini-weekly":{"remaining_fraction":0.1}}}
            """), Observation).Snapshot!;
        var receive = listener.ReceiveAsync(ProviderId.ClaudeCode, new TestClock(Observation), deadline.Token);
        Assert.True(await LocalStatuslinePipe.SendAsync(channel, sample, deadline.Token));
        Assert.True(await receive is null);
    }

    private static async Task PipeRejectsMalformedAndOversizedFrames()
    {
        var oversized = new byte[8192];
        oversized[0] = 1;
        oversized[1] = 1;
        oversized[2] = 1;
        var wrongVersion = oversized[..36];
        wrongVersion[0] = 2;
        var invalidCount = oversized[..36];
        invalidCount[1] = 3;
        foreach (var frame in new byte[][] { [0], wrongVersion, invalidCount, oversized[..37], oversized })
        {
            var channel = Guid.NewGuid();
            using var listener = LocalStatuslinePipe.Listen(channel);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var receive = listener.ReceiveAsync(ProviderId.ClaudeCode, new TestClock(Observation), deadline.Token);
            using (var client = new NamedPipeClientStream(".", LocalStatuslinePipe.Name(channel), PipeDirection.Out,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
            {
                await client.ConnectAsync(deadline.Token);
                await client.WriteAsync(frame, deadline.Token);
            }
            Assert.True(await receive is null);
        }
    }

    private static async Task PipeKeepsChannelsSeparate()
    {
        var firstChannel = Guid.NewGuid();
        var secondChannel = Guid.NewGuid();
        using var first = LocalStatuslinePipe.Listen(firstChannel);
        using var second = LocalStatuslinePipe.Listen(secondChannel);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var clock = new TestClock(Observation);
        var firstReceive = first.ReceiveAsync(ProviderId.ClaudeCode, clock, deadline.Token);
        var secondReceive = second.ReceiveAsync(ProviderId.ClaudeCode, clock, deadline.Token);
        var sample = ClaudeStatuslinePayload.Parse(ProviderContractTests.Bytes("""
            {"rate_limits":{"seven_day":{"used_percentage":75}}}
            """), Observation).Snapshot!;

        Assert.True(await LocalStatuslinePipe.SendAsync(secondChannel, sample, deadline.Token));
        Assert.Equal<double?>(25, (await secondReceive)!.Windows.Single().RemainingPercent);
        Assert.True(!firstReceive.IsCompleted);
        Assert.True(await LocalStatuslinePipe.SendAsync(firstChannel, sample, deadline.Token));
        Assert.True(await firstReceive is not null);
    }

    private static async Task PipeObservesAtReceiptAndReusesListener()
    {
        var channel = Guid.NewGuid();
        using var listener = LocalStatuslinePipe.Listen(channel);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var clock = new TestClock(Observation);
        var sample = AntigravityStatuslinePayload.Parse(ProviderContractTests.Bytes("""
            {"quota":{"gemini-weekly":{"remaining_fraction":0.5}}}
            """), Observation).Snapshot!;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var receive = listener.ReceiveAsync(ProviderId.Antigravity, clock, deadline.Token);
            clock.UtcNow = clock.UtcNow.AddMinutes(5);
            Assert.True(await LocalStatuslinePipe.SendAsync(channel, sample, deadline.Token));
            var received = await receive;
            Assert.True(received is not null);
            Assert.Equal(clock.UtcNow, received!.ObservedAtUtc);
            Assert.Equal(sample.Windows.Single(), received.Windows.Single());
        }
    }

    private static async Task PipeReleasesSilentClient()
    {
        var channel = Guid.NewGuid();
        using var listener = LocalStatuslinePipe.Listen(channel);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var clock = new TestClock(Observation);
        var receive = listener.ReceiveAsync(ProviderId.ClaudeCode, clock, deadline.Token);
        using var silent = new NamedPipeClientStream(".", LocalStatuslinePipe.Name(channel), PipeDirection.Out,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await silent.ConnectAsync(deadline.Token);
        Assert.True(await receive is null);

        var sample = ClaudeStatuslinePayload.Parse(ProviderContractTests.Bytes("""
            {"rate_limits":{"seven_day":{"used_percentage":30}}}
            """), Observation).Snapshot!;
        var next = listener.ReceiveAsync(ProviderId.ClaudeCode, clock, deadline.Token);
        Assert.True(await LocalStatuslinePipe.SendAsync(channel, sample, deadline.Token));
        Assert.True(await next is not null);
    }

    private static async Task PipeCanBeCancelledAndFailsQuicklyWithoutReceiver()
    {
        var sample = ClaudeStatuslinePayload.Parse(ProviderContractTests.Bytes("""
            {"rate_limits":{"seven_day":{"used_percentage":30}}}
            """), Observation).Snapshot!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.True(!await LocalStatuslinePipe.SendAsync(Guid.NewGuid(), sample, deadline.Token));
        var channel = Guid.NewGuid();
        using var listener = LocalStatuslinePipe.Listen(channel);
        using var cancellation = new CancellationTokenSource();
        var receive = listener.ReceiveAsync(ProviderId.ClaudeCode, new TestClock(Observation), cancellation.Token);
        cancellation.Cancel();
        try
        {
            await receive;
            throw new InvalidOperationException("Expected cancellation.");
        }
        catch (OperationCanceledException)
        {
        }
    }

    private sealed class TestClock(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}

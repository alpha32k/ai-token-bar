using System.IO.Pipes;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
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
        (nameof(PipeOwnerAndAccessRulesUseAccountSid), PipeOwnerAndAccessRulesUseAccountSid),
        (nameof(PipeRejectsQuotaForDifferentProvider), PipeRejectsQuotaForDifferentProvider),
        (nameof(PipeRejectsMalformedAndOversizedFrames), PipeRejectsMalformedAndOversizedFrames),
        (nameof(PipeObservesAtReceiptAndReusesListener), PipeObservesAtReceiptAndReusesListener),
        (nameof(PipeReleasesSilentClient), PipeReleasesSilentClient),
        (nameof(PipeKeepsChannelsSeparate), PipeKeepsChannelsSeparate),
        (nameof(PipePacesConsecutiveInvalidMessages), PipePacesConsecutiveInvalidMessages),
        (nameof(PipeRejectsConcurrentReceivesAndRecovers), PipeRejectsConcurrentReceivesAndRecovers),
        (nameof(PipeCancelsConnectedReadAndReleasesChannel), PipeCancelsConnectedReadAndReleasesChannel),
        (nameof(PipeRecoversWhenClientClosesBeforeReceive), PipeRecoversWhenClientClosesBeforeReceive),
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

    private static async Task PipeOwnerAndAccessRulesUseAccountSid()
    {
        var channel = Guid.NewGuid();
        using var identity = WindowsIdentity.GetCurrent();
        using var listener = LocalStatuslinePipe.Listen(channel);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var client = new NamedPipeClientStream(".", LocalStatuslinePipe.Name(channel),
            PipeAccessRights.WriteData | PipeAccessRights.ReadPermissions | PipeAccessRights.Synchronize,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous, HandleInheritability.None);
        await client.ConnectAsync(deadline.Token);
        var security = client.GetAccessControl();
        Assert.Equal<IdentityReference?>(identity.User, security.GetOwner(typeof(SecurityIdentifier)));
        Assert.True(security.AreAccessRulesProtected);
        var rule = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<PipeAccessRule>().Single();
        Assert.Equal<IdentityReference?>(identity.User, rule.IdentityReference);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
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
                PipeOptions.Asynchronous))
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
            PipeOptions.Asynchronous);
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

    private static async Task PipeRejectsConcurrentReceivesAndRecovers()
    {
        var channel = Guid.NewGuid();
        using var listener = LocalStatuslinePipe.Listen(channel);
        using var firstCancellation = new CancellationTokenSource();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var first = listener.ReceiveAsync(ProviderId.ClaudeCode, TimeProvider.System, firstCancellation.Token);
        var rejected = false;
        try
        {
            var second = listener.ReceiveAsync(ProviderId.ClaudeCode, TimeProvider.System, deadline.Token);
            try
            {
                await second.WaitAsync(deadline.Token);
            }
            catch (InvalidOperationException exception)
                when (exception.Message == "Only one receive can be active on this Statusline pipe.")
            {
                rejected = true;
            }
        }
        finally
        {
            firstCancellation.Cancel();
            await AssertCancelledAsync(first);
        }
        Assert.True(rejected);
        await AssertAcceptsInvalidFrameAsync(listener, channel);
    }

    private static async Task PipeCancelsConnectedReadAndReleasesChannel()
    {
        var channel = Guid.NewGuid();
        using (var listener = LocalStatuslinePipe.Listen(channel))
        {
            using var cancellation = new CancellationTokenSource();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var receive = listener.ReceiveAsync(ProviderId.ClaudeCode, TimeProvider.System, cancellation.Token);
            using (var client = new NamedPipeClientStream(".", LocalStatuslinePipe.Name(channel), PipeDirection.Out,
                PipeOptions.Asynchronous))
            {
                await client.ConnectAsync(deadline.Token);
                cancellation.Cancel();
                await AssertCancelledAsync(receive);
            }
            await AssertAcceptsInvalidFrameAsync(listener, channel);
        }

        using var replacement = LocalStatuslinePipe.Listen(channel);
        await AssertAcceptsInvalidFrameAsync(replacement, channel);
    }

    private static async Task PipeRecoversWhenClientClosesBeforeReceive()
    {
        var channel = Guid.NewGuid();
        using var listener = LocalStatuslinePipe.Listen(channel);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        using (var client = new NamedPipeClientStream(".", LocalStatuslinePipe.Name(channel), PipeDirection.Out,
                PipeOptions.Asynchronous))
        {
            await client.ConnectAsync(deadline.Token);
        }

        Assert.True(await listener.ReceiveAsync(ProviderId.ClaudeCode, TimeProvider.System, deadline.Token) is null);
        await AssertAcceptsInvalidFrameAsync(listener, channel);
    }

    private static async Task AssertAcceptsInvalidFrameAsync(LocalStatuslinePipe listener, Guid channel)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var receive = listener.ReceiveAsync(ProviderId.ClaudeCode, TimeProvider.System, deadline.Token);
        using var client = new NamedPipeClientStream(".", LocalStatuslinePipe.Name(channel), PipeDirection.Out,
            PipeOptions.Asynchronous);
        await client.ConnectAsync(deadline.Token);
        await client.WriteAsync(new byte[] { 0 }, deadline.Token);
        Assert.True(await receive is null);
    }

    private static async Task PipePacesConsecutiveInvalidMessages()
    {
        var channel = Guid.NewGuid();
        using var listener = LocalStatuslinePipe.Listen(channel);
        var started = TimeProvider.System.GetTimestamp();
        for (var index = 0; index < 4; index++)
            await AssertAcceptsInvalidFrameAsync(listener, channel);

        Assert.True(TimeProvider.System.GetElapsedTime(started) >= TimeSpan.FromMilliseconds(275));
    }

    private static async Task AssertCancelledAsync(Task operation)
    {
        try
        {
            await operation.WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        throw new Exception("Expected the receive operation to be cancelled.");
    }
}

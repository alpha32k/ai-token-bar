using AITokenBar.Core.Providers;

namespace AITokenBar.Foundation.Tests;

internal static class ProviderTests
{
    private static readonly DateTimeOffset Observation = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(QuotaRangeAndMissingValues), QuotaRangeAndMissingValues),
        (nameof(SnapshotRejectsDuplicateAndInvalidTimes), SnapshotRejectsDuplicateAndInvalidTimes),
        (nameof(RefreshFailureKeepsLastGoodAndRecovers), RefreshFailureKeepsLastGoodAndRecovers),
        (nameof(ExpiredRefreshDoesNotFinishTheNextOperation), ExpiredRefreshDoesNotFinishTheNextOperation),
        (nameof(StaleUpdatesAndOtherProvidersAreRejected), StaleUpdatesAndOtherProvidersAreRejected),
        (nameof(AccountClearRejectsOldGeneration), AccountClearRejectsOldGeneration),
        (nameof(PassiveCheckDoesNotInventSample), PassiveCheckDoesNotInventSample)
    ];

    private static Task QuotaRangeAndMissingValues()
    {
        Assert.Equal<double?>(100, Window(0).UsedPercent);
        Assert.Equal<double?>(0, Window(100).UsedPercent);
        Assert.Equal<double?>(78.5, Window(21.5).UsedPercent);
        Assert.Equal<double?>(null, Window(null).UsedPercent);
        Assert.Equal<DateTimeOffset?>(null, Window(null).ResetAtUtc);
        foreach (var invalid in new[] { -0.01, 100.01, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
            Assert.Throws<ArgumentOutOfRangeException>(() => Window(invalid));
        return Task.CompletedTask;
    }

    private static Task SnapshotRejectsDuplicateAndInvalidTimes()
    {
        Assert.Throws<ArgumentException>(() => new ProviderSnapshot(ProviderId.Codex, Observation, [Window(31), Window(40)]));
        Assert.Throws<ArgumentException>(() => new ProviderSnapshot(ProviderId.Codex, Observation, []));
        Assert.Throws<ArgumentException>(() => new ProviderSnapshot(ProviderId.Codex, Observation, [Window(null)]));
        Assert.Throws<ArgumentException>(() => new ProviderSnapshot(ProviderId.Codex, Observation.ToOffset(TimeSpan.FromHours(3)), [Window(50)]));
        Assert.Throws<ArgumentException>(() => new QuotaWindow("five-hour", "QuotaFiveHour", 10, Observation.ToOffset(TimeSpan.FromHours(3))));
        return Task.CompletedTask;
    }

    private static Task RefreshFailureKeepsLastGoodAndRecovers()
    {
        var waiting = new ProviderState(ProviderId.Codex).SetAvailability(ProviderAvailability.Available);
        var refreshing = waiting.BeginRefresh();
        Assert.Equal(ProviderStatus.Waiting, refreshing.Status);
        Assert.True(refreshing.IsRefreshing);
        Assert.True(ReferenceEquals(refreshing, refreshing.BeginRefresh()));
        var first = Snapshot(ProviderId.Codex, Observation);
        var fresh = refreshing.CompleteRefresh(refreshing.RefreshSequence, first);
        Assert.Equal(ProviderStatus.Fresh, fresh.Status);
        Assert.True(!fresh.IsRefreshing);
        var retry = fresh.BeginRefresh();
        var failed = retry.FailRefresh(retry.RefreshSequence);
        Assert.Equal(ProviderStatus.Stale, failed.Status);
        Assert.True(!failed.IsRefreshing && ReferenceEquals(first, failed.LastGood));
        var second = Snapshot(ProviderId.Codex, Observation.AddMinutes(1));
        var recovery = failed.BeginRefresh();
        var recovered = recovery.CompleteRefresh(recovery.RefreshSequence, second);
        Assert.Equal(ProviderStatus.Fresh, recovered.Status);
        Assert.Equal(second, recovered.LastGood);
        return Task.CompletedTask;
    }

    private static Task ExpiredRefreshDoesNotFinishTheNextOperation()
    {
        var first = new ProviderState(ProviderId.Codex).SetAvailability(ProviderAvailability.Available).BeginRefresh();
        var second = first.FailRefresh(first.RefreshSequence).BeginRefresh();
        Assert.Equal(first.Generation, second.Generation);
        var oldSample = Snapshot(first.Provider, Observation);
        Assert.True(ReferenceEquals(second, second.CompleteRefresh(first.RefreshSequence, oldSample)));
        Assert.True(ReferenceEquals(second, second.FailRefresh(first.RefreshSequence)));
        var newSample = Snapshot(second.Provider, Observation.AddMinutes(1));
        Assert.Equal(newSample, second.CompleteRefresh(second.RefreshSequence, newSample).LastGood);
        return Task.CompletedTask;
    }

    private static Task StaleUpdatesAndOtherProvidersAreRejected()
    {
        var state = new ProviderState(ProviderId.Codex).SetAvailability(ProviderAvailability.Available);
        state = state.AcceptPassiveSnapshot(Snapshot(ProviderId.Codex, Observation), state.Generation);
        Assert.True(ReferenceEquals(state, state.AcceptPassiveSnapshot(Snapshot(ProviderId.Codex, Observation.AddMinutes(-1)), state.Generation)));
        Assert.True(ReferenceEquals(state, state.AcceptPassiveSnapshot(Snapshot(ProviderId.Codex, Observation), state.Generation)));
        Assert.True(ReferenceEquals(state, state.AcceptPassiveSnapshot(Snapshot(ProviderId.ClaudeCode, Observation.AddMinutes(1)), state.Generation)));
        return Task.CompletedTask;
    }

    private static Task AccountClearRejectsOldGeneration()
    {
        var state = new ProviderState(ProviderId.Codex).SetAvailability(ProviderAvailability.Available);
        state = state.AcceptPassiveSnapshot(Snapshot(ProviderId.Codex, Observation), state.Generation);
        var refreshing = state.BeginRefresh();
        var cleared = refreshing.ClearAccount();
        Assert.True(cleared.LastGood is null && !cleared.IsRefreshing && cleared.Generation != state.Generation);
        Assert.Equal(ProviderStatus.Waiting, cleared.Status);
        var newer = Snapshot(ProviderId.Codex, Observation.AddMinutes(1));
        Assert.True(ReferenceEquals(cleared, cleared.AcceptPassiveSnapshot(newer, state.Generation)));
        Assert.True(ReferenceEquals(cleared, cleared.FailRefresh(refreshing.RefreshSequence)));
        var accepted = cleared.AcceptPassiveSnapshot(newer, cleared.Generation);
        var disconnected = accepted.SetAvailability(ProviderAvailability.Unconnected);
        Assert.True(disconnected.LastGood is null && disconnected.Generation != accepted.Generation);
        Assert.True(ReferenceEquals(disconnected, disconnected.AcceptPassiveSnapshot(newer, disconnected.Generation)));
        return Task.CompletedTask;
    }

    private static async Task PassiveCheckDoesNotInventSample()
    {
        IQuotaProvider provider = new SyntheticPassiveProvider();
        Assert.Equal(ProviderMode.Passive, provider.Mode);
        Assert.True(provider.SupportsConnectionManagement);
        var state = new ProviderState(provider.Id).SetAvailability(await provider.CheckAvailabilityAsync(CancellationToken.None));
        ProviderSnapshot? received = null;
        provider.SnapshotReceived += (_, snapshot) => received = snapshot;
        ((SyntheticPassiveProvider)provider).Push(Snapshot(provider.Id, Observation));
        Assert.True(received is not null);
        state = state.AcceptPassiveSnapshot(received!, state.Generation).BeginRefresh();
        var result = await provider.RefreshAsync(CancellationToken.None);
        Assert.Equal(ProviderRefreshStatus.NoSample, result.Status);
        Assert.True(result.Snapshot is null);
        state = state.CompleteRefresh(state.RefreshSequence);
        Assert.Equal(Observation, state.LastGood?.ObservedAtUtc);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => _ = provider.CheckAvailabilityAsync(cancellation.Token));
    }

    private static QuotaWindow Window(double? remaining) => new("five-hour", "QuotaFiveHour", remaining);
    private static ProviderSnapshot Snapshot(ProviderId provider, DateTimeOffset observedAtUtc) => new(provider, observedAtUtc, [Window(72)]);
}

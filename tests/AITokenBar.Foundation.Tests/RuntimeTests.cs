using AITokenBar.Core.Providers;
using AITokenBar.Core.Runtime;

namespace AITokenBar.Foundation.Tests;

internal static class RuntimeTests
{
    private static readonly DateTimeOffset Epoch = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(ProvidersRunInParallelWithoutDuplicates), ProvidersRunInParallelWithoutDuplicates),
        (nameof(TimeoutCancelsProviderAndRejectsLateSnapshot), TimeoutCancelsProviderAndRejectsLateSnapshot),
        (nameof(AvailabilityTimeoutUsesSameDeadline), AvailabilityTimeoutUsesSameDeadline),
        (nameof(SchedulerChecksAgainWhenDue), SchedulerChecksAgainWhenDue),
        (nameof(SchedulerShutdownCancelsManualRefresh), SchedulerShutdownCancelsManualRefresh),
        (nameof(PermanentFailureWaitsForAccountChange), PermanentFailureWaitsForAccountChange),
        (nameof(AccountReconnectRejectsLateQuotaAndWaitsForConsent), AccountReconnectRejectsLateQuotaAndWaitsForConsent),
        (nameof(LateAccountChangeClearsQuotaAfterDeadline), LateAccountChangeClearsQuotaAfterDeadline),
        (nameof(OfflineResumeDoesNotCheckPassiveBeforeReconnect), OfflineResumeDoesNotCheckPassiveBeforeReconnect),
        (nameof(HoverAndScheduledIntervals), HoverAndScheduledIntervals),
        (nameof(RetryAfterAndGraduatedBackoff), RetryAfterAndGraduatedBackoff),
        (nameof(OfflineRetainsDataAndReconnectRefreshes), OfflineRetainsDataAndReconnectRefreshes),
        (nameof(PassiveCheckRetainsDataWithoutQuery), PassiveCheckRetainsDataWithoutQuery),
        (nameof(AlertDeduplication), AlertDeduplication),
        (nameof(ResetCorrectionDoesNotRearmAlertEarly), ResetCorrectionDoesNotRearmAlertEarly)
    ];

    private static async Task ProvidersRunInParallelWithoutDuplicates()
    {
        var pending = new TaskCompletionSource<ProviderRefreshResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fast = new TestProvider(ProviderId.Codex, () => Task.FromResult(ProviderRefreshResult.FromSnapshot(Sample(ProviderId.Codex, Epoch))));
        var slow = new TestProvider(ProviderId.ClaudeCode, () => pending.Task);
        var runtime = new ProviderRefreshCoordinator([slow, fast]);
        var fresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runtime.StateChanged += id =>
        {
            if (id == fast.Id && runtime.GetState(id).Status == ProviderStatus.Fresh)
                fresh.TrySetResult();
        };
        using var cancelled = new CancellationTokenSource();
        var loop = runtime.RunAsync(cancelled.Token);
        await fresh.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await slow.FirstRefresh.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(runtime.GetState(slow.Id).IsRefreshing);
        await runtime.RefreshAsync(RefreshTrigger.Manual, slow.Id);
        Assert.Equal(1, slow.RefreshCalls);
        pending.SetResult(ProviderRefreshResult.NoSample);
        await cancelled.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static async Task HoverAndScheduledIntervals()
    {
        var clock = new ManualClock();
        var provider = new TestProvider(ProviderId.Codex, () => Task.FromResult(ProviderRefreshResult.FromSnapshot(Sample(ProviderId.Codex, clock.GetUtcNow()))));
        var runtime = new ProviderRefreshCoordinator([provider], clock);
        await runtime.RefreshAsync(RefreshTrigger.Startup);
        clock.Advance(9);
        await runtime.RefreshAsync(RefreshTrigger.Hover);
        Assert.Equal(1, provider.RefreshCalls);
        clock.Advance(1);
        await runtime.RefreshAsync(RefreshTrigger.Hover);
        Assert.Equal(2, provider.RefreshCalls);
        clock.Advance(299);
        await runtime.RefreshAsync(RefreshTrigger.Scheduled);
        Assert.Equal(2, provider.RefreshCalls);
        clock.Advance(1);
        await runtime.RefreshAsync(RefreshTrigger.Scheduled);
        Assert.Equal(3, provider.RefreshCalls);
        runtime.SetRefreshInterval(1);
        clock.Advance(60);
        await runtime.RefreshAsync(RefreshTrigger.Scheduled);
        Assert.Equal(4, provider.RefreshCalls);
    }

    private static async Task TimeoutCancelsProviderAndRejectsLateSnapshot()
    {
        var clock = new ManualClock();
        var pending = new TaskCompletionSource<ProviderRefreshResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var invoked = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new TestProvider(ProviderId.Codex, () => pending.Task)
        {
            OnRefresh = token => invoked.TrySetResult(token)
        };
        var runtime = new ProviderRefreshCoordinator([provider], clock, () => TimeSpan.Zero);
        var initial = runtime.RefreshAsync(RefreshTrigger.Manual);
        var request = await invoked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(14);
        Assert.True(!request.IsCancellationRequested && runtime.GetState(provider.Id).IsRefreshing);
        clock.Advance(1);
        await initial.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ProviderStatus.Error, runtime.GetState(provider.Id).Status);
        Assert.True(request.IsCancellationRequested && !runtime.GetState(provider.Id).IsRefreshing);
        clock.Advance(10);
        await runtime.RefreshAsync(RefreshTrigger.Manual);
        Assert.Equal(1, provider.RefreshCalls);
        pending.SetResult(ProviderRefreshResult.FromSnapshot(Sample(provider.Id, clock.GetUtcNow())));
        Assert.Equal<ProviderSnapshot?>(null, runtime.GetState(provider.Id).LastGood);
    }

    private static async Task AvailabilityTimeoutUsesSameDeadline()
    {
        var clock = new ManualClock();
        var invocation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new TestProvider(ProviderId.Codex, () => Task.FromResult(ProviderRefreshResult.NoSample))
        {
            OnCheck = async token =>
            {
                invocation.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return ProviderAvailability.Available;
            }
        };
        var runtime = new ProviderRefreshCoordinator([provider], clock);
        var initial = runtime.RefreshAsync(RefreshTrigger.Manual);
        await invocation.Task.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(15);
        await initial.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, provider.RefreshCalls);
        Assert.True(!runtime.GetState(provider.Id).IsRefreshing);
    }

    private static async Task PermanentFailureWaitsForAccountChange()
    {
        var clock = new ManualClock();
        var provider = new TestProvider(ProviderId.Codex, () => Task.FromResult(ProviderRefreshResult.PermanentFailure));
        var runtime = new ProviderRefreshCoordinator([provider], clock);
        await runtime.RefreshAsync(RefreshTrigger.Startup);
        clock.Advance(600);
        await runtime.RefreshAsync(RefreshTrigger.Scheduled);
        await runtime.RefreshAsync(RefreshTrigger.Resume);
        Assert.Equal(1, provider.RefreshCalls);
        runtime.ClearAccount(provider.Id);
        await runtime.RefreshAsync(RefreshTrigger.Manual);
        Assert.Equal(2, provider.RefreshCalls);
    }

    private static async Task AccountReconnectRejectsLateQuotaAndWaitsForConsent()
    {
        var clock = new ManualClock();
        var oldRequestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldRequestCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new TaskCompletionSource<ProviderRefreshResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = new TaskCompletionSource<ProviderRefreshResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var newRequestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeout = TimeSpan.FromSeconds(5);
        TestProvider provider = null!;
        provider = new TestProvider(ProviderId.Codex, () => provider.RefreshCalls switch
        {
            1 => Task.FromResult(ProviderRefreshResult.FromSnapshot(Sample(ProviderId.Codex, Epoch))),
            2 => late.Task,
            _ => current.Task
        })
        {
            SupportsConnectionManagement = true,
            OnRefresh = token =>
            {
                if (provider.RefreshCalls == 2)
                {
                    token.Register(() => oldRequestCancelled.TrySetResult());
                    oldRequestStarted.TrySetResult();
                }
                if (provider.RefreshCalls == 3)
                    newRequestStarted.TrySetResult();
            }
        };
        var runtime = new ProviderRefreshCoordinator([provider], clock);
        await runtime.RefreshAsync(RefreshTrigger.Startup).WaitAsync(timeout);
        Assert.Equal(0, provider.CheckCalls);
        runtime.SetAccountConnected(provider.Id, true);
        await runtime.RefreshAsync(RefreshTrigger.Manual).WaitAsync(timeout);
        var generation = runtime.GetState(provider.Id).Generation;
        var oldRequest = runtime.RefreshAsync(RefreshTrigger.Manual);
        await oldRequestStarted.Task.WaitAsync(timeout);
        using var shutdown = new CancellationTokenSource();
        var scheduler = runtime.RunAsync(shutdown.Token);
        try
        {
            runtime.SetAccountConnected(provider.Id, false);
            await oldRequestCancelled.Task.WaitAsync(timeout);
            Assert.Equal(ProviderStatus.Unconnected, runtime.GetState(provider.Id).Status);
            Assert.Equal<ProviderSnapshot?>(null, runtime.GetState(provider.Id).LastGood);
            Assert.True(runtime.GetState(provider.Id).Generation > generation);
            await runtime.SetOnlineAsync(false);
            await runtime.SetOnlineAsync(true);
            await runtime.RefreshAsync(RefreshTrigger.Manual).WaitAsync(timeout);
            Assert.Equal(2, provider.RefreshCalls);

            runtime.SetAccountConnected(provider.Id, true);
            Assert.Equal(ProviderStatus.Waiting, runtime.GetState(provider.Id).Status);
            Assert.Equal(2, provider.RefreshCalls);
            late.SetResult(ProviderRefreshResult.FromSnapshot(Sample(provider.Id, Epoch.AddMinutes(1))));
            await oldRequest.WaitAsync(timeout);
            await newRequestStarted.Task.WaitAsync(timeout);
            Assert.Equal<ProviderSnapshot?>(null, runtime.GetState(provider.Id).LastGood);

            var timestamp = Epoch.AddMinutes(2);
            var fresh = ObserveProvider(runtime, provider.Id, timestamp);
            current.SetResult(ProviderRefreshResult.FromSnapshot(Sample(provider.Id, timestamp)));
            await fresh.WaitAsync(timeout);
            Assert.Equal(3, provider.RefreshCalls);
            Assert.Equal(timestamp, runtime.GetState(provider.Id).LastGood?.ObservedAtUtc);

            runtime.SetAccountConnected(provider.Id, false);
            await runtime.SetOnlineAsync(false);
            await runtime.SetOnlineAsync(true);
            foreach (var trigger in Enum.GetValues<RefreshTrigger>())
                await runtime.RefreshAsync(trigger, provider.Id).WaitAsync(timeout);
            Assert.Equal(3, provider.CheckCalls);
            Assert.Equal(ProviderStatus.Unconnected, runtime.GetState(provider.Id).Status);
            Assert.Equal<ProviderSnapshot?>(null, runtime.GetState(provider.Id).LastGood);
        }
        finally
        {
            late.TrySetResult(ProviderRefreshResult.NoSample);
            current.TrySetResult(ProviderRefreshResult.NoSample);
            await shutdown.CancelAsync();
            await scheduler.WaitAsync(timeout);
        }
    }

    private static async Task LateAccountChangeClearsQuotaAfterDeadline()
    {
        var clock = new ManualClock();
        var pending = new TaskCompletionSource<ProviderRefreshResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeout = TimeSpan.FromSeconds(5);
        TestProvider provider = null!;
        provider = new TestProvider(ProviderId.Codex, () =>
            provider.RefreshCalls == 1
                ? Task.FromResult(ProviderRefreshResult.FromSnapshot(Sample(ProviderId.Codex, Epoch)))
                : pending.Task)
        {
            SupportsConnectionManagement = true,
            OnRefresh = _ =>
            {
                if (provider.RefreshCalls == 2)
                    started.TrySetResult();
            }
        };
        var coordinator = new ProviderRefreshCoordinator([provider], clock);
        coordinator.SetAccountConnected(provider.Id, true);
        await coordinator.RefreshAsync(RefreshTrigger.Manual).WaitAsync(timeout);
        var query = coordinator.RefreshAsync(RefreshTrigger.Manual);
        await started.Task.WaitAsync(timeout);
        clock.Advance(15);
        await query.WaitAsync(timeout);
        var cleared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.StateChanged += id =>
        {
            if (coordinator.GetState(id).Status == ProviderStatus.Unconnected)
                cleared.TrySetResult();
        };
        pending.SetResult(ProviderRefreshResult.AccountChanged);
        await cleared.Task.WaitAsync(timeout);
        Assert.Equal<ProviderSnapshot?>(null, coordinator.GetState(provider.Id).LastGood);
        await coordinator.RefreshAsync(RefreshTrigger.Manual).WaitAsync(timeout);
        Assert.Equal(2, provider.RefreshCalls);
    }

    private static async Task SchedulerChecksAgainWhenDue()
    {
        var clock = new ManualClock();
        var provider = new TestProvider(ProviderId.Codex, () =>
            Task.FromResult(ProviderRefreshResult.FromSnapshot(Sample(ProviderId.Codex, clock.GetUtcNow()))));
        var runtime = new ProviderRefreshCoordinator([provider], clock);
        var initial = ObserveProvider(runtime, provider.Id, Epoch);
        var scheduled = ObserveProvider(runtime, provider.Id, Epoch.AddMinutes(5));
        using var shutdown = new CancellationTokenSource();
        var running = runtime.RunAsync(shutdown.Token);
        try
        {
            await initial.WaitAsync(TimeSpan.FromSeconds(5));
            clock.Advance(299);
            Assert.Equal(1, provider.RefreshCalls);
            clock.Advance(1);
            await scheduled.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(2, provider.RefreshCalls);
        }
        finally
        {
            await shutdown.CancelAsync();
            await running.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task SchedulerShutdownCancelsManualRefresh()
    {
        var pending = new TaskCompletionSource<ProviderRefreshResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var invoked = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new TestProvider(ProviderId.Codex, () => pending.Task)
        {
            OnRefresh = token => invoked.TrySetResult(token)
        };
        var runtime = new ProviderRefreshCoordinator([provider]);
        var refresh = runtime.RefreshAsync(RefreshTrigger.Manual);
        var request = await invoked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var shutdown = new CancellationTokenSource();
        var running = runtime.RunAsync(shutdown.Token);
        try
        {
            await shutdown.CancelAsync();
            await running.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(request.IsCancellationRequested);
            Assert.True(!runtime.GetState(provider.Id).IsRefreshing);
            await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            pending.TrySetResult(ProviderRefreshResult.NoSample);
        }
    }

    private static Task ObserveProvider(ProviderRefreshCoordinator runtime, ProviderId provider, DateTimeOffset time)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runtime.StateChanged += changed =>
        {
            if (changed == provider && runtime.GetState(provider).LastGood?.ObservedAtUtc == time)
                completion.TrySetResult();
        };
        return completion.Task;
    }

    private static async Task OfflineResumeDoesNotCheckPassiveBeforeReconnect()
    {
        var provider = new TestProvider(ProviderId.ClaudeCode, () => throw new InvalidOperationException(), ProviderMode.Passive);
        var runtime = new ProviderRefreshCoordinator([provider]);
        await runtime.RefreshAsync(RefreshTrigger.Startup);
        await runtime.SetOnlineAsync(false);
        await runtime.RefreshAsync(RefreshTrigger.Resume);
        Assert.Equal(1, provider.CheckCalls);
        await runtime.RefreshAsync(RefreshTrigger.Manual);
        Assert.Equal(2, provider.CheckCalls);
        await runtime.SetOnlineAsync(true);
        Assert.Equal(3, provider.CheckCalls);
    }

    private static async Task RetryAfterAndGraduatedBackoff()
    {
        var clock = new ManualClock();
        var provider = new TestProvider(ProviderId.Codex, () => Task.FromResult(ProviderRefreshResult.RetryLater(TimeSpan.FromSeconds(20))));
        var runtime = new ProviderRefreshCoordinator([provider], clock, () => TimeSpan.Zero);
        await runtime.RefreshAsync(RefreshTrigger.Startup);
        var expected = 1;
        foreach (var seconds in new[] { 20, 30, 60, 300 })
        {
            clock.Advance(seconds - 1);
            await runtime.RefreshAsync(RefreshTrigger.Manual);
            Assert.Equal(expected, provider.RefreshCalls);
            clock.Advance(1);
            await runtime.RefreshAsync(RefreshTrigger.Scheduled);
            Assert.Equal(++expected, provider.RefreshCalls);
        }
    }

    private static async Task OfflineRetainsDataAndReconnectRefreshes()
    {
        var clock = new ManualClock();
        var provider = new TestProvider(ProviderId.Codex, () => Task.FromResult(ProviderRefreshResult.FromSnapshot(Sample(ProviderId.Codex, clock.GetUtcNow()))));
        var runtime = new ProviderRefreshCoordinator([provider], clock);
        await runtime.RefreshAsync(RefreshTrigger.Startup);
        await runtime.SetOnlineAsync(false);
        Assert.Equal(ProviderStatus.Stale, runtime.GetState(provider.Id).Status);
        Assert.Equal(Epoch, runtime.GetState(provider.Id).LastGood?.ObservedAtUtc);
        clock.Advance(600);
        await runtime.RefreshAsync(RefreshTrigger.Scheduled);
        await runtime.RefreshAsync(RefreshTrigger.Resume);
        Assert.Equal(1, provider.RefreshCalls);
        await runtime.SetOnlineAsync(true);
        await runtime.SetOnlineAsync(true);
        Assert.Equal(2, provider.RefreshCalls);
        Assert.Equal(ProviderStatus.Fresh, runtime.GetState(provider.Id).Status);
    }

    private static async Task PassiveCheckRetainsDataWithoutQuery()
    {
        var provider = new TestProvider(ProviderId.ClaudeCode, () => throw new InvalidOperationException("Unexpected passive query."), ProviderMode.Passive);
        var runtime = new ProviderRefreshCoordinator([provider]);
        await runtime.RefreshAsync(RefreshTrigger.Startup);
        var generation = runtime.GetState(provider.Id).Generation;
        runtime.SetAccountConnected(provider.Id, false);
        Assert.Equal(generation, runtime.GetState(provider.Id).Generation);
        var sample = Sample(provider.Id, Epoch);
        runtime.AcceptPassiveSnapshot(sample, generation);
        provider.Availability = ProviderAvailability.Unconnected;
        await runtime.RefreshAsync(RefreshTrigger.Manual);
        Assert.Equal(ProviderStatus.Stale, runtime.GetState(provider.Id).Status);
        Assert.Equal(sample, runtime.GetState(provider.Id).LastGood);
        Assert.Equal(0, provider.RefreshCalls);
        runtime.ClearAccount(provider.Id);
        runtime.AcceptPassiveSnapshot(Sample(provider.Id, Epoch.AddMinutes(1)), generation);
        Assert.Equal<ProviderSnapshot?>(null, runtime.GetState(provider.Id).LastGood);
    }

    private static Task AlertDeduplication()
    {
        var policy = new LowQuotaAlertPolicy();
        var provider = new ProviderState(ProviderId.Codex).SetAvailability(ProviderAvailability.Available);
        ProviderState Observe(int minute, double percent, int resetMinute)
        {
            provider = provider.AcceptPassiveSnapshot(Sample(provider.Provider, Epoch.AddMinutes(minute), percent,
                Epoch.AddMinutes(resetMinute)), provider.Generation);
            return provider;
        }

        Assert.Equal(0, policy.Observe(Observe(0, 8, 30), false, 10).Count);
        Assert.Equal(1, policy.Observe(Observe(1, 10, 30), true, 10).Count);
        Assert.Equal(0, policy.Observe(Observe(2, 1, 30), true, 10).Count);
        Assert.Equal(0, policy.Observe(provider.BeginRefresh().FailRefresh(provider.RefreshSequence + 1), true, 10).Count);
        Assert.Equal(0, policy.Observe(Observe(3, 11, 30), true, 10).Count);
        Assert.Equal(1, policy.Observe(Observe(4, 9, 30), true, 10).Count);
        Assert.Equal(0, policy.Observe(Observe(5, 9, 31), true, 10).Count);
        Assert.Equal(1, policy.Observe(Observe(32, 9, 60), true, 10).Count);
        var previous = Observe(33, 9, 60);
        provider = provider.ClearAccount();
        Assert.Equal(1, policy.Observe(Observe(34, 9, 60), true, 10).Count);
        Assert.Equal(0, policy.Observe(previous, true, 10).Count);
        return Task.CompletedTask;
    }

    private static Task ResetCorrectionDoesNotRearmAlertEarly()
    {
        var policy = new LowQuotaAlertPolicy();
        var provider = new ProviderState(ProviderId.Codex).SetAvailability(ProviderAvailability.Available);
        foreach (var (observation, reset, expected) in new[] { (0, 30, 1), (5, 40, 0), (35, 40, 0), (41, 60, 1) })
        {
            provider = provider.AcceptPassiveSnapshot(Sample(provider.Provider, Epoch.AddMinutes(observation), 9,
                Epoch.AddMinutes(reset)), provider.Generation);
            Assert.Equal(expected, policy.Observe(provider, true, 10).Count);
        }
        return Task.CompletedTask;
    }

    private static ProviderSnapshot Sample(ProviderId id, DateTimeOffset time, double remaining = 50, DateTimeOffset? reset = null) =>
        new(id, time, [new("five-hour", "QuotaFiveHour", remaining, reset)]);

    private sealed class TestProvider(ProviderId id, Func<Task<ProviderRefreshResult>> refresh,
        ProviderMode mode = ProviderMode.Pull) : IQuotaProvider
    {
        private int refreshCalls;
        private int checkCalls;
        public ProviderId Id => id;
        public ProviderMode Mode => mode;
        public bool SupportsConnectionManagement { get; init; } = mode == ProviderMode.Passive;
        public ProviderAvailability Availability { get; set; } = ProviderAvailability.Available;
        public int RefreshCalls => Volatile.Read(ref refreshCalls);
        public int CheckCalls => Volatile.Read(ref checkCalls);
        public Func<CancellationToken, ValueTask<ProviderAvailability>>? OnCheck { get; init; }
        public Action<CancellationToken>? OnRefresh { get; init; }
        public TaskCompletionSource FirstRefresh { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public event EventHandler<ProviderSnapshot>? SnapshotReceived { add { } remove { } }

        public ValueTask<ProviderAvailability> CheckAvailabilityAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref checkCalls);
            return OnCheck?.Invoke(cancellationToken) ?? new(Availability);
        }

        public ValueTask<ProviderRefreshResult> RefreshAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref refreshCalls);
            OnRefresh?.Invoke(cancellationToken);
            FirstRefresh.TrySetResult();
            return new(refresh());
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private readonly Lock gate = new();
        private readonly List<ManualTimer> timers = [];
        private long elapsedSeconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Interlocked.Read(ref elapsedSeconds);
        public override DateTimeOffset GetUtcNow() => Epoch.AddSeconds(GetTimestamp());

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(int seconds)
        {
            ManualTimer[] due;
            lock (gate)
            {
                elapsedSeconds += seconds;
                due = timers.Where(timer => timer.DueAt <= elapsedSeconds).ToArray();
                foreach (var timer in due)
                    timer.DueAt = timer.Period == Timeout.InfiniteTimeSpan
                        ? double.PositiveInfinity : elapsedSeconds + timer.Period.TotalSeconds;
            }
            foreach (var timer in due)
                timer.Fire();
        }

        private sealed class ManualTimer(ManualClock owner, TimerCallback callback, object? state) : ITimer
        {
            private bool disposed;
            public double DueAt { get; set; }
            public TimeSpan Period { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (owner.gate)
                {
                    if (disposed)
                        return false;
                    DueAt = dueTime == Timeout.InfiniteTimeSpan
                        ? double.PositiveInfinity : owner.elapsedSeconds + dueTime.TotalSeconds;
                    Period = period;
                    if (!owner.timers.Contains(this))
                        owner.timers.Add(this);
                    return true;
                }
            }

            public void Fire() => callback(state);

            public void Dispose()
            {
                lock (owner.gate)
                {
                    disposed = true;
                    owner.timers.Remove(this);
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}

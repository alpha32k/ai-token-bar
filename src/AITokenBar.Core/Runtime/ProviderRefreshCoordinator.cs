using System.ComponentModel;
using AITokenBar.Core.Providers;

namespace AITokenBar.Core.Runtime;

public enum RefreshTrigger
{
    Startup,
    Scheduled,
    Hover,
    Manual,
    Resume,
    Reconnect
}

public sealed class ProviderRefreshCoordinator
{
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan HoverCooldown = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)];
    private readonly Lock gate = new();
    private readonly TimeProvider clock;
    private readonly Func<TimeSpan> retryJitter;
    private readonly Dictionary<ProviderId, ProviderEntry> providers;
    private TaskCompletionSource scheduleChanged = NewSignal();
    private TimeSpan refreshInterval = TimeSpan.FromMinutes(5);
    private bool online = true;
    private int running;
    private bool stopping;

    public ProviderRefreshCoordinator(IEnumerable<IQuotaProvider> providers, TimeProvider? clock = null,
        Func<TimeSpan>? retryJitter = null)
    {
        ArgumentNullException.ThrowIfNull(providers);
        this.providers = providers.ToDictionary(provider => provider.Id, provider => new ProviderEntry(provider));
        this.clock = clock ?? TimeProvider.System;
        this.retryJitter = retryJitter ?? (() => TimeSpan.FromMilliseconds(Random.Shared.Next(0, 1001)));
    }

    public event Action<ProviderId>? StateChanged;

    public ProviderState GetState(ProviderId provider)
    {
        lock (gate)
            return providers[provider].State;
    }

    public void SetRefreshInterval(int minutes)
    {
        if (minutes is not (1 or 2 or 5 or 10 or 15))
            throw new ArgumentOutOfRangeException(nameof(minutes));

        lock (gate)
        {
            refreshInterval = TimeSpan.FromMinutes(minutes);
            WakeScheduler();
        }
    }

    public Task RefreshAsync(RefreshTrigger trigger, ProviderId? provider = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(trigger))
            throw new ArgumentOutOfRangeException(nameof(trigger));

        lock (gate)
        {
            if (provider is { } id)
                return QueueRefresh(providers[id], trigger, cancellationToken);

            return Task.WhenAll(providers.Values.Select(entry => QueueRefresh(entry, trigger, cancellationToken)));
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref running, 1) != 0)
            throw new InvalidOperationException("The refresh scheduler is already running.");

        using var listenerLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var passiveListeners = providers.Values
            .Where(entry => entry.Provider.Mode == ProviderMode.Passive)
            .Select(entry => entry.Provider)
            .OfType<IPassiveQuotaListener>()
            .Select(listener => RunPassiveListenerAsync(listener, listenerLifetime.Token))
            .ToArray();

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                (Task Changed, TimeSpan? Delay) schedule;
                lock (gate)
                {
                    if (cancellationToken.IsCancellationRequested)
                        break;

                    foreach (var entry in providers.Values)
                        _ = QueueRefresh(entry, RefreshTrigger.Scheduled, cancellationToken);

                    schedule = (scheduleChanged.Task, GetNextDelay());
                }

                try
                {
                    if (schedule.Delay is { } delay)
                        await schedule.Changed.WaitAsync(delay, clock, cancellationToken).ConfigureAwait(false);
                    else
                        await schedule.Changed.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    // The next provider is due.
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            Task[] active;
            lock (gate)
            {
                stopping = true;
                active = providers.Values.Where(entry => entry.Active is not null)
                    .Select(entry =>
                    {
                        CancelActive(entry);
                        return entry.Active!.Completed.Task;
                    }).ToArray();
            }

            try
            {
                await listenerLifetime.CancelAsync().ConfigureAwait(false);
                await Task.WhenAll(active.Concat(passiveListeners)).ConfigureAwait(false);
            }
            finally
            {
                lock (gate)
                {
                    stopping = false;
                    Volatile.Write(ref running, 0);
                }
            }
        }
    }

    private async Task RunPassiveListenerAsync(IPassiveQuotaListener listener, CancellationToken cancellationToken)
    {
        var entry = providers[listener.Id];
        using var scope = new PassiveScope(cancellationToken);
        long generation;
        lock (gate)
        {
            entry.PassiveListener = scope;
            entry.State = entry.State.SetAvailability(ProviderAvailability.Available);
            generation = entry.State.Generation;
        }

        void Receive(object? sender, ProviderSnapshot sample)
        {
            if (ReferenceEquals(sender, listener) && sample.Provider == listener.Id
                && !scope.Token.IsCancellationRequested)
                AcceptPassiveSnapshot(sample, generation);
        }

        listener.SnapshotReceived += Receive;
        try
        {
            await listener.ListenAsync(scope.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (scope.Token.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or InvalidOperationException or Win32Exception)
        {
            // Pipe errors must not expose provider or Windows account details.
        }
        finally
        {
            listener.SnapshotReceived -= Receive;
            var changed = false;
            lock (gate)
            {
                entry.PassiveListener = null;
                if (entry.State.Generation == generation)
                {
                    CancelActive(entry);
                    entry.State = entry.State.LastGood is not null && !scope.Token.IsCancellationRequested
                        ? entry.State.CompleteRefresh(entry.State.RefreshSequence).MarkStale()
                        : entry.State.SetAvailability(ProviderAvailability.Unconnected);
                    WakeScheduler();
                    changed = true;
                }
            }
            if (changed)
                Publish(listener.Id);
            await scope.CancellationCompleted.ConfigureAwait(false);
        }
    }

    public async Task SetOnlineAsync(bool value, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var changed = new List<ProviderId>();
        Task reconnect = Task.CompletedTask;
        lock (gate)
        {
            if (online == value)
                return;

            online = value;
            if (!online)
            {
                foreach (var entry in providers.Values)
                {
                    if (entry.Provider.Mode != ProviderMode.Pull)
                        continue;

                    CancelActive(entry);
                    if (MarkStale(entry))
                        changed.Add(entry.Provider.Id);
                }
            }
            else
            {
                foreach (var entry in providers.Values)
                    entry.ReconnectPending = entry.AccountConnected
                        && (entry.Active is null || entry.Provider.Mode == ProviderMode.Pull);
                reconnect = Task.WhenAll(providers.Values.Select(entry => QueueRefresh(entry, RefreshTrigger.Reconnect, cancellationToken)));
            }
            WakeScheduler();
        }

        foreach (var providerId in changed)
            Publish(providerId);

        await reconnect.ConfigureAwait(false);
    }

    public void ClearAccount(ProviderId provider)
    {
        lock (gate)
        {
            var entry = providers[provider];
            entry.PassiveListener?.Cancel();
            ResetAccount(entry);
            if (entry.Provider is IPassiveQuotaListener)
                entry.State = entry.State.SetAvailability(ProviderAvailability.Unconnected);
        }

        Publish(provider);
    }

    // This controls local polling consent. Provider authentication remains independent.
    public void SetAccountConnected(ProviderId provider, bool connected)
    {
        lock (gate)
        {
            var entry = providers[provider];
            if (!entry.RequiresAccountConsent || entry.AccountConnected == connected)
                return;

            entry.AccountConnected = connected;
            ResetAccount(entry);
            entry.State = entry.State.SetAvailability(connected
                ? ProviderAvailability.Available : ProviderAvailability.Unconnected);
        }

        Publish(provider);
    }

    private void ResetAccount(ProviderEntry entry)
    {
        CancelActive(entry);
        entry.State = entry.State.ClearAccount();
        entry.PermanentFailure = false;
        entry.LastCompleted = null;
        entry.LastSuccess = null;
        entry.ReconnectPending = false;
        ResetBackoff(entry);
        WakeScheduler();
    }

    public bool AcceptPassiveSnapshot(ProviderSnapshot snapshot, long generation)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (gate)
        {
            if (!providers.TryGetValue(snapshot.Provider, out var entry) || entry.Provider.Mode != ProviderMode.Passive
                || !entry.CanReceivePassiveCallbacks)
                return false;

            var next = entry.State.AcceptPassiveSnapshot(snapshot, generation);
            if (ReferenceEquals(next, entry.State))
                return false;

            entry.State = next;
            entry.LastSuccess = clock.GetTimestamp();
        }

        Publish(snapshot.Provider);
        return true;
    }

    private Task QueueRefresh(ProviderEntry entry, RefreshTrigger trigger, CancellationToken cancellationToken)
    {
        if (!CanStart(entry) || !online && trigger is RefreshTrigger.Resume or RefreshTrigger.Reconnect)
            return Task.CompletedTask;

        if (Remaining(entry.LastCompleted, entry.Backoff) > TimeSpan.Zero)
            return Task.CompletedTask;

        if (trigger == RefreshTrigger.Scheduled && ScheduledDelay(entry) > TimeSpan.Zero)
            return Task.CompletedTask;

        if (trigger == RefreshTrigger.Reconnect && !entry.ReconnectPending)
            return Task.CompletedTask;

        if (trigger == RefreshTrigger.Hover && Remaining(entry.LastSuccess, HoverCooldown) > TimeSpan.Zero)
            return Task.CompletedTask;

        entry.ReconnectPending = false;
        entry.State = entry.State.BeginRefresh();
        var work = new ActiveRefresh(entry.State.RefreshSequence, entry.State.Generation, cancellationToken);
        entry.Active = work;
        _ = Task.Run(() => ProcessAsync(entry, work));
        return work.Completed.Task;
    }

    private async Task ProcessAsync(ProviderEntry entry, ActiveRefresh work)
    {
        using var timeout = new CancellationTokenSource(QueryTimeout, clock);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(work.Cancellation.Token, timeout.Token);
        Publish(entry.Provider.Id);
        var query = QueryAsync(entry, work, request.Token);
        RefreshOutcome outcome;
        try
        {
            outcome = await query.WaitAsync(request.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Provider exception text may contain sensitive input.
            outcome = new(ProviderRefreshResult.TransientFailure);
        }

        var queryFinished = query.IsCompleted;
        if (query.IsCompletedSuccessfully && query.Result.Result.Status == ProviderRefreshStatus.AccountChanged)
            outcome = query.Result;
        lock (gate)
        {
            var accountChanged = outcome.Result.Status == ProviderRefreshStatus.AccountChanged;
            // Invalidation survives a timed-out or canceled refresh within the same generation.
            if (!accountChanged || !TryInvalidateAccount(entry, work))
            {
                if (work.Cancellation.IsCancellationRequested)
                    entry.State = entry.State.CompleteRefresh(work.Sequence);
                else if (entry.State.Generation == work.Generation)
                    ApplyResult(entry, work.Sequence, timeout.IsCancellationRequested || accountChanged
                        ? new(ProviderRefreshResult.TransientFailure) : outcome);
            }
            if (queryFinished)
                Release(entry, work);
        }

        Publish(entry.Provider.Id);
        work.Completed.TrySetResult();
        if (queryFinished)
            return;

        // A timed-out worker still owns this provider until it actually stops.
        try
        {
            var lateOutcome = await query.ConfigureAwait(false);
            if (lateOutcome.Result.Status == ProviderRefreshStatus.AccountChanged)
            {
                bool invalidated;
                lock (gate)
                    invalidated = TryInvalidateAccount(entry, work);
                if (invalidated)
                    Publish(entry.Provider.Id);
            }
        }
        catch (Exception)
        {
            // The visible result has already been settled.
        }
        finally
        {
            lock (gate)
                Release(entry, work);
        }
    }

    private bool TryInvalidateAccount(ProviderEntry entry, ActiveRefresh work)
    {
        if (!entry.RequiresAccountConsent || entry.State.Generation != work.Generation)
            return false;

        entry.AccountConnected = false;
        ResetAccount(entry);
        entry.State = entry.State.SetAvailability(ProviderAvailability.Unconnected);
        return true;
    }

    private async Task<RefreshOutcome> QueryAsync(ProviderEntry entry, ActiveRefresh work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var availability = await entry.Provider.CheckAvailabilityAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (!IsCurrent(entry, work) || cancellationToken.IsCancellationRequested)
                return new(ProviderRefreshResult.NoSample);

            if (availability == ProviderAvailability.Unconnected && entry.State.LastGood is not null)
                return new(ProviderRefreshResult.TransientFailure);

            if (availability == ProviderAvailability.Available)
                entry.State = entry.State.SetAvailability(availability);
        }

        if (availability != ProviderAvailability.Available || entry.Provider.Mode == ProviderMode.Passive)
            return new(ProviderRefreshResult.NoSample, availability);

        cancellationToken.ThrowIfCancellationRequested();
        return new(await entry.Provider.RefreshAsync(cancellationToken).ConfigureAwait(false));
    }

    private void ApplyResult(ProviderEntry entry, long sequence, RefreshOutcome outcome)
    {
        if (!entry.State.IsRefreshing || entry.State.RefreshSequence != sequence)
            return;

        entry.LastCompleted = clock.GetTimestamp();
        if (outcome.Availability is { } availability)
            entry.State = entry.State.SetAvailability(availability);

        var result = outcome.Result.Snapshot is { } sample && sample.Provider != entry.Provider.Id
            ? ProviderRefreshResult.TransientFailure : outcome.Result;
        switch (result.Status)
        {
            case ProviderRefreshStatus.NoSample:
                entry.State = entry.State.CompleteRefresh(sequence);
                ResetBackoff(entry);
                break;
            case ProviderRefreshStatus.SampleAvailable:
                var previous = entry.State.LastGood;
                entry.State = entry.State.CompleteRefresh(sequence, result.Snapshot);
                if (!ReferenceEquals(previous, entry.State.LastGood))
                    entry.LastSuccess = entry.LastCompleted;
                ResetBackoff(entry);
                break;
            case ProviderRefreshStatus.TransientFailure:
                entry.State = entry.State.FailRefresh(sequence);
                var attempt = Math.Min(entry.Failures, RetryDelays.Length);
                entry.Failures = Math.Min(entry.Failures + 1, RetryDelays.Length);
                var delay = attempt < RetryDelays.Length
                    ? RetryDelays[attempt] + BoundedJitter()
                    : refreshInterval;
                entry.Backoff = Max(delay, result.RetryAfter.GetValueOrDefault());
                break;
            case ProviderRefreshStatus.PermanentFailure:
                entry.State = entry.State.FailRefresh(sequence);
                entry.PermanentFailure = true;
                break;
        }
    }

    private static void ResetBackoff(ProviderEntry entry)
    {
        entry.Failures = 0;
        entry.Backoff = TimeSpan.Zero;
    }

    private bool CanStart(ProviderEntry entry) => !stopping && entry.AccountConnected
        && entry.Active is null && !entry.PermanentFailure
        && entry.CanReceivePassiveCallbacks
        && (online || entry.Provider.Mode == ProviderMode.Passive);

    private static bool IsCurrent(ProviderEntry entry, ActiveRefresh work) =>
        entry.State.IsRefreshing && entry.State.RefreshSequence == work.Sequence && entry.State.Generation == work.Generation;

    private static void CancelActive(ProviderEntry entry)
    {
        if (entry.Active is { } work)
            work.Cancel();
    }

    private static bool MarkStale(ProviderEntry entry)
    {
        var previous = entry.State;
        entry.State = previous.MarkStale();
        return !ReferenceEquals(previous, entry.State);
    }

    private void Release(ProviderEntry entry, ActiveRefresh work)
    {
        entry.Active = null;
        _ = work.DisposeWhenCancelledAsync();
        WakeScheduler();
    }

    private TimeSpan? GetNextDelay()
    {
        TimeSpan? earliest = null;
        foreach (var entry in providers.Values)
        {
            if (!CanStart(entry))
                continue;

            var delay = ScheduledDelay(entry);
            if (earliest is null || delay < earliest)
                earliest = delay;
        }

        return earliest > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : earliest;
    }

    private TimeSpan ScheduledDelay(ProviderEntry entry)
    {
        var backoff = Remaining(entry.LastCompleted, entry.Backoff);
        if (entry.Backoff > TimeSpan.Zero || online && entry.ReconnectPending)
            return backoff;

        return Remaining(entry.LastCompleted, refreshInterval);
    }

    private TimeSpan Remaining(long? since, TimeSpan duration) =>
        since is { } timestamp ? Max(TimeSpan.Zero, duration - clock.GetElapsedTime(timestamp)) : TimeSpan.Zero;

    private TimeSpan BoundedJitter() => Max(TimeSpan.Zero, Min(retryJitter(), TimeSpan.FromSeconds(1)));
    private static TimeSpan Max(TimeSpan left, TimeSpan right) => left >= right ? left : right;
    private static TimeSpan Min(TimeSpan left, TimeSpan right) => left <= right ? left : right;

    private void WakeScheduler()
    {
        var previous = scheduleChanged;
        scheduleChanged = NewSignal();
        previous.TrySetResult();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void Publish(ProviderId provider)
    {
        if (StateChanged is not { } subscribers)
            return;

        foreach (Action<ProviderId> subscriber in subscribers.GetInvocationList())
        {
            try
            {
                subscriber(provider);
            }
            catch (Exception)
            {
                // A presentation subscriber cannot stop provider scheduling.
            }
        }
    }

    private sealed class ProviderEntry(IQuotaProvider provider)
    {
        public IQuotaProvider Provider { get; } = provider;
        public ProviderState State { get; set; } = new(provider.Id);
        public long? LastCompleted { get; set; }
        public long? LastSuccess { get; set; }
        public int Failures { get; set; }
        public TimeSpan Backoff { get; set; }
        public bool PermanentFailure { get; set; }
        public bool RequiresAccountConsent => Provider.Mode == ProviderMode.Pull && Provider.SupportsConnectionManagement;
        public bool AccountConnected { get; set; } =
            provider.Mode != ProviderMode.Pull || !provider.SupportsConnectionManagement;
        public bool ReconnectPending { get; set; }
        public ActiveRefresh? Active { get; set; }
        public PassiveScope? PassiveListener { get; set; }
        public bool CanReceivePassiveCallbacks => Provider is not IPassiveQuotaListener
            || PassiveListener is { Token.IsCancellationRequested: false };
    }

    private sealed class PassiveScope(CancellationToken parentToken) : IDisposable
    {
        private readonly CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(parentToken);
        public CancellationToken Token => cancellation.Token;
        public Task CancellationCompleted { get; private set; } = Task.CompletedTask;

        public void Cancel()
        {
            if (!cancellation.IsCancellationRequested)
                CancellationCompleted = cancellation.CancelAsync();
        }

        public void Dispose() => cancellation.Dispose();
    }

    private readonly record struct RefreshOutcome(ProviderRefreshResult Result, ProviderAvailability? Availability = null);

    private sealed class ActiveRefresh(long sequence, long generation, CancellationToken cancellationToken)
    {
        private Task? cancellation;

        public long Sequence { get; } = sequence;
        public long Generation { get; } = generation;
        public CancellationTokenSource Cancellation { get; } = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        public TaskCompletionSource Completed { get; } = NewSignal();

        public void Cancel() => cancellation ??= Cancellation.CancelAsync();

        public async Task DisposeWhenCancelledAsync()
        {
            try
            {
                if (cancellation is { } callbacks)
                    await callbacks.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Callback exception text may contain sensitive input.
            }
            finally
            {
                Cancellation.Dispose();
            }
        }
    }
}

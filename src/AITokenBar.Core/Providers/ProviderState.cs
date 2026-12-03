namespace AITokenBar.Core.Providers;

public enum ProviderStatus
{
    Unconnected,
    ConsentRequired,
    Unsupported,
    Waiting,
    Fresh,
    Stale,
    Error
}

public sealed record ProviderState
{
    public ProviderState(ProviderId provider)
    {
        if (!Enum.IsDefined(provider))
            throw new ArgumentOutOfRangeException(nameof(provider));

        Provider = provider;
    }

    public ProviderId Provider { get; }
    public ProviderStatus Status { get; private init; } = ProviderStatus.Unconnected;
    public ProviderSnapshot? LastGood { get; private init; }
    public bool IsRefreshing { get; private init; }
    public long Generation { get; private init; }
    public long RefreshSequence { get; private init; }

    public ProviderState SetAvailability(ProviderAvailability availability)
    {
        if (availability == ProviderAvailability.Available)
            return CanReceiveSamples ? this : this with { Status = ProviderStatus.Waiting };

        var status = availability switch
        {
            ProviderAvailability.Unconnected => ProviderStatus.Unconnected,
            ProviderAvailability.ConsentRequired => ProviderStatus.ConsentRequired,
            ProviderAvailability.Unsupported => ProviderStatus.Unsupported,
            _ => throw new ArgumentOutOfRangeException(nameof(availability))
        };
        return Status == status && !IsRefreshing ? this : Reset(status);
    }

    public ProviderState BeginRefresh() => IsRefreshing ? this : this with
    {
        IsRefreshing = true,
        RefreshSequence = checked(RefreshSequence + 1)
    };

    public ProviderState CompleteRefresh(long sequence, ProviderSnapshot? snapshot = null)
    {
        if (!IsCurrentRefresh(sequence))
            return this;

        var next = snapshot is null ? this : AcceptSnapshot(snapshot);
        return next with { IsRefreshing = false };
    }

    public ProviderState AcceptPassiveSnapshot(ProviderSnapshot snapshot, long generation)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return generation == Generation ? AcceptSnapshot(snapshot) : this;
    }

    private ProviderState AcceptSnapshot(ProviderSnapshot snapshot)
    {
        if (!CanReceiveSamples || snapshot.Provider != Provider
            || LastGood is { } previous && snapshot.ObservedAtUtc <= previous.ObservedAtUtc)
            return this;

        return this with { LastGood = snapshot, Status = ProviderStatus.Fresh };
    }

    public ProviderState FailRefresh(long sequence)
    {
        if (!IsCurrentRefresh(sequence))
            return this;

        var status = Status;
        if (CanReceiveSamples)
            status = LastGood is null ? ProviderStatus.Error : ProviderStatus.Stale;

        return this with { IsRefreshing = false, Status = status };
    }

    public ProviderState ClearAccount() => Reset(CanReceiveSamples ? ProviderStatus.Waiting : Status);

    public ProviderState MarkStale() =>
        LastGood is not null && Status != ProviderStatus.Stale ? this with { Status = ProviderStatus.Stale } : this;

    private bool CanReceiveSamples => Status is ProviderStatus.Waiting or ProviderStatus.Fresh or ProviderStatus.Stale
        or ProviderStatus.Error;

    private bool IsCurrentRefresh(long sequence) => IsRefreshing && sequence == RefreshSequence;

    private ProviderState Reset(ProviderStatus status) => this with
    {
        LastGood = null,
        IsRefreshing = false,
        Status = status,
        Generation = checked(Generation + 1)
    };
}

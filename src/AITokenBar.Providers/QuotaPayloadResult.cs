using AITokenBar.Core.Providers;

namespace AITokenBar.Providers;

public enum QuotaPayloadStatus
{
    Invalid,
    NoData,
    Sample,
    AccountChanged
}

public readonly struct QuotaPayloadResult
{
    internal QuotaPayloadResult(QuotaPayloadStatus status, ProviderSnapshot? snapshot = null)
    {
        Status = status;
        Snapshot = snapshot;
    }

    public QuotaPayloadStatus Status { get; }
    public ProviderSnapshot? Snapshot { get; }
}

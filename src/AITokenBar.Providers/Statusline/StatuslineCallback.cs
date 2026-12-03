using System.Security.Cryptography;
using AITokenBar.Core.Providers;

namespace AITokenBar.Providers.Statusline;

public static class StatuslineCallback
{
    private static readonly TimeSpan InputTimeout = TimeSpan.FromSeconds(1);

    public static async Task ForwardAsync(ProviderId provider, Guid channel, Stream input, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (channel == Guid.Empty || provider is not (ProviderId.ClaudeCode or ProviderId.Antigravity))
            return;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(InputTimeout);
        var buffer = new byte[ProviderPayload.MaximumPayloadBytes + 1];
        try
        {
            var length = await input.ReadAtLeastAsync(buffer, buffer.Length, false, deadline.Token)
                .ConfigureAwait(false);
            if (length > ProviderPayload.MaximumPayloadBytes)
                return;

            var payload = buffer.AsMemory(0, length);
            var observedAt = clock.GetUtcNow();
            var result = provider == ProviderId.ClaudeCode
                ? ClaudeStatuslinePayload.Parse(payload, observedAt)
                : AntigravityStatuslinePayload.Parse(payload, observedAt);
            CryptographicOperations.ZeroMemory(buffer);
            if (result.Snapshot is { } snapshot)
                _ = await LocalStatuslinePipe.SendAsync(channel, snapshot, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
        catch (IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }
}

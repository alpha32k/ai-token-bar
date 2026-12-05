using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Unicode;

namespace AITokenBar.Providers;

public static class CodexQuotaStdio
{
    private const int MaximumMessages = 64;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private static readonly JsonDocumentOptions JsonOptions = new() { AllowDuplicateProperties = false, MaxDepth = 16 };

    // Streams are owned by the caller. This protocol component never launches or authenticates a process.
    public static async Task<QuotaPayloadResult> ReadAsync(Stream responses, Stream requests, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        var token = timeout.Token;
        var readBuffer = new byte[4096];
        var line = new byte[ProviderPayload.MaximumPayloadBytes];
        var position = 0;
        var available = 0;
        var count = 0;
        var expectedId = 0;
        var routingReady = false;
        try
        {
            await SendAsync("""
                {"id":0,"method":"initialize","params":{"clientInfo":{"name":"ai_token_bar","title":"AI Token Bar","version":"0.1.0"}}}
                """u8.ToArray()).ConfigureAwait(false);

            for (var message = 0; message < MaximumMessages;)
            {
                if (position == available)
                {
                    available = await responses.ReadAsync(readBuffer, token).ConfigureAwait(false);
                    position = 0;
                    if (available == 0)
                        return default;
                }

                var separator = Array.IndexOf(readBuffer, (byte)'\n', position, available - position);
                var end = separator >= 0 ? separator : available;
                var length = end - position;
                if (length > line.Length - count)
                    return default;
                Array.Copy(readBuffer, position, line, count, length);
                count += length;
                position = separator >= 0 ? separator + 1 : end;
                if (separator < 0)
                    continue;

                message++;
                var payload = line.AsMemory(0, count);
                if (!Utf8.IsValid(payload.Span))
                    return default;
                using var envelope = JsonDocument.Parse(payload, JsonOptions);
                count = 0;
                var root = envelope.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return default;

                if (root.TryGetProperty("method", out var method))
                {
                    if (method.ValueKind != JsonValueKind.String || root.TryGetProperty("id", out _))
                        return default;
                    if (method.ValueEquals("account/updated"))
                    {
                        if (IsAccountChange(root))
                            return new(QuotaPayloadStatus.AccountChanged);
                        if (expectedId != 1 || routingReady || !IsInitialManagedRoutingReady(root))
                            return default;
                        routingReady = true;
                    }
                    continue;
                }

                if (!root.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number ||
                    !id.TryGetInt32(out var value) || value != expectedId || root.TryGetProperty("error", out _) ||
                    !root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
                    return default;

                if (expectedId == 1)
                    return CodexQuotaPayload.ReadResult(result, clock.GetUtcNow());

                expectedId = 1;
                await SendAsync("""{"method":"initialized","params":{}}"""u8.ToArray()).ConfigureAwait(false);
                await SendAsync("""
                    {"id":1,"method":"account/rateLimits/read","params":{"excludeResetCreditDetails":true}}
                    """u8.ToArray()).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or JsonException or InvalidOperationException
            or ArgumentOutOfRangeException)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(readBuffer);
            CryptographicOperations.ZeroMemory(line);
        }

        return default;

        async Task SendAsync(byte[] request)
        {
            await requests.WriteAsync(request, token).ConfigureAwait(false);
            await requests.WriteAsync("\n"u8.ToArray(), token).ConfigureAwait(false);
            await requests.FlushAsync(token).ConfigureAwait(false);
        }
    }

    // This startup notification describes unchanged authentication ownership.
    private static bool IsInitialManagedRoutingReady(JsonElement notification) =>
        notification.TryGetProperty("params", out var data) && data.ValueKind == JsonValueKind.Object
        && data.TryGetProperty("reason", out var reason) && reason.ValueKind == JsonValueKind.String
        && reason.ValueEquals("workspaceRoutingReady")
        && data.TryGetProperty("authMode", out var mode) && mode.ValueKind == JsonValueKind.String
        && mode.ValueEquals("chatgpt");

    private static bool IsAccountChange(JsonElement notification) =>
        notification.TryGetProperty("params", out var data) && data.ValueKind == JsonValueKind.Object
        && data.TryGetProperty("authMode", out var mode) && mode.ValueKind is JsonValueKind.Null or JsonValueKind.String
        && (!data.TryGetProperty("reason", out var reason) || reason.ValueKind == JsonValueKind.Null);
}

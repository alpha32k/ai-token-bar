using System.IO;
using System.Text;
using System.Text.Json;
using AITokenBar.Providers;

namespace AITokenBar.Foundation.Tests;

internal static class CodexStdioTests
{
    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(CodexStdioUsesOnlyQuotaMethods), CodexStdioUsesOnlyQuotaMethods),
        (nameof(CodexStdioAcceptsInitialRoutingReadiness), CodexStdioAcceptsInitialRoutingReadiness),
        (nameof(CodexStdioFailsClosedOnAccountChange), CodexStdioFailsClosedOnAccountChange)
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
            """{"method":"account/updated","params":{"authMode":"chatgpt","reason":null}}""",
            """{"method":"account/updated","params":{"authMode":"chatgpt","reason":"unknown"}}""",
            """{"method":"account/updated","params":{"authMode":"apikey","reason":"workspaceRoutingReady"}}""",
            """{"method":"account/updated","params":{"authMode":"chatgpt","reason":"workspaceRoutingReady"},"id":2}""",
            """
            {"method":"account/updated","params":{"authMode":"chatgpt","reason":"workspaceRoutingReady"}}
            {"method":"account/updated","params":{"authMode":"chatgpt","reason":"workspaceRoutingReady"}}
            """,
            """
            {"method":"account/updated","params":{"authMode":"chatgpt","reason":"workspaceRoutingReady"}}
            {"method":"account/updated","params":{"authMode":"chatgpt","reason":null}}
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

    private static MemoryStream Lines(string content) => new(Encoding.UTF8.GetBytes(content + "\n"));
}

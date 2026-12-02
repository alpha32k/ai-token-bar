using System.Text;
using AITokenBar.Core.Providers;
using AITokenBar.Providers;

namespace AITokenBar.Foundation.Tests;

internal static class ProviderContractTests
{
    internal static readonly DateTimeOffset Observation = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    internal const long LaterReset = 1800000000;

    public static IEnumerable<(string, Func<Task>)> Cases =>
    [
        (nameof(CodexUsesExactBucketAndSupportedDurations), Wrap(CodexUsesExactBucketAndSupportedDurations)),
        (nameof(CodexSupportsLegacyBucketWithoutMerging), Wrap(CodexSupportsLegacyBucketWithoutMerging)),
        (nameof(CodexRejectsDuplicateDurationAndInvalidUsage), Wrap(CodexRejectsDuplicateDurationAndInvalidUsage)),
        (nameof(CodexSkipsUnrecognizedOrExpiredWindows), Wrap(CodexSkipsUnrecognizedOrExpiredWindows)),
        (nameof(ClaudeMapsSubscriptionWindowsOnly), Wrap(ClaudeMapsSubscriptionWindowsOnly)),
        (nameof(ClaudeHandlesAbsentAndExpiredValues), Wrap(ClaudeHandlesAbsentAndExpiredValues)),
        (nameof(ClaudeRejectsInvalidRecognizedValue), Wrap(ClaudeRejectsInvalidRecognizedValue)),
        (nameof(AntigravityMapsOnlyDocumentedFraction), Wrap(AntigravityMapsOnlyDocumentedFraction)),
        (nameof(AntigravitySkipsDisabledAndAmountOnlyBuckets), Wrap(AntigravitySkipsDisabledAndAmountOnlyBuckets)),
        (nameof(AntigravityRejectsAmbiguousResetAndFraction), Wrap(AntigravityRejectsAmbiguousResetAndFraction)),
        (nameof(AllParsersRejectInvalidOrUnboundedPayloads), Wrap(AllParsersRejectInvalidOrUnboundedPayloads))
    ];

    private static Func<Task> Wrap(Action test) => () =>
    {
        test();
        return Task.CompletedTask;
    };

    private static void CodexUsesExactBucketAndSupportedDurations()
    {
        var sample = Sample(CodexQuotaPayload.Parse(Bytes("""
            {"accountId":"synthetic-unused","rateLimitResetCredits":{"ignored":123},
             "rateLimits":{"limitId":"codex","primary":{"usedPercent":1,"windowDurationMins":300}},
             "rateLimitsByLimitId":{
              "unknown":{"limitId":"unknown","primary":{"usedPercent":0,"windowDurationMins":300}},
              "codex":{"limitId":"codex","primary":{"usedPercent":17,"windowDurationMins":300,"resetsAt":1800000000},
                "secondary":{"usedPercent":34,"windowDurationMins":10080,"resetsAt":null}}}}
            """), Observation), ProviderId.Codex);
        Window(sample.Windows[0], "QuotaFiveHour", 83, LaterReset);
        Window(sample.Windows[1], "QuotaWeekly", 66, null);
        Assert.Equal(TimeSpan.FromHours(5), sample.Windows[0].Duration);
        Assert.Equal(TimeSpan.FromDays(7), sample.Windows[1].Duration);
    }

    private static void CodexSupportsLegacyBucketWithoutMerging()
    {
        var sample = Sample(CodexQuotaPayload.Parse(Bytes("""
            {"rateLimits":{"limitId":null,"primary":{"usedPercent":25,"windowDurationMins":10080},"secondary":null}}
            """), Observation), ProviderId.Codex);
        Window(sample.Windows.Single(), "QuotaWeekly", 75, null);
        var mappedMissing = CodexQuotaPayload.Parse(Bytes("""
            {"rateLimits":{"limitId":"codex","primary":{"usedPercent":25,"windowDurationMins":10080}},
             "rateLimitsByLimitId":{"separate":{"limitId":"separate"}}}
            """), Observation);
        Assert.Equal(QuotaPayloadStatus.NoData, mappedMissing.Status);
        Assert.Equal(QuotaPayloadStatus.Invalid, CodexQuotaPayload.Parse(Bytes("""
            {"rateLimitsByLimitId":{"codex":{"primary":{"usedPercent":25,"windowDurationMins":300}}}}
            """), Observation).Status);
    }

    private static void CodexRejectsDuplicateDurationAndInvalidUsage()
    {
        var duplicate = CodexQuotaPayload.Parse(Bytes("""
            {"rateLimits":{"primary":{"usedPercent":25,"windowDurationMins":300,"resetsAt":1000},
              "secondary":{"usedPercent":26,"windowDurationMins":300}}}
            """), Observation);
        Assert.Equal(QuotaPayloadStatus.Invalid, duplicate.Status);
        foreach (var invalid in new[] { "-1", "101", "17.5", "1e999", "\"9\"" })
        {
            var json = "{\"rateLimits\":{\"primary\":{\"windowDurationMins\":300,\"usedPercent\":" + invalid + "}}}";
            Assert.Equal(QuotaPayloadStatus.Invalid, CodexQuotaPayload.Parse(Bytes(json), Observation).Status);
        }
    }

    private static void CodexSkipsUnrecognizedOrExpiredWindows()
    {
        var payload = CodexQuotaPayload.Parse(Bytes("""
            {"rateLimits":{"primary":{"usedPercent":25,"windowDurationMins":42},
              "secondary":{"usedPercent":26,"windowDurationMins":10080,"resetsAt":1000}}}
            """), Observation);
        Assert.Equal(QuotaPayloadStatus.NoData, payload.Status);
        Assert.True(payload.Snapshot is null);
    }

    private static void ClaudeMapsSubscriptionWindowsOnly()
    {
        var sample = Sample(ClaudeStatuslinePayload.Parse(Bytes("""
            {"session_id":"discard-me","context_window":{"used_percentage":100},
             "rate_limits":{"five_hour":{"used_percentage":0,"resets_at":1800000000},
                "seven_day":{"used_percentage":100},"spend_limit":{"used_percentage":9}}}
            """), Observation), ProviderId.ClaudeCode);
        Window(sample.Windows[0], "QuotaFiveHour", 100, LaterReset);
        Window(sample.Windows[1], "QuotaWeekly", 0, null);
    }

    private static void ClaudeHandlesAbsentAndExpiredValues()
    {
        foreach (var json in new[]
        {
            "{}",
            "{\"rate_limits\":{\"spend_limit\":{\"used_percentage\":2}}}",
            "{\"rate_limits\":{\"five_hour\":{\"used_percentage\":30,\"resets_at\":1000}}}"
        })
            Assert.Equal(QuotaPayloadStatus.NoData, ClaudeStatuslinePayload.Parse(Bytes(json), Observation).Status);

        var sample = Sample(ClaudeStatuslinePayload.Parse(Bytes("""
            {"rate_limits":{"seven_day":{"used_percentage":20.25}}}
            """), Observation), ProviderId.ClaudeCode);
        Window(sample.Windows.Single(), "QuotaWeekly", 79.75, null);
    }

    private static void ClaudeRejectsInvalidRecognizedValue()
    {
        var invalid = ClaudeStatuslinePayload.Parse(Bytes("""
            {"rate_limits":{"five_hour":{"used_percentage":10},"seven_day":{"used_percentage":40,"resets_at":1.5}}}
            """), Observation);
        Assert.Equal(QuotaPayloadStatus.Invalid, invalid.Status);
        Assert.True(invalid.Snapshot is null);
    }

    private static void AntigravityMapsOnlyDocumentedFraction()
    {
        var sample = Sample(AntigravityStatuslinePayload.Parse(Bytes("""
            {"email":"discard-me","quota":{"future-type":{"remaining_fraction":0.6},
              "gemini-weekly":{"remaining_fraction":0.9378,"reset_time":"2027-02-04T10:15:00.123Z"}}}
            """), Observation), ProviderId.Antigravity);
        var window = sample.Windows.Single();
        Assert.Equal("QuotaGeminiWeekly", window.DisplayKey);
        Assert.True(Math.Abs(window.RemainingPercent!.Value - 93.78) < 1e-9);
        Assert.Equal(new DateTimeOffset(2027, 2, 4, 10, 15, 0, 123, TimeSpan.Zero), window.ResetAtUtc!.Value);

        var offset = Sample(AntigravityStatuslinePayload.Parse(Bytes("""
            {"quota":{"gemini-weekly":{"remaining_fraction":1,"reset_time":"2027-02-04T13:15:00+03:00"}}}
            """), Observation), ProviderId.Antigravity);
        Assert.Equal(new DateTimeOffset(2027, 2, 4, 10, 15, 0, TimeSpan.Zero), offset.Windows.Single().ResetAtUtc!.Value);
    }

    private static void AntigravitySkipsDisabledAndAmountOnlyBuckets()
    {
        foreach (var json in new[]
        {
            "{\"quota\":{\"gemini-weekly\":{\"disabled\":true,\"remaining_fraction\":0.9}}}",
            "{\"quota\":{\"gemini-weekly\":{\"remaining_amount\":170,\"reset_in_seconds\":80}}}",
            "{\"quota\":{\"gemini-weekly\":{\"remaining_fraction\":0.9,\"reset_time\":\"2026-01-01T00:00:00Z\"}}}",
            "{\"quota\":{\"claude-weekly\":{\"remaining_fraction\":0.8}}}"
        })
            Assert.Equal(QuotaPayloadStatus.NoData, AntigravityStatuslinePayload.Parse(Bytes(json), Observation).Status);

        var sample = Sample(AntigravityStatuslinePayload.Parse(Bytes("""
            {"quota":{"gemini-weekly":{"remaining_fraction":0,"reset_in_seconds":90}}}
            """), Observation), ProviderId.Antigravity);
        Window(sample.Windows.Single(), "QuotaGeminiWeekly", 0, null);
    }

    private static void AntigravityRejectsAmbiguousResetAndFraction()
    {
        foreach (var json in new[]
        {
            "{\"quota\":{\"gemini-weekly\":{\"remaining_fraction\":1.1}}}",
            "{\"quota\":{\"gemini-weekly\":{\"remaining_fraction\":0.3,\"reset_time\":\"2027-01-01T10:00:00\"}}}",
            "{\"quota\":{\"gemini-weekly\":{\"remaining_fraction\":0.3,\"disabled\":\"false\"}}}",
            """{"quota":{"gemini-weekly":{"remaining_fraction":0.3,"reset_time":"\uDEAD"}}}"""
        })
            Assert.Equal(QuotaPayloadStatus.Invalid, AntigravityStatuslinePayload.Parse(Bytes(json), Observation).Status);
    }

    private static void AllParsersRejectInvalidOrUnboundedPayloads()
    {
        Func<ReadOnlyMemory<byte>, DateTimeOffset, QuotaPayloadResult>[] parsers =
            [CodexQuotaPayload.Parse, ClaudeStatuslinePayload.Parse, AntigravityStatuslinePayload.Parse];
        foreach (var parse in parsers)
        {
            foreach (var data in new[]
            {
                Bytes("[]"), Bytes("{}{}"), Bytes("{\"repeat\":1,\"repeat\":2}"),
                Bytes("""{"\uDEAD":1}"""), [(byte)'{', (byte)'"', 0xFF, (byte)'"', (byte)'}'],
                new byte[256 * 1024], []
            })
            {
                var result = parse(data, Observation);
                Assert.Equal(QuotaPayloadStatus.Invalid, result.Status);
                Assert.True(result.Snapshot is null);
            }
        }
    }

    internal static byte[] Bytes(string json) => Encoding.UTF8.GetBytes(json);

    private static ProviderSnapshot Sample(QuotaPayloadResult result, ProviderId provider)
    {
        Assert.Equal(QuotaPayloadStatus.Sample, result.Status);
        Assert.True(result.Snapshot is not null);
        Assert.Equal(provider, result.Snapshot!.Provider);
        Assert.Equal(Observation, result.Snapshot.ObservedAtUtc);
        return result.Snapshot;
    }

    private static void Window(QuotaWindow window, string displayKey, double percent, long? resetSeconds)
    {
        Assert.Equal(displayKey, window.DisplayKey);
        Assert.Equal<double?>(percent, window.RemainingPercent);
        Assert.Equal<DateTimeOffset?>(resetSeconds is { } seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null, window.ResetAtUtc);
    }
}

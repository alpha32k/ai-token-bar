using System.Buffers.Binary;
using AITokenBar.Core.Providers;

namespace AITokenBar.Providers.Statusline;

internal static class StatuslineFrame
{
    private const byte Version = 1;
    private const int HeaderSize = 2;
    private const int RecordSize = 17;
    internal const int Size = HeaderSize + 2 * RecordSize;

    internal static byte[]? Encode(ProviderSnapshot sample)
    {
        if (sample.Windows.Length > 2)
            return null;

        var frame = new byte[Size];
        frame[0] = Version;
        frame[1] = (byte)sample.Windows.Length;
        for (var index = 0; index < sample.Windows.Length; index++)
        {
            var window = sample.Windows[index];
            var code = (sample.Provider, window.Id) switch
            {
                (ProviderId.ClaudeCode, "five-hour") => (byte)1,
                (ProviderId.ClaudeCode, "weekly") => (byte)2,
                (ProviderId.Antigravity, "gemini-weekly") => (byte)3,
                _ => (byte)0
            };
            var slot = GetSlot(sample.Provider, code);
            if (slot is not { } knownSlot || window.DisplayKey != knownSlot.DisplayKey ||
                window.Duration != knownSlot.Duration || window.RemainingPercent is not { } percent ||
                window.ResetAtUtc <= sample.ObservedAtUtc)
                return null;

            var record = frame.AsSpan(HeaderSize + index * RecordSize, RecordSize);
            record[0] = code;
            BinaryPrimitives.WriteDoubleLittleEndian(record[1..], percent);
            BinaryPrimitives.WriteInt64LittleEndian(record[9..], window.ResetAtUtc?.UtcTicks ?? 0);
        }

        return frame;
    }

    internal static ProviderSnapshot? Decode(ReadOnlySpan<byte> frame, ProviderId expectedProvider,
        DateTimeOffset observation)
    {
        if (frame.Length != Size || frame[0] != Version || frame[1] is < 1 or > 2)
            return null;

        var observedAtUtc = observation.ToUniversalTime();
        var windows = new List<QuotaWindow>(frame[1]);
        var seenCodes = 0;
        for (var index = 0; index < frame[1]; index++)
        {
            var record = frame.Slice(HeaderSize + index * RecordSize, RecordSize);
            var code = record[0];
            var slot = GetSlot(expectedProvider, code);
            var percent = BinaryPrimitives.ReadDoubleLittleEndian(record[1..]);
            var ticks = BinaryPrimitives.ReadInt64LittleEndian(record[9..]);
            if (slot is not { } knownSlot || (seenCodes & (1 << code)) != 0 ||
                !double.IsFinite(percent) || percent is < 0 or > 100 ||
                ticks < 0 || ticks > DateTimeOffset.MaxValue.UtcTicks)
                return null;

            var reset = ticks == 0 ? (DateTimeOffset?)null : new DateTimeOffset(ticks, TimeSpan.Zero);
            if (reset <= observedAtUtc)
                return null;

            seenCodes |= 1 << code;
            windows.Add(knownSlot.Window(percent, reset));
        }

        var unusedBytes = frame[(HeaderSize + frame[1] * RecordSize)..];
        return unusedBytes.ContainsAnyExcept((byte)0)
            ? null
            : new ProviderSnapshot(expectedProvider, observedAtUtc, windows);
    }

    private static QuotaSlot? GetSlot(ProviderId provider, byte code) => (provider, code) switch
    {
        (ProviderId.ClaudeCode, 1) => QuotaSlot.FiveHour,
        (ProviderId.ClaudeCode, 2) => QuotaSlot.Weekly,
        (ProviderId.Antigravity, 3) => QuotaSlot.GeminiWeekly,
        _ => null
    };
}

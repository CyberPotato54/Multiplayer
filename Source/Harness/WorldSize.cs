using System.Globalization;
using System.Text.RegularExpressions;

namespace Multiplayer.Harness;

/// One join point's world size and timing as the server reported it (L503).
public sealed record WorldSizeLine(int Tick, string Cause, string Issuer, long UploadMs, long WorldBytes, long WriteMs,
    string Result, DateTime Utc = default);

/// Parses the server's line `Timing: join point at tick T (cause, issuer I): upload after U ms, world bytes W,
/// write X ms (R).` (ServerTimingText.JoinPoint). The started and aborted lines (L504, L510) give nothing.
public static class WorldSize
{
    public const string Prefix = "Timing: join point at tick ";

    private static readonly Regex Line = new(
        @"^Timing: join point at tick (\d+) \((.+), issuer (.+)\): upload after (\d+) ms, world bytes (\d+), " +
        @"write (\d+) ms \((.+)\)\.$", RegexOptions.CultureInvariant);

    public static WorldSizeLine? TryParse(string text)
    {
        var m = Line.Match(text);
        if (!m.Success) return null;
        if (!int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture,
            out var tick)) return null;
        if (!long.TryParse(m.Groups[4].Value, NumberStyles.None, CultureInfo.InvariantCulture,
            out var upload)) return null;
        if (!long.TryParse(m.Groups[5].Value, NumberStyles.None, CultureInfo.InvariantCulture,
            out var bytes)) return null;
        if (!long.TryParse(m.Groups[6].Value, NumberStyles.None, CultureInfo.InvariantCulture,
            out var write)) return null;
        return new WorldSizeLine(tick, m.Groups[2].Value, m.Groups[3].Value, upload, bytes, write, m.Groups[7].Value);
    }
}

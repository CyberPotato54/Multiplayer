using System;
using System.Diagnostics;
using System.Globalization;

namespace Multiplayer.Common;

/// <summary>Reads the Stopwatch and formats milliseconds for the timing lines.</summary>
public static class TimingClock
{
    public static long Timestamp() => Stopwatch.GetTimestamp();

    public static double Ms(long fromTimestamp, long toTimestamp) =>
        (toTimestamp - fromTimestamp) * 1000.0 / Stopwatch.Frequency;

    // Divides the frequency first: Stopwatch.GetTimestamp() * 1000 overflows a long after about 100 days of uptime
    // where the frequency is 1 GHz.
    public static long NowMs() => Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 1000);

    /// <summary>Whole milliseconds, rounded half away from zero, written with the invariant culture.</summary>
    public static string WholeMs(double ms) =>
        ((long)Math.Round(ms, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture);
}

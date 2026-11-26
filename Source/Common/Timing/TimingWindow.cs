using System;
using System.Globalization;

namespace Multiplayer.Common;

/// <summary>
/// Sums a series of timed calls over a window of server time and writes the sync opinion line (L507). It is used on
/// the server thread only.
/// </summary>
public sealed class TimingWindow
{
    private long startMs;
    private double totalMs, longestMs;
    private long bytes;

    public TimingWindow(long startMs)
    {
        this.startMs = startMs;
    }

    public int Count { get; private set; }

    public void Add(double ms, long bytes)
    {
        Count++;
        totalMs += ms;
        if (ms > longestMs) longestMs = ms;
        this.bytes += bytes;
    }

    /// <summary>
    /// The line for the window since the start or the last call, then a new window from nowMs. Null when Count is 0
    /// (a new window starts then too).
    /// </summary>
    public string? TakeLine(long nowMs)
    {
        string? line = null;
        if (Count > 0)
        {
            var seconds = Math.Round((nowMs - startMs) / 1000.0, MidpointRounding.AwayFromZero);
            line = $"Timing: sync opinions in the last {((long)seconds).ToString(CultureInfo.InvariantCulture)} s: " +
                   $"{Count.ToString(CultureInfo.InvariantCulture)}, {TimingClock.WholeMs(totalMs)} ms in all, " +
                   $"longest {TimingClock.WholeMs(longestMs)} ms, bytes {bytes.ToString(CultureInfo.InvariantCulture)}.";
        }

        startMs = nowMs;
        Count = 0;
        totalMs = 0;
        longestMs = 0;
        bytes = 0;
        return line;
    }
}

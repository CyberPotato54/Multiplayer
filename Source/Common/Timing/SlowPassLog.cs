using System.Globalization;

namespace Multiplayer.Common;

/// <summary>Writes the line L508 for a server loop pass over 50 ms, at most once per second.</summary>
public sealed class SlowPassLog
{
    public const double ThresholdMs = 50;
    public const long MinGapMs = 1000;

    private int count;
    private long? lastLoggedAt;

    public string? Observe(double passMs, long nowMs)
    {
        if (passMs <= ThresholdMs) return null;
        count++;
        if (lastLoggedAt != null && nowMs - lastLoggedAt.Value < MinGapMs) return null;

        var line = $"Timing: a server loop pass took {TimingClock.WholeMs(passMs)} ms " +
                   $"(passes over 50 ms since the last such line: {count.ToString(CultureInfo.InvariantCulture)}).";
        count = 0;
        lastLoggedAt = nowMs;
        return line;
    }
}

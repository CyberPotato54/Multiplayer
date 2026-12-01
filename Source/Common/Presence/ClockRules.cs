namespace Multiplayer.Common.Presence;

/// <summary>Whole days of a colony's clock and the difference between two clocks. Pure; negative ticks count as 0.</summary>
public static class ClockRules
{
    public const long TicksPerDay = 60000;

    /// <summary>The day of a clock: 1 for the first 60000 ticks.</summary>
    public static int DayOf(long ticks)
    {
        var day = Clamp(ticks) / TicksPerDay + 1;
        return day > int.MaxValue ? int.MaxValue : (int)day;
    }

    /// <summary>The whole days other is ahead of own (positive) or behind it (negative), toward zero.</summary>
    public static int Offset(long own, long other)
    {
        var days = (Clamp(other) - Clamp(own)) / TicksPerDay;
        return days > int.MaxValue ? int.MaxValue : days < int.MinValue ? int.MinValue : (int)days;
    }

    public static string ClockText(long own, long other)
    {
        var d = Offset(own, other);
        if (d == 0) return PresenceTexts.ClockSame;
        return d > 0 ? PresenceTexts.ClockAhead(d) : PresenceTexts.ClockBehind(-d);
    }

    private static long Clamp(long ticks) => ticks < 0 ? 0 : ticks;
}

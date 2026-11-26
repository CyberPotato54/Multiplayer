using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// <summary>The span between two consecutive "maps" readings of one map: M4's timer rate and map ticks per timer
/// tick.</summary>
public sealed record RateWindow(string Role, int MapId, DateTime From, DateTime To, int TimerFrom, int TimerTo,
    int TicksFrom, int TicksTo, int Speed, double RateFrom, double RateTo, bool Mixed, bool HoldsStop)
{
    public const double Tolerance = 0.02;

    public double TimerPerSecond
    {
        get
        {
            var seconds = (To - From).TotalSeconds;
            return seconds <= 0 ? 0 : (TimerTo - TimerFrom) / seconds;
        }
    }

    public double MapPerTimer => TimerTo == TimerFrom ? 0 : (double)(TicksTo - TicksFrom) / (TimerTo - TimerFrom);

    // Speed 3 runs at 6, or 12 while every awake-able colonist sleeps, so one reading cannot fix the rate.
    public double RateLow => Speed == 3 ? 6 : RateFrom;

    public double RateHigh => Speed == 3 ? 12 : RateFrom;

    public bool? WithinRate
    {
        get
        {
            if (Mixed || RateFrom <= 0 || RateTo <= 0)
                return null;
            var perTimer = MapPerTimer;
            return perTimer >= RateLow * (1 - Tolerance) && perTimer <= RateHigh * (1 + Tolerance);
        }
    }
}

public static class RateSeries
{
    private const double SameRate = 1e-9;

    /// <summary>The windows of one role's events in file order, per map. A reading whose timer does not rise starts a
    /// new window and closes none.</summary>
    public static IReadOnlyList<RateWindow> Of(string role, IReadOnlyList<HarnessEvent> events)
    {
        var windows = new List<RateWindow>();
        var last = new Dictionary<int, (DateTime Utc, int Timer, MapReading Reading)>();
        var stops = new List<DateTime>();
        foreach (var e in events)
        {
            if (e.Name == "stop")
            {
                stops.Add(e.Utc);
                continue;
            }
            if (!MapsLine.TryParse(e, out var timer, out var maps))
                continue;
            foreach (var m in maps)
            {
                if (last.TryGetValue(m.MapId, out var prev) && timer > prev.Timer)
                {
                    var mixed = prev.Reading.Speed != m.Speed || Math.Abs(prev.Reading.Rate - m.Rate) > SameRate;
                    var holdsStop = stops.Exists(s => s > prev.Utc && s <= e.Utc);
                    windows.Add(new RateWindow(role, m.MapId, prev.Utc, e.Utc, prev.Timer, timer, prev.Reading.Ticks,
                        m.Ticks, m.Speed, prev.Reading.Rate, m.Rate, mixed, holdsStop));
                }
                last[m.MapId] = (e.Utc, timer, m);
            }
        }
        return windows;
    }
}

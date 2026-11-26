using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Multiplayer.Common;

/// <summary>
/// Collects the time of timer ticks, the world and each map for L514. Main thread only. Tickable and map parts count
/// only between BeginTimerTick and AddTimerTick, so the tick that every load runs after it is left out.
/// </summary>
public sealed class TickTimes
{
    public const int MaxMapsListed = 16;

    private sealed class Part
    {
        public double ms;
        public int ticks;
        public int viewed;
        public double pathWaitMs;
        public double tickListsMs;
    }

    private readonly Part world = new();
    private readonly SortedDictionary<int, Part> maps = new();
    private bool open;
    private bool hasTimer;
    private int firstTimer;
    private int lastTimer;
    private int timerTicks;
    private double timerMs;

    public void BeginTimerTick() => open = true;

    public void AddTimerTick(int timer, double ms)
    {
        open = false;
        if (!hasTimer)
        {
            hasTimer = true;
            firstTimer = timer;
        }

        lastTimer = timer;
        timerTicks++;
        timerMs += ms;
    }

    public void AddTickable(int tickableId, double ms)
    {
        if (!open) return;
        var part = Get(tickableId);
        part.ms += ms;
        part.ticks++;
    }

    public void AddMapParts(int mapId, bool viewed, double pathWaitMs, double tickListsMs)
    {
        if (!open) return;
        var part = Get(mapId);
        if (viewed) part.viewed++;
        part.pathWaitMs += pathWaitMs;
        part.tickListsMs += tickListsMs;
    }

    private Part Get(int id)
    {
        if (id == -1) return world;
        if (!maps.TryGetValue(id, out var part)) maps[id] = part = new Part();
        return part;
    }

    public string? TakeLine()
    {
        if (!hasTimer)
        {
            Reset();
            return null;
        }

        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("MpTiming ticks from timer ").Append(firstTimer.ToString(inv))
            .Append(" to ").Append((lastTimer + 1).ToString(inv))
            .Append(": timer ticks ").Append(timerTicks.ToString(inv))
            .Append(", ").Append(TimingClock.WholeMs(timerMs))
            .Append(" ms; world ").Append(TimingClock.WholeMs(world.ms))
            .Append(" ms, ticks ").Append(world.ticks.ToString(inv)).Append("; ");

        var inMaps = 0.0;
        var listed = 0;
        var moreCount = 0;
        var moreMs = 0.0;
        foreach (var kv in maps)
        {
            var p = kv.Value;
            inMaps += p.ms;
            if (listed < MaxMapsListed)
            {
                listed++;
                sb.Append("map ").Append(kv.Key.ToString(inv)).Append(' ').Append(TimingClock.WholeMs(p.ms))
                    .Append(" ms, ticks ").Append(p.ticks.ToString(inv))
                    .Append(", viewed ticks ").Append(p.viewed.ToString(inv))
                    .Append(", path wait ").Append(TimingClock.WholeMs(p.pathWaitMs))
                    .Append(" ms, tick lists ").Append(TimingClock.WholeMs(p.tickListsMs)).Append(" ms; ");
            }
            else
            {
                moreCount++;
                moreMs += p.ms;
            }
        }

        if (maps.Count == 0) sb.Append("no map; ");
        if (moreCount > 0)
            sb.Append(moreCount.ToString(inv)).Append(" more maps ").Append(TimingClock.WholeMs(moreMs)).Append(" ms; ");

        var other = Math.Max(0, timerMs - world.ms - inMaps);
        sb.Append("other ").Append(TimingClock.WholeMs(other)).Append(" ms.");

        Reset();
        return sb.ToString();
    }

    public void Reset()
    {
        open = false;
        hasTimer = false;
        firstTimer = lastTimer = timerTicks = 0;
        timerMs = 0;
        world.ms = 0;
        world.ticks = 0;
        maps.Clear();
    }
}

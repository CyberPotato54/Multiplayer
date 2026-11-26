using System.Globalization;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// <summary>One stretch in which a player played in one server epoch, in server ticks: From is the timer of its
/// playing event, To the server clock when it stopped playing.</summary>
public sealed record PlaySpan(string Player, int Epoch, int From, int To);

/// <summary>Collects the play spans of a run. The rig calls Observe for every role after each read pass and whenever
/// it sets Plays to false for the server restart, then Close once at the end.</summary>
public sealed class PlaySpans
{
    private readonly Dictionary<string, (int Epoch, int From)> open = new();
    private readonly List<PlaySpan> spans = new();

    public IReadOnlyList<PlaySpan> Spans => spans;

    public void Observe(string player, bool plays, int epoch, int playTimer, int clock)
    {
        if (open.TryGetValue(player, out var cur) && (!plays || cur.Epoch != epoch))
        {
            spans.Add(new PlaySpan(player, cur.Epoch, cur.From, Math.Max(clock, cur.From)));
            open.Remove(player);
        }

        if (plays && !open.ContainsKey(player))
            open[player] = (epoch, playTimer);
    }

    /// <summary>Ends every open span at the clock and returns all spans.</summary>
    public IReadOnlyList<PlaySpan> Close(int clock)
    {
        foreach (var (player, cur) in open)
            spans.Add(new PlaySpan(player, cur.Epoch, cur.From, Math.Max(clock, cur.From)));
        open.Clear();
        return spans.ToList();
    }
}

/// <summary>The end rules for a stretch in which exactly one role plays (solo sessions, Task 8).</summary>
public static class SoloProgress
{
    private static bool Alone(string role, IReadOnlyCollection<string> playing) =>
        playing.Count == 1 && playing.Contains(role);

    /// <summary>Rule 5b: one of the lone role's own maps shows the same ticks in "maps" readings spanning at least
    /// <paramref name="paused"/> of wall time since <paramref name="playStart"/>, and the role's plan does not end its
    /// speed steps for that map at 0. The events' Utc stamps and <paramref name="playStart"/> must share one clock.
    /// Null when the stretch is not solo or nothing stands.</summary>
    public static string? Stood(string role, IReadOnlyCollection<string> playing, IReadOnlyList<HarnessEvent> events,
        Plan? plan, IReadOnlyList<int> ownMaps, DateTime playStart, TimeSpan paused)
    {
        if (!Alone(role, playing))
            return null;

        var readings = new List<(DateTime Utc, int Timer, IReadOnlyList<MapReading> Maps)>();
        foreach (var e in events)
            if (e.Utc >= playStart && MapsLine.TryParse(e, out var timer, out var maps))
                readings.Add((e.Utc, timer, maps));
        if (readings.Count < 2)
            return null;

        foreach (var id in ownMaps)
        {
            if (HeldByPlan(plan, id))
                continue;
            var run = new List<(DateTime Utc, int Timer, int Ticks)>();
            for (var i = readings.Count - 1; i >= 0; i--)
            {
                var m = readings[i].Maps.FirstOrDefault(x => x.MapId == id);
                if (m == null)
                    break;
                if (run.Count > 0 && m.Ticks != run[0].Ticks)
                    break;
                run.Add((readings[i].Utc, readings[i].Timer, m.Ticks));
            }

            if (run.Count < 2)
                continue;
            var first = run[^1];
            if (run[0].Utc - first.Utc >= paused)
                return $"{role}'s map {id.ToString(CultureInfo.InvariantCulture)} stood still from timer " +
                       $"{first.Timer.ToString(CultureInfo.InvariantCulture)} while {role} played alone";
        }

        return null;
    }

    /// <summary>Rule 4c: the server clock stood at <paramref name="clockValue"/> from the later of
    /// <paramref name="clockSince"/> and <paramref name="playStart"/> for <paramref name="hang"/> while the one role
    /// played alone. The clock advances whatever the map speeds, so a standing clock with one player in means it is
    /// held.</summary>
    public static string? ClockStood(string role, IReadOnlyCollection<string> playing, DateTime playStart,
        bool clockSeen, DateTime clockSince, int clockValue, DateTime now, TimeSpan hang)
    {
        if (!Alone(role, playing) || !clockSeen)
            return null;
        var since = clockSince > playStart ? clockSince : playStart;
        return now - since >= hang
            ? $"the server clock stood at {clockValue.ToString(CultureInfo.InvariantCulture)} for " +
              $"{((int)hang.TotalSeconds).ToString(CultureInfo.InvariantCulture)} s while {role} played alone"
            : null;
    }

    /// <summary>True when the plan's last speed step that applies to the map sets speed 0. A step without a map
    /// argument and a step naming "colony" apply to every map.</summary>
    private static bool HeldByPlan(Plan? plan, int mapId)
    {
        if (plan == null)
            return false;
        var held = false;
        foreach (var step in plan.Steps)
        {
            if (step.Verb != "speed" || step.Args.Count == 0)
                continue;
            if (step.Args.Count > 1 && step.Args[1] != "colony"
                && !(int.TryParse(step.Args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
                     && id == mapId))
                continue;
            held = step.Args[0] == "0";
        }

        return held;
    }
}

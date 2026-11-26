using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// Tracks the stops of the server's lockstep clock and writes the lines L501 and L502. A stop is logged once it has
/// lasted <see cref="DefaultMinLoggedMs"/>.
/// </summary>
public sealed class ClockStopLog
{
    public const long DefaultMinLoggedMs = 1000;
    public const int MaxNamesListed = 16;

    private readonly long minLoggedMs;
    private bool open;
    private bool logged;
    private int startTick;
    private long startMs;
    private bool joinPointSeen;
    private readonly List<string> names = [];
    private readonly HashSet<string> nameSet = [];

    public ClockStopLog(long minLoggedMs = DefaultMinLoggedMs)
    {
        this.minLoggedMs = minLoggedMs;
    }

    /// <summary>True while a stop is being tracked.</summary>
    public bool Open => open;

    /// <summary>
    /// One call per attempt to advance the clock. Returns the line L501 or L502 when one is due, else null.
    /// </summary>
    public string? Observe(bool advanced, bool anyPlaying, IReadOnlyList<string> behind, bool frozen,
        bool joinPointInProgress, int tick, long nowMs)
    {
        if (!anyPlaying)
        {
            // Nobody plays, so nobody feels the stop. A logged stop ends with the second form of L502.
            var ended = open && logged
                ? $"Clock stop ended at tick {tick} after {Elapsed(nowMs)} ms: no player is playing ({Tail()})."
                : null;
            Clear();
            return ended;
        }

        if (advanced)
        {
            var ran = open && logged
                ? $"Clock ran again at tick {tick} after {Elapsed(nowMs)} ms ({Tail()})."
                : null;
            Clear();
            return ran;
        }

        if (!open)
        {
            open = true;
            startTick = tick;
            startMs = nowMs;
        }

        foreach (var name in behind)
            if (nameSet.Add(name))
                names.Add(name);
        if (joinPointInProgress)
            joinPointSeen = true;

        if (logged || nowMs - startMs < minLoggedMs)
            return null;

        logged = true;
        string cause;
        if (behind.Count > 0)
            cause = "waiting for " + Join(behind);
        else if (frozen)
            cause = "the server is frozen";
        else
            cause = "no player is within 40 ticks";
        return $"Clock stopped at tick {startTick}: {cause}{(joinPointInProgress ? "; a join point is in progress" : "")}.";
    }

    private string Elapsed(long nowMs) => (nowMs - startMs).ToString(CultureInfo.InvariantCulture);

    private string Tail() =>
        $"waited for {(names.Count == 0 ? "nobody" : Join(names))}; join point {(joinPointSeen ? "yes" : "no")}";

    private static string Join(IReadOnlyList<string> list)
    {
        var shown = list.Count <= MaxNamesListed ? list.Count : MaxNamesListed;
        var text = string.Join(", ", list.Take(shown));
        return list.Count > shown ? $"{text} and {list.Count - shown} more" : text;
    }

    private void Clear()
    {
        open = false;
        logged = false;
        joinPointSeen = false;
        names.Clear();
        nameSet.Clear();
    }
}

using System;
using System.Collections.Generic;

namespace Multiplayer.Common.Social;

public enum ReportVerdict
{
    /// <summary>Dropped without a trace: the key was seen before, or a typed call hit a limit.</summary>
    Duplicate,

    /// <summary>A new key: it counts for the chronicle, but is not announced (a limit, or a death).</summary>
    Counted,

    /// <summary>Announce it to the friends. A keyed report is counted too.</summary>
    Announce
}

/// <summary>One colony's counters for the chronicle week.</summary>
public sealed class ColonyWeek
{
    public int Threats { get; internal set; }
    public int Fallen { get; internal set; }

    /// <summary>Threats by <see cref="ColonyReportKind"/>, indexed by its value; the death slot stays 0.</summary>
    public int[] ByKind { get; } = new int[ColonyReportKinds.Count];
}

/// <summary>What <see cref="ReportGate.TakeWeek"/> hands over: the counters of every colony that reported.</summary>
public sealed class WeekCounters
{
    public IReadOnlyDictionary<int, ColonyWeek> Colonies { get; }

    internal WeekCounters(Dictionary<int, ColonyWeek> colonies) => Colonies = colonies;

    public int Threats(int colonyId) => Colonies.TryGetValue(colonyId, out var c) ? c.Threats : 0;
    public int Fallen(int colonyId) => Colonies.TryGetValue(colonyId, out var c) ? c.Fallen : 0;
}

/// <summary>
/// Decides what the server does with a report from a colony's machine. Every machine of a colony runs the same
/// incident and sends the same line, so a key (colony, kind, map tick) seen before is a duplicate. A new key counts for
/// the chronicle and is announced only inside three limits: one announced call per colony per 300 s, three per colony
/// per hour and eight per world per hour, and a colony adds at most 20 new keys an hour. A typed call has no key; it follows the same limits and is never counted.
/// The colony id is the sender's own faction id, never a number the sender wrote. The clock is whole seconds counted by
/// the server's second handler. Pure: no I/O, no thread of its own.
/// </summary>
public sealed class ReportGate
{
    public const int ColonyGapSeconds = 300, HourSeconds = 3600, ColonyPerHour = 3, WorldPerHour = 8, KeysPerColony = 200, NewKeysPerHour = 20;

    private readonly Func<long> seconds;
    private readonly Dictionary<int, ColonyState> colonies = new();
    private readonly Queue<long> world = new();
    private Dictionary<int, ColonyWeek> week = new();

    public ReportGate(Func<long> seconds) => this.seconds = seconds;

    private sealed class ColonyState
    {
        public readonly HashSet<(ColonyReportKind Kind, int Tick)> Keys = new();
        public readonly Queue<(ColonyReportKind Kind, int Tick)> Order = new();
        public readonly Queue<long> Announced = new();
        public readonly Queue<long> NewKeys = new();
        public long LastAnnounced = long.MinValue / 2;
    }

    public ReportVerdict Report(int colonyId, ColonyReportKind kind, int? tick)
    {
        var now = seconds();
        if (!colonies.TryGetValue(colonyId, out var state)) colonies[colonyId] = state = new ColonyState();

        if (tick != null)
        {
            var key = (kind, tick.Value);
            if (state.Keys.Contains(key)) return ReportVerdict.Duplicate;

            // A colony may add only so many new keys an hour, so one player cannot inflate the weekly counters or push
            // the genuine keys out of the set. A key over the limit is dropped without a trace.
            while (state.NewKeys.Count > 0 && now - state.NewKeys.Peek() >= HourSeconds) state.NewKeys.Dequeue();
            if (state.NewKeys.Count >= NewKeysPerHour) return ReportVerdict.Duplicate;
            state.NewKeys.Enqueue(now);
            state.Keys.Add(key);
            state.Order.Enqueue(key);
            while (state.Order.Count > KeysPerColony) state.Keys.Remove(state.Order.Dequeue());
            Count(colonyId, kind);
        }

        if (kind == ColonyReportKind.Death) return ReportVerdict.Counted;

        if (!MayAnnounce(state, now)) return tick != null ? ReportVerdict.Counted : ReportVerdict.Duplicate;

        state.LastAnnounced = now;
        state.Announced.Enqueue(now);
        world.Enqueue(now);
        return ReportVerdict.Announce;
    }

    private bool MayAnnounce(ColonyState state, long now)
    {
        while (state.Announced.Count > 0 && now - state.Announced.Peek() >= HourSeconds) state.Announced.Dequeue();
        while (world.Count > 0 && now - world.Peek() >= HourSeconds) world.Dequeue();
        return now - state.LastAnnounced >= ColonyGapSeconds
               && state.Announced.Count < ColonyPerHour
               && world.Count < WorldPerHour;
    }

    private void Count(int colonyId, ColonyReportKind kind)
    {
        if (!week.TryGetValue(colonyId, out var counters)) week[colonyId] = counters = new ColonyWeek();
        if (kind == ColonyReportKind.Death)
        {
            counters.Fallen++;
            return;
        }

        counters.Threats++;
        counters.ByKind[(int)kind]++;
    }

    /// <summary>Hands over the weekly counters and starts a new week. The key sets and the limits are kept.</summary>
    public WeekCounters TakeWeek()
    {
        var taken = new WeekCounters(week);
        week = new Dictionary<int, ColonyWeek>();
        return taken;
    }
}

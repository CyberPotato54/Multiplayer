using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// One run of comparisons of a player against one reference. ClosedBy is "open" while the run goes on, then "forget"
/// (the player left or rejoined) or "reference" (the reference changed).
/// </summary>
public readonly record struct SyncSegment(string Reference, int FirstTick, int LastTick, int Expected,
    int Compared, int Dropped, string ClosedBy);

/// <summary>
/// Desync check counters of one player name. Ticks with no value are -1. DivergedTick is the tick of the first
/// mismatch of the latest divergence: it stays after the flag clears (a clean window after a rejoin or a reference change), so a reader can
/// still tell that the player once diverged.
/// </summary>
public readonly record struct SyncStats(string Player, bool IsReference, int Expected, int Compared,
    int Dropped, int LastComparedTick, bool Diverged, int DivergedTick, string? Mismatch,
    IReadOnlyList<SyncSegment> Segments);

/// <summary>
/// Desync check counters per player name, kept apart from the player objects so they survive rejoins and reference
/// changes. Bounded: at most <see cref="MaxNames"/> names and <see cref="MaxSegmentsPerName"/> segments per name.
/// All calls come from the server thread.
/// </summary>
internal sealed class SyncStatsBook(Func<string, bool> isConnected)
{
    public const int MaxNames = 64;
    public const int MaxSegmentsPerName = 32;

    private sealed class Segment
    {
        public string Reference = "";
        public int FirstTick, LastTick, Expected, Compared, Dropped;
        public string ClosedBy = "open";

        public SyncSegment ToValue() => new(Reference, FirstTick, LastTick, Expected, Compared, Dropped, ClosedBy);
    }

    private sealed class Entry(long order)
    {
        public readonly long Order = order;
        public int Expected, Compared, Dropped;
        public int LastComparedTick = -1;
        public bool Diverged;
        // Set when the segment that held the divergence closes; the first clean window after it clears Diverged.
        public bool AwaitingClean;
        public int DivergedTick = -1;
        public string? Mismatch;
        public readonly List<Segment> Segments = new();

        public Segment? Open => Segments.Count > 0 && Segments[^1].ClosedBy == "open" ? Segments[^1] : null;
    }

    private readonly Dictionary<string, Entry> entries = new();
    private long nextOrder;

    private Entry EntryOf(string player)
    {
        if (entries.TryGetValue(player, out var entry)) return entry;

        if (entries.Count >= MaxNames)
        {
            var oldest = entries.OrderBy(kv => kv.Value.Order).ToList();
            var victim = oldest.FirstOrDefault(kv => !isConnected(kv.Key));
            entries.Remove(victim.Key ?? oldest[0].Key);
        }

        return entries[player] = new Entry(nextOrder++);
    }

    private static Segment OpenSegment(Entry entry, string reference, int tick)
    {
        var open = entry.Open;
        if (open != null) return open;

        open = new Segment { Reference = reference, FirstTick = tick, LastTick = tick };
        entry.Segments.Add(open);
        if (entry.Segments.Count > MaxSegmentsPerName)
            entry.Segments.RemoveAt(0);
        return open;
    }

    // A player that never finished logging in has no name and nothing to count.
    private static bool Unnamed(string? player) => string.IsNullOrEmpty(player);

    public void Expected(string player, string reference, int tick)
    {
        if (Unnamed(player)) return;
        var entry = EntryOf(player);
        var segment = OpenSegment(entry, reference, tick);
        segment.LastTick = tick;
        segment.Expected++;
        entry.Expected++;
    }

    public void Compared(string player, string reference, int tick, string? mismatch)
    {
        if (Unnamed(player)) return;
        var entry = EntryOf(player);
        var segment = OpenSegment(entry, reference, tick);
        segment.LastTick = tick;
        segment.Compared++;
        entry.Compared++;
        entry.LastComparedTick = tick;

        // A mismatch after the segment of the old divergence closed is a new divergence, so it takes the new tick.
        if (mismatch != null && (!entry.Diverged || entry.AwaitingClean))
        {
            entry.Diverged = true;
            entry.AwaitingClean = false;
            entry.DivergedTick = tick;
            entry.Mismatch = mismatch;
        }
        else if (mismatch == null && entry.Diverged && entry.AwaitingClean)
        {
            entry.Diverged = false;
            entry.AwaitingClean = false;
            entry.Mismatch = null;
        }
    }

    public void Dropped(string player, int count)
    {
        if (Unnamed(player)) return;
        var entry = EntryOf(player);
        entry.Dropped += count;
        if (entry.Open is { } open) open.Dropped += count;
    }

    public void Close(string player, string closedBy)
    {
        if (Unnamed(player) || !entries.TryGetValue(player, out var entry) || entry.Open is not { } open) return;
        open.ClosedBy = closedBy;
        if (entry.Diverged) entry.AwaitingClean = true;
    }

    public void CloseAll(string closedBy)
    {
        foreach (var entry in entries.Values)
            if (entry.Open is { } open)
            {
                open.ClosedBy = closedBy;
                if (entry.Diverged) entry.AwaitingClean = true;
            }
    }

    public IReadOnlyList<SyncStats> Stats(string? referenceName)
    {
        var list = entries
            .Select(kv => new SyncStats(kv.Key, kv.Key == referenceName, kv.Value.Expected, kv.Value.Compared,
                kv.Value.Dropped, kv.Value.LastComparedTick, kv.Value.Diverged, kv.Value.DivergedTick,
                kv.Value.Mismatch, kv.Value.Segments.Select(s => s.ToValue()).ToArray()))
            .ToList();

        if (referenceName != null && !entries.ContainsKey(referenceName))
            list.Add(new SyncStats(referenceName, true, 0, 0, 0, -1, false, -1, null, Array.Empty<SyncSegment>()));

        return list.OrderBy(s => s.Player, StringComparer.Ordinal).ToList();
    }
}

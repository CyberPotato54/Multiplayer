using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

public enum IncidentStage { Queued, Tried, Executed }

public enum IncidentTargetKind { Map, Caravan, World, None }

public enum OwnerRelation { Own, OtherPlayer, Spectator, NoOwner }

public enum IncidentContext { Tick, Command, Other }

public readonly record struct IncidentKey(
    IncidentStage Stage, string Def, IncidentTargetKind Target, OwnerRelation Relation, IncidentContext Context);

public sealed class IncidentRow
{
    public IncidentKey Key { get; }
    public int Count { get; internal set; }
    public int FirstTimerTick { get; }
    public string? OwnerName { get; }
    public string? ContextName { get; }

    internal IncidentRow(IncidentKey key, int firstTimerTick, string? ownerName, string? contextName)
    {
        Key = key;
        Count = 1;
        FirstTimerTick = firstTimerTick;
        OwnerName = ownerName;
        ContextName = contextName;
    }
}

public sealed class StorytellerTickRow
{
    public int MapId { get; }
    public int FactionId { get; }
    public string? FactionName { get; }
    public int Count { get; internal set; }
    public int FirstTimerTick { get; }

    internal StorytellerTickRow(int mapId, int factionId, string? factionName, int firstTimerTick)
    {
        MapId = mapId;
        FactionId = factionId;
        FactionName = factionName;
        Count = 1;
        FirstTimerTick = firstTimerTick;
    }
}

/// <summary>
/// A local count of the incidents a client saw, keyed by stage, def, target, owner relation and context. It is
/// read-only diagnostics: nothing here is saved, sent or read by the simulation.
/// </summary>
public sealed class IncidentTally
{
    public const int MaxRows = 200;
    public const int MaxStorytellerRows = 128;
    public const int WorldTickable = -1;
    public const int OtherTickable = -2;
    public const string Nobody = "nobody";
    public const string UnnamedFaction = "an unnamed faction";

    private readonly Dictionary<IncidentKey, IncidentRow> rows = new();
    private readonly Dictionary<(int MapId, int FactionId), StorytellerTickRow> storytellerRows = new();
    private bool fullNoticeGiven;

    public int DroppedCount { get; private set; }

    public IReadOnlyList<IncidentRow> Rows => rows.Values
        .OrderBy(r => r.Key.Stage)
        .ThenBy(r => r.Key.Def, StringComparer.Ordinal)
        .ThenBy(r => r.Key.Target)
        .ThenBy(r => r.Key.Relation)
        .ThenBy(r => r.Key.Context)
        .ToList();

    public IReadOnlyList<StorytellerTickRow> StorytellerRows => storytellerRows.Values
        .OrderBy(r => r.MapId)
        .ThenBy(r => r.FactionId)
        .ToList();

    public static OwnerRelation RelationOf(int? ownerId, int contextId, int spectatorId)
    {
        if (ownerId == null) return OwnerRelation.NoOwner;
        if (contextId == spectatorId) return OwnerRelation.Spectator;
        return ownerId == contextId ? OwnerRelation.Own : OwnerRelation.OtherPlayer;
    }

    public static IncidentContext KindOf(bool executingCmds, bool ticking)
    {
        if (executingCmds) return IncidentContext.Command;
        return ticking ? IncidentContext.Tick : IncidentContext.Other;
    }

    public static int TickableOf(int? tickingMapId, bool tickingWorld)
    {
        if (tickingMapId != null) return tickingMapId.Value;
        return tickingWorld ? WorldTickable : OtherTickable;
    }

    public static string LogLine(IncidentKey key, string? ownerName, string? contextName)
    {
        var owner = ownerName ?? Nobody;
        var where = key.Target switch
        {
            IncidentTargetKind.Map => $"on a map of {owner}",
            IncidentTargetKind.Caravan => $"on a caravan of {owner}",
            IncidentTargetKind.World => "on the world",
            _ => "with no target",
        };
        var verb = key.Stage switch
        {
            IncidentStage.Queued => "queued",
            IncidentStage.Tried => "tried",
            _ => "ran",
        };
        var kind = key.Context switch
        {
            IncidentContext.Tick => "tick",
            IncidentContext.Command => "command",
            _ => "other",
        };
        return $"Incident {key.Def} {where} {verb} as {contextName ?? UnnamedFaction} ({kind}).";
    }

    /// <summary>Counts one incident. Returns a log line the first time a key is seen, else null.</summary>
    public string? Count(IncidentKey key, string? ownerName, string? contextName, int timerTick)
    {
        if (rows.TryGetValue(key, out var row))
        {
            row.Count++;
            return null;
        }

        if (rows.Count >= MaxRows)
        {
            DroppedCount++;
            if (fullNoticeGiven) return null;
            fullNoticeGiven = true;
            return $"Incident tally is full ({MaxRows.ToString(CultureInfo.InvariantCulture)} rows). " +
                   "New kinds of incidents are no longer listed.";
        }

        rows[key] = new IncidentRow(key, timerTick, ownerName, contextName);
        return LogLine(key, ownerName, contextName);
    }

    /// <summary>Counts one storyteller tick. Returns a log line the first time a pair is seen, else null.</summary>
    public string? CountStorytellerTick(int mapId, int factionId, string? factionName, int timerTick)
    {
        var key = (mapId, factionId);
        if (storytellerRows.TryGetValue(key, out var row))
        {
            row.Count++;
            return null;
        }

        if (storytellerRows.Count >= MaxStorytellerRows) return null;

        storytellerRows[key] = new StorytellerTickRow(mapId, factionId, factionName, timerTick);
        return $"Storyteller of {factionName ?? UnnamedFaction} ticked {TickableLabel(mapId, true)}.";
    }

    public void Clear()
    {
        rows.Clear();
        storytellerRows.Clear();
        DroppedCount = 0;
        fullNoticeGiven = false;
    }

    public string Format()
    {
        var lines = new List<string>
        {
            "stage\tdef\ttarget\trelation\tcontext\tcount\tfirstTick\towner\tcontextFaction",
        };
        foreach (var r in Rows)
            lines.Add(string.Join("\t", r.Key.Stage, r.Key.Def, r.Key.Target, r.Key.Relation, r.Key.Context,
                r.Count.ToString(CultureInfo.InvariantCulture), r.FirstTimerTick.ToString(CultureInfo.InvariantCulture),
                r.OwnerName ?? Nobody, r.ContextName ?? UnnamedFaction));

        lines.Add("dropped\t" + DroppedCount.ToString(CultureInfo.InvariantCulture));
        lines.Add("tickable\tfaction\tcount\tfirstTick");
        foreach (var r in StorytellerRows)
            lines.Add(string.Join("\t", TickableLabel(r.MapId, false), r.FactionName ?? UnnamedFaction,
                r.Count.ToString(CultureInfo.InvariantCulture), r.FirstTimerTick.ToString(CultureInfo.InvariantCulture)));

        return string.Join("\n", lines);
    }

    // With sentence = true the label reads "on map 3", "on the world" or "elsewhere".
    private static string TickableLabel(int mapId, bool sentence)
    {
        if (mapId == WorldTickable) return sentence ? "on the world" : "world";
        if (mapId == OtherTickable) return "elsewhere";
        var id = mapId.ToString(CultureInfo.InvariantCulture);
        return sentence ? $"on map {id}" : $"map {id}";
    }
}

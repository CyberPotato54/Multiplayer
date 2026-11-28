using System.Collections.Generic;

namespace Multiplayer.Common;

/// <summary>
/// When a queued incident whose target is a map may run, and on which clock its fire tick counts (the o1 J-report,
/// section 4). Each map and the world have their own clock and random stream. Every faction's storyteller ticks in
/// every map's tick and in the world's, and the game's queue fires an entry in the first tick whose clock is past the
/// fire tick. An entry for map 1 could therefore run in map 0's tick, on map 0's clock and stream. An entry for a map
/// is now looked at only in that map's own tick. Entries for the world, a caravan or no target are looked at in every
/// tick, as before. Both answers read only synced state, so every client decides the same at the same tick.
/// </summary>
public static class QueuedIncidentTurn
{
    /// <summary>Whether the queue looks at the entry in this tick.</summary>
    /// <param name="targetMapId">The uniqueID of the entry's target map, or null when the target is not a map.</param>
    /// <param name="tickingMapId">The uniqueID of the map in whose context the tick runs, or null.</param>
    /// <param name="tickingWorld">Whether the world's tick runs. A map context inside it is not that map's tick.</param>
    public static bool MayConsider(int? targetMapId, int? tickingMapId, bool tickingWorld) =>
        targetMapId == null || !tickingWorld && tickingMapId == targetMapId;

    /// <summary>
    /// The fire tick moved onto the target map's clock. Every caller of IncidentQueue.Add computes the fire tick as the
    /// TicksGame of the moment plus a delay, so the delay is kept and counted on the clock of the map that runs it.
    /// Queued inside the target map's own context, the two clocks are the same and nothing moves.
    /// </summary>
    public static int OnTargetClock(int fireTick, int queueClock, int targetClock) =>
        unchecked(fireTick - queueClock + targetClock);

    /// <summary>
    /// N5: the faction whose queue takes an entry, or null to keep it where it was queued. GameComponent_Anomaly queues
    /// its world events (harbinger trees, void curiosity, the monolith level's incidents) in the world's tick, which
    /// runs under the spectator, so they land in the spectator's queue. That queue never runs, so in a multifaction
    /// game they never happened. The target is already the chosen colony's map (the harbinger picker, the monolith's
    /// map), so the entry moves to the queue of that map's owner. Only an entry of the spectator's queue moves, and
    /// only when the map has an owner other than the spectator. Every other entry stays where the game put it. The
    /// rule holds for any def: an add made under the spectator for Find.AnyPlayerHomeMap, which under the spectator is
    /// the first colony map in Find.Maps, lands on that first colony.
    /// </summary>
    /// <param name="queueFactionId">The faction whose queue the entry was added to.</param>
    /// <param name="spectatorFactionId">The spectator faction's id, or null outside a multifaction game.</param>
    /// <param name="targetOwnerId">The routing owner of the target map, or null when no real player owns it.</param>
    public static int? RouteTo(int queueFactionId, int? spectatorFactionId, int? targetOwnerId) =>
        spectatorFactionId != null && queueFactionId == spectatorFactionId && targetOwnerId != null &&
        targetOwnerId != queueFactionId
            ? targetOwnerId
            : null;

    /// <summary>
    /// N4: the world's checks that may pile up for one map. GameComponent_Anomaly queues a harbinger tree check every 6
    /// to 18 hours of the world's clock, whatever the map does, and a held or paused map runs none of them, so they
    /// fired together at its first tick after the hold. Other incidents keep every entry, as in the game.
    /// </summary>
    public static readonly IReadOnlyList<string> PileUpDefs = new[] { "HarbingerTreeSpawn", "VoidCuriosity" };

    /// <summary>Whether entries of the def are deduplicated (<see cref="PileUpDefs"/>).</summary>
    public static bool MayPileUp(string? defName)
    {
        if (defName == null) return false;
        foreach (var name in PileUpDefs)
            if (name == defName)
                return true;
        return false;
    }

    /// <summary>
    /// N4: whether a new entry piles up on a waiting one of the same def for the same map. True when the waiting entry
    /// has not tried to fire and is due on the map's clock, and the new one is due too. A waiting entry that is not due
    /// yet, or one that tried and waits in its retry window, keeps the new entry.
    /// </summary>
    public static bool IsPileUp(int waitingFireTick, bool waitingTried, int newFireTick, int targetClock) =>
        !waitingTried && waitingFireTick <= targetClock && newFireTick <= targetClock;

    /// <summary>
    /// The colonies the harbinger picker takes in turn: one entry per faction, its lowest map id, in ascending faction
    /// id. The input order does not matter, so neither the faction data's nor the map list's order changes a pick.
    /// </summary>
    /// <param name="colonyMaps">Each eligible colony map as (owner faction id, map uniqueID).</param>
    public static List<(int FactionId, int MapId)> ColonyRoster(IEnumerable<(int FactionId, int MapId)> colonyMaps)
    {
        var lowest = new SortedDictionary<int, int>();
        foreach (var (factionId, mapId) in colonyMaps)
            if (!lowest.TryGetValue(factionId, out var known) || mapId < known)
                lowest[factionId] = mapId;

        var roster = new List<(int FactionId, int MapId)>();
        foreach (var pair in lowest)
            roster.Add((pair.Key, pair.Value));
        return roster;
    }

    /// <summary>
    /// The roster index the picker takes with the saved cursor, or -1 when there is no colony. The cursor is saved as
    /// the index after the last pick, so the next pick is the next colony; a roster that shrank wraps it.
    /// </summary>
    public static int NextColonyIndex(int cursor, int colonyCount)
    {
        if (colonyCount <= 0) return -1;
        var index = cursor % colonyCount;
        return index < 0 ? index + colonyCount : index;
    }
}

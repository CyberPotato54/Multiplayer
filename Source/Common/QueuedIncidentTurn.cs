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
}

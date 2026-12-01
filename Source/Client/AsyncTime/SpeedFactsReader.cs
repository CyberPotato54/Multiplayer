#nullable enable
using Multiplayer.Common.Social;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Presence;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.AsyncTime;

/// <summary>
/// Fills SpeedFacts for the speed tooltip and the indicator. Every limit is read from the functions that decide the speed:
/// AsyncTimeComp.PausedBySession and IsForcedNormal (the tests TickRateMultiplier and OwnRate call), the group rate, the hold
/// from HeldMaps, and the server and viewer timing from TickPatch. It reads and draws only; it writes no speed and
/// ticks nothing.
/// </summary>
public static class SpeedFactsReader
{
    /// <summary>The facts of the tickable the time controls show: the viewed map, or the world.</summary>
    public static SpeedFacts ReadViewed() => Read(TimeControlPatch.Tickable);

    public static SpeedFacts Read(ITickable tickable)
    {
        var viewerBehind = TickPatch.tickUntil - TickPatch.Timer;
        var players = Players();
        var serverTime = TickPatch.serverTimePerTick;

        if (tickable is not AsyncTimeComp comp)
        {
            var worldPause = tickable is AsyncWorldTimeComp worldComp && worldComp.PausedBySession();
            return new SpeedFacts(worldPause, false, false, null, serverTime, viewerBehind, players);
        }

        var map = comp.map;
        var sessionPause = comp.PausedBySession();
        var held = HeldMaps.IsHeld(map);

        var desired = comp.DesiredTimeSpeed;
        var forced = desired > TimeSpeed.Normal && comp.IsForcedNormal;
        var linked = LinkedCap(comp, desired);

        return new SpeedFacts(sessionPause, held, forced, linked, serverTime, viewerBehind, players);
    }

    // The name of the colony whose map holds this map's rate down, or null. The group rate is the lowest own rate of the
    // linked maps (TickRateMultiplier); it is below this map's own rate only when a linked map runs slower.
    private static string? LinkedCap(AsyncTimeComp comp, TimeSpeed desired)
    {
        if (desired == TimeSpeed.Paused) return null;
        if (Multiplayer.game?.gameComp?.asyncTime != true) return null;

        var own = comp.OwnRate(desired);
        if (comp.TickRateMultiplier(desired) >= own) return null;

        var group = Multiplayer.game?.worldComp?.visitLinks?.GroupOf(comp.map.uniqueID);
        if (group == null) return null;

        Map? slowest = null;
        var slowestRate = float.MaxValue;
        foreach (var id in group)
        {
            if (id == comp.map.uniqueID) continue;
            var other = Find.Maps.GetById(id);
            var rate = other?.AsyncTime()?.OwnRate(desired) ?? float.MaxValue;
            if (other != null && rate < slowestRate)
            {
                slowest = other;
                slowestRate = rate;
            }
        }

        if (slowest == null || slowestRate >= own) return null;
        return PlayerText.Show(slowest.ParentFaction?.Name) is { Length: > 0 } slowestName ? slowestName : slowest.Parent?.Label ?? slowest.uniqueID.ToString();
    }

    private static IReadOnlyList<SpeedPlayer> Players()
    {
        var session = Multiplayer.session;
        if (session == null) return new List<SpeedPlayer>();
        return session.players
            .Select(p => new SpeedPlayer(p.id, p.username, p.ticksBehind, p.frameTime, p.id == session.playerId))
            .ToList();
    }
}

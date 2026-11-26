#nullable enable
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client.Patches;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

public static class MapRouting
{
    /// <summary>
    /// The routing owner of a map (spec 3.2). It reads world state only and never the local player, the camera or
    /// <c>Faction.OfPlayer</c>.
    /// </summary>
    public static Faction? OwnerOf(Map? map)
    {
        if (map == null) return null;

        var chain = RoutingOwnerRule.SourceChain(map, m => m.PocketMapParent?.sourceMap);
        var facts = chain.Select(FactsOf).ToList();
        var realIds = PlayerFactions.AllReal().Select(f => f.loadID).ToList();

        var id = RoutingOwnerRule.OwnerOf(facts, realIds);
        return id == null ? null : Find.FactionManager.GetById(id.Value);
    }

    /// <summary>
    /// Whether the map is a colony of any player faction (<c>Map.IsPlayerHome</c> as the spectator patch answers it,
    /// without a local faction). The grav engine is asked only when the first two branches fail.
    /// </summary>
    public static bool IsColonyMap(Map? map) // map may be null
    {
        if (map == null) return false;
        return ColonyMapRule.IsColonyMap(MapFacts(map), () => GravshipUtility.PlayerHasGravEngine(map));
    }

    /// <summary>Whether the map is a home of the faction, by the parent's id. False for a null map or faction.</summary>
    public static bool IsHomeOf(Map? map, Faction? faction) // either may be null
    {
        if (map == null || faction == null) return false;
        return ColonyMapRule.IsHomeOf(MapFacts(map), faction.loadID);
    }

    private static ColonyMapFacts MapFacts(Map m)
    {
        var parent = m.info?.parent;
        var faction = parent?.Faction;
        return new ColonyMapFacts(faction?.loadID, faction?.IsPlayer == true, parent?.def.canBePlayerHome == true,
            m.wasSpawnedViaGravShipLanding);
    }

    private static MapOwnerFacts FactsOf(Map m)
    {
        var colonistFactions = new HashSet<int>();
        foreach (var p in m.mapPawns.AllPawnsSpawned)
            if (ValidatePawnPatch.IsFreeNonSlaveColonistAnyFaction(p))
                colonistFactions.Add(p.Faction.loadID);

        return new MapOwnerFacts(m.ParentFaction?.loadID, colonistFactions);
    }
}

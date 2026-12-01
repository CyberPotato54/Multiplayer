#nullable enable
using Multiplayer.Client.Factions;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Persistent;

/// <summary>
/// v0.1.2: whether a faction is on a map, in the sense the interface uses for the actions it offers there: the map's
/// routing owner is the faction, or the faction has a free colonist spawned on it. Caravan forming (a colony map, the
/// reform gizmo of a visiting caravan) and the loading of a pod or shuttle that has no faction both use it. It reads
/// synced state only, so every client answers the same.
/// </summary>
public static class FactionOnMap
{
    public static bool IsOn(Faction? faction, Map? map)
    {
        if (faction == null || map == null) return false;
        return MapRouting.OwnerOf(map) == faction || HasColonistsOn(faction, map);
    }

    private static bool HasColonistsOn(Faction faction, Map map)
    {
        var pawns = map.mapPawns.SpawnedPawnsInFaction(faction);
        for (var i = 0; i < pawns.Count; i++)
            if (pawns[i].IsFreeColonist)
                return true;

        return false;
    }
}

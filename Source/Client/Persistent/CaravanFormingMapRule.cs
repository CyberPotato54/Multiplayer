#nullable enable
using RimWorld;
using Verse;

namespace Multiplayer.Client.Persistent;

/// <summary>
/// v0.1.2: the maps a faction may open a caravan forming session on. The interface offers a faction the forming dialog
/// for its own colony map (the settlement gizmo and the hitching spot, WorldGizmoUtility.GetFormCaravanAction and
/// CompHitchingSpot.CompGetGizmosExtra) and for a map where it has free colonists spawned, which is the reform gizmo of
/// FormCaravanComp (FreeColonistsSpawnedCount != 0) and the map parent gizmo (ColonistCount > 0), for example a visiting
/// caravan on another colony's map. The rule reads the map's routing owner and the spawned pawns of the faction, which
/// are synced state, so every client answers the same.
/// </summary>
public static class CaravanFormingMapRule
{
    /// <summary>Whether <paramref name="faction"/> may open a forming session on <paramref name="map"/>. A refusal logs one warning.</summary>
    public static bool Allows(Faction? faction, Map? map)
    {
        if (faction == null || map == null)
        {
            Refuse(faction);
            return false;
        }

        // v0.1.2: in a single faction game there is one player faction and the interface offers forming for any map with
        // colonists (also unspawned ones), so the rule applies only in multifaction
        if (!SessionIssuer.Applies) return true;

        if (FactionOnMap.IsOn(faction, map))
            return true;

        Refuse(faction);
        return false;
    }

    private static void Refuse(Faction? faction) =>
        Log.Warning($"Caravan forming: refused a session for faction {faction?.loadID.ToString() ?? "none"} on a map it is not on.");
}

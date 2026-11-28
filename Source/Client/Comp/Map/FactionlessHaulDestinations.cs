using HarmonyLib;
using Multiplayer.Client.Factions;
using RimWorld;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// Multiplayer keeps one HaulDestinationManager per faction on a map (FactionMapData) and swaps it in with the faction
/// context. A building gets its own faction's push at SpawnSetup and DeSpawn (ThingMethodPatches), and
/// FactionContext.Push pushes nothing for no faction or a non-player faction. A ruin building therefore registers in
/// the faction data current at its spawn (at a load, the map's currentFactionId) and is removed in the faction data
/// current at its despawn (in a colony's map tick, the colony's faction). A building claimed while spawned
/// (Thing.SetFaction) is not registered again, so its despawn runs under its new faction's push. When the two lists
/// differ, vanilla logged "Removing haul destination that isn't registered" and the entry stayed in the first list
/// (R-MONO2, a ruin's sarcophagus on a colony map).
/// A Thing is removed only at its despawn (Thing.DeSpawn), so a removal the current list does not hold takes the
/// building out of every faction's list that holds it, in faction id order, each under that faction's context. A
/// zone, and a building that no list holds, keep vanilla's path and its error.
/// </summary>
[HarmonyPatch(typeof(HaulDestinationManager), nameof(HaulDestinationManager.RemoveHaulDestination))]
static class RemoveHaulDestinationFromItsList
{
    static bool Prefix(HaulDestinationManager __instance, IHaulDestination haulDestination)
    {
        if (Multiplayer.Client == null) return true;
        if (haulDestination is not Thing) return true;
        if (__instance.AllHaulDestinationsListForReading.Contains(haulDestination)) return true;

        var map = __instance.map;
        var factionData = map.MpComp()?.factionData;
        if (factionData == null) return true;

        var removed = false;
        foreach (var data in factionData)
        {
            var manager = data.Value.haulDestinationManager;
            if (manager == __instance || !manager.AllHaulDestinationsListForReading.Contains(haulDestination)) continue;

            map.PushFaction(Find.FactionManager.GetById(data.Key), force: true);
            try
            {
                manager.RemoveHaulDestination(haulDestination);
            }
            finally
            {
                map.PopFaction();
            }

            removed = true;
        }

        return !removed;
    }
}

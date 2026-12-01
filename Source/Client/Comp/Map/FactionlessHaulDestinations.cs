using System;
using HarmonyLib;
using Multiplayer.Client.Factions;
using RimWorld;
using Verse;

namespace Multiplayer.Client;

static class FactionlessHaulLists
{
    /// <summary>
    /// Removes an item from every other faction's manager that holds it, in faction id order, each under that faction's
    /// context. True when at least one removal ran.
    /// </summary>
    public static bool RemoveFromOtherLists(HaulDestinationManager current, Func<HaulDestinationManager, bool> holds,
        Action<HaulDestinationManager> remove)
    {
        var map = current.map;
        var factionData = map.MpComp()?.factionData;
        if (factionData == null) return false;

        var removed = false;
        foreach (var data in factionData)
        {
            var manager = data.Value.haulDestinationManager;
            if (manager == current || !holds(manager)) continue;

            map.PushFaction(Find.FactionManager.GetById(data.Key), force: true);
            try
            {
                remove(manager);
            }
            finally
            {
                map.PopFaction();
            }

            removed = true;
        }

        return removed;
    }
}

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

        return !FactionlessHaulLists.RemoveFromOtherLists(__instance,
            manager => manager.AllHaulDestinationsListForReading.Contains(haulDestination),
            manager => manager.RemoveHaulDestination(haulDestination));
    }
}

/// <summary>
/// The haul source list of a faction's manager has the same split as the destination list: a Thing is registered in the
/// manager current at its spawn and removed from the one current at its despawn (Thing.SpawnSetup and Thing.DeSpawn).
/// Only a bookcase or an outfit stand is an IHaulSource, and a faction-less one in a ruin is the case. A removal the
/// current list does not hold takes the Thing out of every faction's list that holds it. A source that no list holds
/// keeps vanilla's error.
/// </summary>
[HarmonyPatch(typeof(HaulDestinationManager), nameof(HaulDestinationManager.RemoveHaulSource))]
static class RemoveHaulSourceFromItsList
{
    static bool Prefix(HaulDestinationManager __instance, IHaulSource source)
    {
        if (Multiplayer.Client == null) return true;
        if (source is not Thing) return true;
        if (__instance.AllHaulSourcesListForReading.Contains(source)) return true;

        return !FactionlessHaulLists.RemoveFromOtherLists(__instance,
            manager => manager.AllHaulSourcesListForReading.Contains(source),
            manager => manager.RemoveHaulSource(source));
    }
}

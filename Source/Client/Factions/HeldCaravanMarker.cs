#nullable enable
using System;
using HarmonyLib;
using Multiplayer.Common.Multifaction;
using Multiplayer.Common.Social;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// What another colony sees on the world map for a held caravan or held pods in flight: the lock of a held settlement on
/// the object, with a tooltip, and one line in its inspect panel. The icon is placed from the object's draw position,
/// because the game's own expanded icon may not exist for a caravan. Interface only: it reads HeldCaravans.IsHeld and
/// the draw position, sends no command and writes no state. A throwing draw is logged once.
/// </summary>
[HarmonyPatch(typeof(ExpandableWorldObjectsUtility), nameof(ExpandableWorldObjectsUtility.ExpandableWorldObjectsOnGUI))]
static class HeldCaravanMarker
{
    private const int TipIdBase = 774247;
    private const float Size = 20f;

    static void Postfix()
    {
        if (Multiplayer.Client == null || Event.current.type != EventType.Repaint) return;

        try
        {
            foreach (var caravan in Find.WorldObjects.Caravans)
                MarkOne(caravan, pods: false);

            foreach (var pods in Find.WorldObjects.TravellingTransporters)
                MarkOne(pods, pods: true);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"The held lock on caravans failed: {e}", 774248);
        }
    }

    // The settlement's own lock is drawn on its icon; a caravan standing there steps aside so the two do not overlap.
    private static bool OnAHeldSettlement(WorldObject o)
    {
        foreach (var map in Find.Maps)
            if (map.Parent != null && map.Parent.Tile == o.Tile && HeldMaps.IsHeld(map))
                return true;

        return false;
    }

    private static void MarkOne(WorldObject o, bool pods)
    {
        if (!HeldCaravans.IsHeld(o) || o.HiddenBehindTerrainNow()) return;

        var at = GenWorldUI.WorldToUIPosition(o.DrawPos);
        var rect = new Rect(at.x - Size / 2f, at.y - Size / 2f, Size, Size);
        if (OnAHeldSettlement(o)) rect.x += Size;
        var colony = PlayerText.Show(o.Faction?.Name);
        HeldLockUi.Mark(rect, pods ? HeldCaravanTexts.MarkerPods(colony) : HeldCaravanTexts.Marker(colony),
            Gen.HashCombineInt(TipIdBase, o.ID));
    }
}

/// <summary>
/// One line in the inspect panel of a held caravan or held pods. Caravan.GetInspectString calls the base method and the
/// transporters do not override it, so one postfix on WorldObject.GetInspectString covers both, filtered by type.
/// </summary>
[HarmonyPatch(typeof(WorldObject), nameof(WorldObject.GetInspectString))]
static class HeldCaravanInspectLine
{
    static void Postfix(WorldObject __instance, ref string __result)
    {
        if (Multiplayer.Client == null) return;
        if (__instance is not (Caravan or TravellingTransporters)) return;

        try
        {
            if (!HeldCaravans.IsHeld(__instance)) return;

            var line = HeldCaravanTexts.InspectLine(PlayerText.Show(__instance.Faction?.Name));
            __result = string.IsNullOrEmpty(__result) ? line : line + "\n" + __result;
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"The held line of a caravan failed: {e}", 774249);
        }
    }
}

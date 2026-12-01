#nullable enable
using System;
using HarmonyLib;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// Q1 on the world map: after the game draws the expanded settlement icons, a held colony's icon gets the lock and the
/// tooltip. The game draws no text label for a settlement, so the icon carries the mark. Interface only: it reads
/// HeldMaps.IsHeld and the icon's screen rectangle.
/// </summary>
[HarmonyPatch(typeof(ExpandableWorldObjectsUtility), nameof(ExpandableWorldObjectsUtility.ExpandableWorldObjectsOnGUI))]
static class HeldWorldMarker
{
    static void Postfix()
    {
        if (Multiplayer.Client == null || Event.current.type != EventType.Repaint) return;

        try
        {
            foreach (var map in Find.Maps)
            {
                var parent = map.Parent;
                if (parent == null || !parent.def.expandingIcon || !HeldMaps.IsHeld(map)) continue;
                if (ExpandableWorldObjectsUtility.TransitionPct(parent) <= 0f || parent.HiddenBehindTerrainNow()) continue;

                HeldLockUi.Mark(ExpandableWorldObjectsUtility.ExpandedIconScreenRect(parent), map);
            }
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"The held lock on the world map failed: {e}", 774212);
        }
    }
}

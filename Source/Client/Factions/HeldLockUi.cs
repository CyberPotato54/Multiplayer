#nullable enable
using Multiplayer.Common.Social;
using System;
using Multiplayer.Common.Multifaction;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The lock of a held colony (Q1). Mark draws a small lock at the bottom right corner of rect and gives the rect the tooltip
/// of HeldTexts.Tip, when the map is held. It reads the saved hold record through HeldMaps.IsHeld and nothing else. It
/// sends no command and writes no saved state. A thrown draw is logged once so it cannot break the GUI.
/// </summary>
public static class HeldLockUi
{
    private const int TipIdBase = 774210;
    private static readonly Color Amber = new(1f, 0.75f, 0.2f);
    private static Texture2D? lockTex;
    private static bool lockTexLooked;

    // The game's own lock overlay (IdeoUIUtility.LockedTex). Null when the game lacks it; the box below stands in.
    private static Texture2D? LockTex
    {
        get
        {
            if (!lockTexLooked)
            {
                lockTexLooked = true;
                lockTex = ContentFinder<Texture2D>.Get("UI/Overlays/Locked", false);
            }

            return lockTex;
        }
    }

    public static void Mark(Rect rect, Map? map)
    {
        if (map == null || !HeldMaps.IsHeld(map)) return;

        Mark(rect, HeldTexts.Tip(PlayerText.Show(map.ParentFaction?.Name)), Gen.HashCombineInt(TipIdBase, map.uniqueID));
    }

    /// <summary>The same lock on a rectangle with a tooltip of the caller's. The caller has decided that the thing is held.</summary>
    public static void Mark(Rect rect, string tip, int tipId)
    {
        try
        {
            TooltipHandler.TipRegion(rect, new TipSignal(tip, tipId));
            if (Event.current.type != EventType.Repaint) return;

            var size = Mathf.Min(16f, rect.height);
            var at = new Rect(rect.xMax - size, rect.yMax - size, size, size);
            var old = GUI.color;
            GUI.color = Color.white;
            if (LockTex != null)
                GUI.DrawTexture(at, LockTex);
            else
                Widgets.DrawBoxSolid(at.ContractedBy(3f), Amber);
            GUI.color = old;
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"The held lock failed: {e}", 774211);
        }
    }
}

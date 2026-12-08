#nullable enable
using System.Collections.Generic;
using HarmonyLib;
using Multiplayer.Common.Multifaction;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The Options menu's "Change storyteller" page. In a game with colonies its vanilla body would edit the viewer's live storyteller
/// (and only a host's edit was ever sent); here it opens the colony difficulty window once and draws a short pointer instead. In
/// any other game the vanilla page runs as before (single player, and a game without colonies with today's host-only watch).
/// </summary>
[HarmonyPatch(typeof(Page_SelectStorytellerInGame), nameof(Page_SelectStorytellerInGame.DoWindowContents))]
static class OptionsStorytellerPageRedirect
{
    // The page that opened the window already: a window the player closed is not opened again on the next frame.
    private static Page_SelectStorytellerInGame? opened;

    static bool Prefix(Page_SelectStorytellerInGame __instance, Rect rect)
    {
        if (Multiplayer.Client == null || !(Multiplayer.GameComp is { multifaction: true })) return true;

        if (opened != __instance)
        {
            opened = __instance;
            ColonyDifficultyWindow.Open(Multiplayer.RealPlayerFaction);
        }

        Text.Font = GameFont.Small;
        Widgets.Label(new Rect(rect.x, rect.y + 40f, rect.width, 60f), ColonyDifficultyTexts.RedirectNote);
        return false;
    }
}

/// <summary>
/// The "Reset..." menu of the picker's custom section: its options call the synced <c>Difficulty.CopyFrom</c> from a
/// later frame, outside the draw, where sync is on again, so in the colony window the call would be sent (and
/// dropped) and the draft would not change. While a colony difficulty window draws its draft the same options are
/// offered, each acting on the draft with sync off. Everywhere else (a mod's picker, single player) the vanilla menu
/// runs as before.
/// </summary>
[HarmonyPatch(typeof(StorytellerUI), "MakeResetDifficultyFloatMenu")]
static class ResetDifficultyMenuPatch
{
    static bool Prefix(Difficulty difficultyValues)
    {
        if (!ColonyDifficultyWindow.IsDrawingDraft(difficultyValues)) return true;

        var window = ColonyDifficultyWindow.Drawing!;
        var list = new List<FloatMenuOption>();
        foreach (var d in DefDatabase<DifficultyDef>.AllDefs)
        {
            if (!d.isCustom)
                list.Add(new FloatMenuOption(d.LabelCap, () => window.ResetDraftTo(d)));
        }

        Find.WindowStack.Add(new FloatMenu(list));
        return false;
    }
}

/// <summary>
/// The vanilla page's close rebuilds the recipe ingredients under the viewer's difficulty. The colony window edits nothing, and
/// the one command that changes the world-wide dial rebuilds them itself, so the page's close does nothing in a game with colonies.
/// </summary>
[HarmonyPatch(typeof(Page_SelectStorytellerInGame), nameof(Page_SelectStorytellerInGame.PreClose))]
static class OptionsStorytellerPageClose
{
    static bool Prefix()
    {
        if (Multiplayer.Client == null || !(Multiplayer.GameComp is { multifaction: true })) return true;
        return false;
    }
}

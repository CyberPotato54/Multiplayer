#nullable enable
using System;
using System.Collections.Generic;
using HarmonyLib;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// Q3: a small badge by the colonist bar that counts this colony's open choice letters and lists them, with the time left,
/// in its tooltip. It reads this PC's letter stack, which holds only this colony's letters. It sends no command, writes no
/// saved state and draws no random number. A thrown draw is logged once.
/// <para>
/// The time left must equal the hours the letter's own label shows. Both are read on the letter's own clock (LetterClock),
/// not the viewer's: the label through a postfix of LetterWithTimeout.PostProcessedLabel (LetterLabelOnOwnClock), the badge
/// in OpenChoices. The rows are taken in a postfix of LetterStack.LettersOnGUI (ChoiceLettersCapture), in the very call
/// that draws the labels, and the badge draws that copy. Neither reads the viewer's clock for the hours, and none assigns a
/// clock.
/// </para>
/// </summary>
[HarmonyPatch(typeof(ColonistBar), nameof(ColonistBar.ColonistBarOnGUI))]
public static class ChoiceLetterBadge
{
    private const int TipId = 774220;
    private static readonly Color Amber = new(1f, 0.75f, 0.2f);

    // The rows of the last draw of the letter stack, the frame and the view they were taken in.
    private static List<ChoiceLetterRow> captured = new();
    private static int capturedFrame = -10;
    private static bool capturedInWorld;

    static void Postfix()
    {
        if (Event.current.type != EventType.Repaint) return;

        try
        {
            if (Multiplayer.Client == null || Multiplayer.game?.worldComp == null) return;
            if (Multiplayer.RealPlayerFaction == Multiplayer.game.worldComp.spectatorFaction) return;

            var bar = Find.ColonistBar;
            if (!bar.Visible || bar.Entries.Count == 0) return;

            var rows = Captured();
            if (rows.Count == 0) return;

            var last = bar.drawer.GroupFrameRect(bar.Entries[bar.Entries.Count - 1].group);
            Draw(last, rows);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"The choice letter badge failed: {e}", 774221);
        }
    }

    /// <summary>
    /// The rows the letter stack drew last, when they are from this frame or the one before and from the same view. The bar
    /// is drawn before the letters in each repaint, so the copy is one repaint old at most. Empty otherwise.
    /// </summary>
    private static List<ChoiceLetterRow> Captured() =>
        Time.frameCount - capturedFrame <= 1 && capturedInWorld == WorldRendererUtility.WorldSelected
            ? captured
            : new List<ChoiceLetterRow>();

    /// <summary>Called from the letter stack's own draw, so the clock in force is the one its labels use.</summary>
    internal static void Capture()
    {
        captured = OpenChoices();
        capturedFrame = Time.frameCount;
        capturedInWorld = WorldRendererUtility.WorldSelected;
    }

    /// <summary>The open choice letters of the stack with their ticks left, as the badge lists them.</summary>
    internal static List<ChoiceLetterRow> OpenChoices()
    {
        var rows = new List<ChoiceLetterRow>();
        foreach (var letter in Find.LetterStack.LettersListForReading)
        {
            if (!LetterAnswers.IsChoiceLetter(letter) || letter is not LetterWithTimeout timed) continue;
            if (!timed.CanShowInLetterStack) continue;

            rows.Add(new ChoiceLetterRow(letter.Label.Resolve(),
                timed.TimeoutActive ? (int?)Math.Max(0, timed.disappearAtTick - LetterClock.Ticks(timed)) : null));
        }

        return rows;
    }

    private static void Draw(Rect frame, List<ChoiceLetterRow> rows)
    {
        var shortest = ChoiceLetterBadgeText.ShortestTicks(rows);
        var text = ChoiceLetterBadgeText.Short(rows.Count) +
                   (shortest == null ? "" : "\n" + ChoiceLetterBadgeText.TimeLeft(shortest));

        var (x, y, w, h) = ChoiceLetterBadgeText.Place(frame.xMax, frame.y, UI.screenWidth,
            Text.LineHeightOf(GameFont.Tiny), shortest == null ? 1 : 2);
        var rect = new Rect(x, y, w, h);
        TooltipHandler.TipRegion(rect, new TipSignal(ChoiceLetterBadgeText.Tooltip(rows), TipId));

        Widgets.DrawBoxSolid(rect, new Color(0f, 0f, 0f, 0.45f));
        Widgets.DrawBox(rect);

        var old = (Text.Font, Text.Anchor, GUI.color);
        Text.Font = GameFont.Tiny;
        Text.Anchor = TextAnchor.MiddleCenter;
        GUI.color = ChoiceLetterBadgeText.IsUrgent(shortest) ? Amber : Color.white;
        Widgets.Label(rect, text);
        (Text.Font, Text.Anchor, GUI.color) = old;
    }
}

/// <summary>
/// Takes the badge's rows inside the letter stack's own draw (LetterStack.LettersOnGUI, called from GlobalControls in the
/// map view and from WorldGlobalControls in the world view), after the labels are drawn and under the clock they used.
/// Interface only: it reads the stack and the clock.
/// </summary>
[HarmonyPatch(typeof(LetterStack), nameof(LetterStack.LettersOnGUI))]
static class ChoiceLettersCapture
{
    static void Postfix()
    {
        if (Multiplayer.Client == null || Event.current.type != EventType.Repaint) return;

        try
        {
            ChoiceLetterBadge.Capture();
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"The choice letter capture failed: {e}", 774222);
        }
    }
}

/// <summary>
/// The hours at the end of a held choice letter's label, read on the letter's own clock (LetterClock) instead of the clock
/// of the view the label is drawn in. Interface only: it swaps the hours of a string. When the letter leaves the stack is
/// not touched (LetterWithTimeout.TimeoutPassed still reads the viewer's clock).
/// </summary>
[HarmonyPatch(typeof(LetterWithTimeout), "PostProcessedLabel")]
static class LetterLabelOnOwnClock
{
    static void Postfix(LetterWithTimeout __instance, ref string __result)
    {
        if (Multiplayer.Client == null || !__instance.TimeoutActive || !LetterAnswers.IsChoiceLetter(__instance)) return;

        try
        {
            var view = __instance.disappearAtTick - Find.TickManager.TicksGame;
            var own = Math.Max(0, __instance.disappearAtTick - LetterClock.Ticks(__instance));
            __result = LetterTimeoutLabel.Rewrite(__result, view, own, "LetterHour".Translate().ToString());
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"The choice letter label failed: {e}", 774223);
        }
    }
}

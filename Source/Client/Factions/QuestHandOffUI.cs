#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.Common.Exchange;
using Multiplayer.Common.Multifaction;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The Quests tab side of the quest hand-off (G5): the button under the Accept button, the window of colonies, the row
/// tooltip of a handed quest and the disabled Accept button of a colony that was not handed the offer. It draws and
/// asks; it writes nothing. The one click that changes the game calls the synced entry QuestHandOff.Give, which every
/// client runs and re-checks.
/// </summary>
public static class QuestHandOffUI
{
    private const float ButtonWidth = 240f;
    private const float ButtonHeight = 32f;
    private const int RowTipId = 774320;
    private const int AcceptTipId = 774321;

    /// <summary>
    /// Whether the local colony may be offered the button: a multifaction game, an open offer that the local colony
    /// owns. The rule itself decides per colony in the window.
    /// </summary>
    public static bool CanOffer(Quest? quest)
    {
        if (quest == null || Multiplayer.Client == null || Multiplayer.game?.gameComp is not { multifaction: true })
            return false;

        return quest.State == QuestState.NotYetAccepted &&
               QuestOwners.OwnerOf(quest) == Multiplayer.RealPlayerFaction.loadID;
    }

    /// <summary>
    /// The refusal text of an accept click, or null: a handed offer is accepted only by the colony it was handed to.
    /// The command path refuses the same accept on every client; this only keeps the player from sending it.
    /// </summary>
    public static string? AcceptRefusedFor(Quest? quest)
    {
        if (quest == null || Multiplayer.Client == null || Multiplayer.game == null) return null;

        var table = QuestHandOff.TableOrNull();
        if (table == null || table.GiverOf(quest.id) == null) return null;
        if (quest.State != QuestState.NotYetAccepted) return null;
        if (QuestOwners.OwnerOf(quest) is not { } owner) return null;
        if (owner == Multiplayer.RealPlayerFaction.loadID) return null;

        return string.Format(QuestHandOffTexts.AcceptRefusal, NameOf(owner));
    }

    /// <summary>The button under the Accept button. <paramref name="curYBefore"/> is the position before the Accept button.</summary>
    public static void DrawButton(Rect innerRect, ref float curY, float curYBefore, Quest? quest)
    {
        if (!CanOffer(quest)) return;

        // With no Accept button drawn (a quest with a choice) the position did not move.
        if (curY == curYBefore) curY += 17f;

        var rect = new Rect(innerRect.x, curY, ButtonWidth, ButtonHeight);
        TooltipHandler.TipRegion(rect, QuestHandOffTexts.ButtonTooltip);
        if (Widgets.ButtonText(rect, QuestHandOffTexts.Button))
            Find.WindowStack.Add(new Dialog_QuestHandOff(quest!));

        curY += ButtonHeight + 4f;
    }

    /// <summary>Greys out the Accept button of a handed offer for a colony that is not its owner.</summary>
    public static void MarkRefusedAccept(Rect innerRect, float curYBefore, float curYAfter, Quest? quest)
    {
        var reason = AcceptRefusedFor(quest);
        if (reason == null || curYAfter - curYBefore < 61f) return;

        var rect = new Rect(innerRect.x, curYBefore + 17f, 180f, 40f);
        Widgets.DrawBoxSolid(rect, new Color(0f, 0f, 0f, 0.5f));
        TooltipHandler.TipRegion(rect, new TipSignal(reason, Gen.HashCombineInt(AcceptTipId, quest!.id)));
    }

    /// <summary>The tooltip of the row of a handed quest.</summary>
    public static void RowTip(Rect rect, Quest? quest)
    {
        if (quest == null || Multiplayer.Client == null || Multiplayer.game == null) return;
        if (QuestHandOff.TableOrNull()?.GiverOf(quest.id) is not { } giver) return;

        TooltipHandler.TipRegion(rect, new TipSignal(string.Format(QuestHandOffTexts.RowTooltip, NameOf(giver)),
            Gen.HashCombineInt(RowTipId, quest.id)));
    }

    private static string NameOf(int factionId) =>
        GiftNoteRule.ColonyName(Find.FactionManager.GetById(factionId)?.Name);

    /// <summary>The window of colonies: each other real colony with a Give button, or the reason it cannot be given.</summary>
    private sealed class Dialog_QuestHandOff : Window
    {
        private const float RowHeight = 40f;
        private const int RefreshFrames = 60;

        private readonly Quest quest;
        private readonly bool site;
        private readonly List<(Faction faction, HandOffVerdict verdict)> rows = new();
        private int lastRead = -RefreshFrames;
        private Vector2 scroll;

        public override Vector2 InitialSize => new(520f, 360f);

        public Dialog_QuestHandOff(Quest quest)
        {
            this.quest = quest;
            site = QuestHandOffFactsReader.HasSite(quest);
            doCloseX = true;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = true;
        }

        // The verdicts read synced state, so they are read now and then, not on every frame.
        private void Refresh()
        {
            if (Time.frameCount - lastRead < RefreshFrames) return;
            lastRead = Time.frameCount;

            rows.Clear();
            var local = Multiplayer.RealPlayerFaction;
            var table = QuestHandOff.TableOrNull();
            if (table == null) return;

            foreach (var faction in PlayerFactions.AllReal())
                if (faction != local)
                    rows.Add((faction, QuestHandOffRule.Check(QuestHandOffFactsReader.Read(quest, local, faction, table))));
        }

        public override void DoWindowContents(Rect inRect)
        {
            Refresh();

            Text.Font = GameFont.Medium;
            var title = new Rect(inRect.x, inRect.y, inRect.width - 30f, 34f);
            Widgets.Label(title, string.Format(QuestHandOffTexts.WindowTitle, quest.name));
            Text.Font = GameFont.Small;

            var top = 44f;
            if (site)
            {
                var noteHeight = Text.CalcHeight(QuestHandOffTexts.SiteNote, inRect.width);
                Widgets.Label(new Rect(inRect.x, inRect.y + top, inRect.width, noteHeight), QuestHandOffTexts.SiteNote);
                top += noteHeight + 6f;
            }

            var outRect = new Rect(inRect.x, inRect.y + top, inRect.width, inRect.height - top);
            var viewRect = new Rect(0f, 0f, outRect.width - 16f, rows.Count * (RowHeight + 6f));
            Widgets.BeginScrollView(outRect, ref scroll, viewRect);
            var y = 0f;
            foreach (var (faction, verdict) in rows)
            {
                DoRow(new Rect(0f, y, viewRect.width, RowHeight), faction, verdict);
                y += RowHeight + 6f;
            }

            Widgets.EndScrollView();
        }

        private void DoRow(Rect rect, Faction faction, HandOffVerdict verdict)
        {
            Widgets.DrawBoxSolid(new Rect(rect.x, rect.y + 4f, 4f, rect.height - 8f), faction.Color);

            var give = new Rect(rect.xMax - 90f, rect.y + 4f, 90f, rect.height - 8f);
            var label = new Rect(rect.x + 12f, rect.y, give.x - rect.x - 18f, rect.height);
            Text.Anchor = TextAnchor.MiddleLeft;
            if (verdict.Allowed)
            {
                Widgets.Label(label, GiftNoteRule.ColonyName(faction.Name));
            }
            else
            {
                // The name above, the reason below in the small grey font.
                Widgets.Label(new Rect(label.x, label.y, label.width, label.height / 2f), GiftNoteRule.ColonyName(faction.Name));
                Text.Font = GameFont.Tiny;
                GUI.color = Color.grey;
                Widgets.Label(new Rect(label.x, label.y + label.height / 2f, label.width, label.height / 2f), verdict.Reason);
                GUI.color = Color.white;
                Text.Font = GameFont.Small;
            }

            Text.Anchor = TextAnchor.UpperLeft;

            if (!verdict.Allowed)
            {
                GUI.color = Color.grey;
                Widgets.ButtonText(give, QuestHandOffTexts.GiveButton, active: false);
                GUI.color = Color.white;
                TooltipHandler.TipRegion(rect, verdict.Reason);
                return;
            }

            if (Widgets.ButtonText(give, QuestHandOffTexts.GiveButton))
            {
                QuestHandOff.Give(quest, faction);
                Close();
            }
        }
    }
}

[HarmonyPatch(typeof(MainTabWindow_Quests), nameof(MainTabWindow_Quests.DoAcceptButton))]
static class QuestHandOffAcceptButtonPatch
{
    static void Prefix(float curY, out float __state) => __state = curY;

    static void Postfix(Rect innerRect, ref float curY, float __state, Quest ___selected)
    {
        try
        {
            QuestHandOffUI.MarkRefusedAccept(innerRect, __state, curY, ___selected);
            QuestHandOffUI.DrawButton(innerRect, ref curY, __state, ___selected);
        }
        catch (Exception e)
        {
            Log.ErrorOnce(e.ToString(), 774322);
        }
    }
}

[HarmonyPatch(typeof(MainTabWindow_Quests), nameof(MainTabWindow_Quests.DoRow))]
static class QuestHandOffRowPatch
{
    static void Postfix(Rect rect, Quest quest)
    {
        try
        {
            QuestHandOffUI.RowTip(rect, quest);
        }
        catch (Exception e)
        {
            Log.ErrorOnce(e.ToString(), 774323);
        }
    }
}

// The accept click of a colony that was not handed the offer does nothing. The command path refuses it too.
[HarmonyPatch(typeof(MainTabWindow_Quests), nameof(MainTabWindow_Quests.AcceptQuestByInterface))]
static class QuestHandOffAcceptClickPatch
{
    static bool Prefix(Quest ___selected)
    {
        var reason = QuestHandOffUI.AcceptRefusedFor(___selected);
        if (reason == null) return true;

        Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
        return false;
    }
}

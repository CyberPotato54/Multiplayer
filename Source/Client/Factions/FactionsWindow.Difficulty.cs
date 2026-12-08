#nullable enable
using System;
using System.Collections.Generic;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Common.Multifaction;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The colony difficulty line of the Factions window, under each colony's name: its storyteller and difficulty, with the button
/// that opens the colony difficulty window for the viewer's own colony, and the admin controls. The line text comes from a pure
/// formatter of <see cref="ColonyDifficultyTexts"/> and the boxes of the controls from <see cref="DifficultyRowLayout"/>; this
/// part only reads the colony's storyteller and draws. Changing anything is the window's Apply or an admin button, each one
/// synced command.
/// </summary>
public partial class FactionsWindow
{
    // The width of one column of the colony grid, from the window's own width: both events (layout and draw) see the same value,
    // so the rows of controls are the same in both. The scroll bar and the gap between the two columns are taken off.
    private float difficultyColumnWidth = 300f;

    private void SetDifficultyColumnWidth(float areaWidth) =>
        difficultyColumnWidth = Mathf.Max(DifficultyRowLayout.MinWidth, (areaWidth - 16f - 10f) / 2f - 2f);

    // Under the colony's name. The spectator has no line; its row carries the admin's world default controls.
    private void DoDifficultyLine(Faction faction)
    {
        if (Multiplayer.game?.gameComp?.multifaction != true) return;

        if (faction == Multiplayer.WorldComp.spectatorFaction)
        {
            DoWorldDefaultControls(faction);
            return;
        }

        if (!PlayerFactions.IsReal(faction)) return;
        if (!Multiplayer.WorldComp.factionData.TryGetValue(faction.loadID, out var data) || data.storyteller?.difficulty == null) return;

        var teller = data.storyteller;
        Layouter.Label(ColonyDifficultyTexts.LineFor(teller.def.LabelCap.ToString(), teller.difficultyDef.isCustom,
            teller.difficultyDef.LabelCap.ToString(), teller.difficulty.threatScale));
        TooltipHandler.TipRegion(Layouter.LastRect(), ColonyDifficultyTexts.LineTipFor(faction.Name));

        var own = faction == Multiplayer.RealPlayerFaction;
        if (!own && !VisitLinkPanel.IsAdmin) return;

        // The boxes come from the pure rule, so the buttons wrap instead of running past the column.
        var boxes = DifficultyRowLayout.ForColony(difficultyColumnWidth, own, VisitLinkPanel.IsAdmin);
        DrawBoxes(boxes, (i, rect) =>
        {
            if (own && i == 0)
            {
                // Greyed with the reason as its tooltip when the colony cannot change now (locked, on cooldown).
                var verdict = ColonyDifficulty.ViewerVerdict(faction, false);
                if (Widgets.ButtonText(rect, ColonyDifficultyTexts.OpenButton, active: verdict.Allowed) && verdict.Allowed)
                    ColonyDifficultyWindow.Open(faction);
                if (!verdict.Allowed)
                    TooltipHandler.TipRegion(rect, verdict.Reason);
            }
            else
            {
                DoAdminColonyButton(faction, rect);
            }
        });
    }

    // Lays out the boxes of the rule: one horizontal group per row, each control at the width the rule gave it.
    private static void DrawBoxes(IReadOnlyList<ControlBox> boxes, Action<int, Rect> draw)
    {
        var i = 0;
        while (i < boxes.Count)
        {
            var row = boxes[i].Row;
            Layouter.BeginHorizontal(spacing: DifficultyRowLayout.Gap);
            for (; i < boxes.Count && boxes[i].Row == row; i++)
                draw(i, Layouter.Rect(boxes[i].Width, boxes[i].Height));
            Layouter.EndHorizontal();
        }
    }

    // An admin may set any colony's dials, also when the mode is locked or the colony is on cooldown.
    private void DoAdminColonyButton(Faction faction, Rect rect)
    {
        if (!VisitLinkPanel.IsAdmin) return;

        if (Widgets.ButtonText(rect, ColonyDifficultyTexts.AdminOpenButton))
            ColonyDifficultyWindow.Open(faction, admin: true);
    }

    // In the spectator's row: the world default (the template of new colonies and the value temporary maps follow) and the
    // admin's lock switch, the button on one row and the checkbox on the next. The switch is the host-only synced method; the
    // server drops it from anyone else.
    private void DoWorldDefaultControls(Faction faction)
    {
        if (!VisitLinkPanel.IsAdmin) return;
        if (!Multiplayer.WorldComp.factionData.TryGetValue(faction.loadID, out var data) || data.storyteller?.difficulty == null) return;

        Layouter.Label(ColonyDifficultyTexts.WorldDefaultNoteFor(ColonyDifficulty.Summary(data.storyteller)));

        DrawBoxes(DifficultyRowLayout.ForWorldDefault(difficultyColumnWidth), (i, rect) =>
        {
            if (i == 0)
            {
                if (Widgets.ButtonText(rect, ColonyDifficultyTexts.WorldDefaultButton))
                    ColonyDifficultyWindow.Open(faction, admin: true);
                return;
            }

            var locked = ColonyDifficulty.ModeNow() == ColonyDifficultyMode.Locked;
            var checkedNow = locked;
            Widgets.CheckboxLabeled(rect, ColonyDifficultyTexts.LockCheckbox, ref checkedNow);
            TooltipHandler.TipRegion(rect, ColonyDifficultyTexts.LockTip);
            if (checkedNow != locked)
                Multiplayer.GameComp.SetColonyDifficultyMode((byte)(checkedNow ? ColonyDifficultyMode.Locked : ColonyDifficultyMode.Free));
        });
    }

    // What DoDifficultyLine adds to a cell: the line (wrapped at the column width), then the rows of controls, one gap of the
    // cell's vertical group between them. Mirrors the conditions of DoDifficultyLine; used for the row height of the grid.
    private float DifficultyExtraHeight(Faction faction)
    {
        if (Multiplayer.game?.gameComp?.multifaction != true) return 0f;

        string text;
        IReadOnlyList<ControlBox> boxes;
        if (faction == Multiplayer.WorldComp.spectatorFaction)
        {
            if (!VisitLinkPanel.IsAdmin) return 0f;
            if (!Multiplayer.WorldComp.factionData.TryGetValue(faction.loadID, out var world) || world.storyteller?.difficulty == null) return 0f;
            text = ColonyDifficultyTexts.WorldDefaultNoteFor(ColonyDifficulty.Summary(world.storyteller));
            boxes = DifficultyRowLayout.ForWorldDefault(difficultyColumnWidth);
        }
        else
        {
            if (!PlayerFactions.IsReal(faction)) return 0f;
            if (!Multiplayer.WorldComp.factionData.TryGetValue(faction.loadID, out var data) || data.storyteller?.difficulty == null) return 0f;
            var teller = data.storyteller;
            text = ColonyDifficultyTexts.LineFor(teller.def.LabelCap.ToString(), teller.difficultyDef.isCustom,
                teller.difficultyDef.LabelCap.ToString(), teller.difficulty.threatScale);
            var own = faction == Multiplayer.RealPlayerFaction;
            boxes = own || VisitLinkPanel.IsAdmin
                ? DifficultyRowLayout.ForColony(difficultyColumnWidth, own, VisitLinkPanel.IsAdmin)
                : new List<ControlBox>();
        }

        var height = Text.CalcHeight(text, difficultyColumnWidth) + 1f;
        if (boxes.Count > 0)
            height += DifficultyRowLayout.HeightOf(boxes) + 1f;
        return height;
    }
}

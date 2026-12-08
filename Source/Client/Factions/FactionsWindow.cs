using System;
using Multiplayer.Common.Social;
using System.Linq;
using Multiplayer.Client.Util;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Presence;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Factions;

public partial class FactionsWindow : Window
{
    public override Vector2 InitialSize { get; } = new(700, 600);

    private static Vector2 scroll;

    public FactionsWindow()
    {
        doCloseX = true;
    }

    public override void DoWindowContents(Rect inRect)
    {
        if (Widgets.ButtonText(new Rect(inRect.x, inRect.y, 140f, 24f), PresenceTexts.Button))
            Find.WindowStack.Add(new PresenceWindow());
        if (Widgets.ButtonText(new Rect(inRect.x + 148f, inRect.y, 190f, 24f), AwayTexts.ShowAgainButton))
            AwayCollector.OpenAgain();
        inRect.yMin += 28f;

        var group = DragAndDropWidget.NewGroup();
        SetDifficultyColumnWidth(inRect.width);

        Layouter.BeginArea(inRect);
        Layouter.BeginScroll(ref scroll, spacing: 0f);

        var factions = Find.FactionManager.AllFactions.Where(f => f.IsPlayer).ToList();

        void DrawFactionInLastRect(Faction faction)
        {
            DragAndDropWidget.DropArea(group, Layouter.LastRect(), playerId =>
            {
                Multiplayer.Client.Send(new ClientSetFactionPacket((int)playerId, faction.loadID));
            }, null);

            Layouter.BeginVerticalInLastRect(spacing: 1f);

            Layouter.BeginHorizontal();
            {
                Layouter.BeginVertical(spacing: 0f, false);
                Layouter.Rect(0f, 5f);

                if (Layouter.Button(">", 20f, 20f))
                    Multiplayer.Client.Send(new ClientSetFactionPacket(Multiplayer.session.playerId, faction.loadID));

                TooltipHandler.TipRegion(Layouter.LastRect(), "Switch faction");

                Layouter.EndVertical();

                using (MpStyle.Set(GameFont.Medium))
                    Layouter.Label(PlayerText.Show(faction.Name));

                var colorRect = Layouter.Rect(20f, 20f);
                Widgets.DrawBoxSolid(colorRect.ContractedBy(2f), faction.Color);
                Widgets.DrawBox(colorRect);
                Widgets.DrawHighlightIfMouseover(colorRect);

                if (Widgets.ButtonInvisible(colorRect))
                {
                    Find.WindowStack.Add(new Dialog_ChooseFactionColor(color =>
                    {
                        FactionCreator.ChangeFactionColor(faction, color);
                    }, faction.Color));
                }

                TooltipHandler.TipRegion(colorRect, "MpChangeFactionColor".Translate());
            }
            Layouter.EndHorizontal();

            DoDifficultyLine(faction);

            foreach (var p in Multiplayer.session.players)
            {
                if (p.factionId != faction.loadID)
                    continue;

                var rect = Layouter.ContentRect(p.username);

                if (Multiplayer.LocalServer != null && DragAndDropWidget.Draggable(group, rect, p.id))
                    Widgets.Label(rect with { position = Event.current.mousePosition }, p.username);
                else
                    Widgets.Label(rect, p.username);
            }

            Layouter.EndVertical();
        }

        for (int i = 0; i < factions.Count; i++)
        {
            Layouter.BeginHorizontal();

            float height = 23 * Multiplayer.session.players.Count(p => p.factionId == factions[i].loadID) + 30f + DifficultyExtraHeight(factions[i]);
            if (i + 1 < factions.Count)
                height = Math.Max(23 * Multiplayer.session.players.Count(p => p.factionId == factions[i+1].loadID) + 30f + DifficultyExtraHeight(factions[i+1]), height);
            height = Math.Max(200, height);

            Layouter.FixedHeight(height);
            DrawFactionInLastRect(factions[i]);
            i++;

            Layouter.FixedHeight(height);
            if (i < factions.Count) DrawFactionInLastRect(factions[i]);

            Layouter.EndHorizontal();
        }

        DoPausingDialogs();
        DoExchangeSection();
        DoBoardSection();

        Layouter.EndScroll();
        Layouter.EndArea();
    }
}

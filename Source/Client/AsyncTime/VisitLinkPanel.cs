using Multiplayer.Common.Social;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using Multiplayer.Client.Factions;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.AsyncTime;

/// <summary>
/// The strip above the time buttons (addendum 3.7, Task 23): a 200 by 44 card with the link's title, its detail line and
/// the End, Keep and Link again buttons that VisitLinkPanelRules allows, a tooltip with the group, and the admin
/// switch. The text and the buttons' rules are pure and tested; this class only draws. It reads the real player
/// faction for membership, draws no random number and makes no thing, letter or quest. A thrown draw is caught and
/// counted so it cannot break the GUI.
/// </summary>
[HarmonyPatch(typeof(GlobalControlsUtility), nameof(GlobalControlsUtility.DoTimespeedControls))]
public static class VisitLinkPanel
{
    /// <summary>Counters for the rig. Not saved.</summary>
    public static class Stats
    {
        public static int Draws, Messages, Faults;
    }

    private const float CardWidth = 200f, CardHeight = 44f, AdminCardHeight = 30f;
    private const int CardTipId = 774201, EndTipId = 774202, KeepTipId = 774203, AgainTipId = 774204;

    private static readonly Color Amber = new(1f, 0.75f, 0.2f);

    // The session that the server's admin line came in. A new session starts without the flag.
    private static MultiplayerSession adminSession;
    private static VisitKey? armedEnd;
    private static bool armedOff;
    // True while this GUI pass drew a card; the sidebar's admin line stays out of the way then.
    private static bool stripShown;

    public static void NoteServerChat(string msg)
    {
        if (JoinGreeting.IsAdminLine(msg))
            adminSession = Multiplayer.session;
    }

    // A hosted game's host is an admin. The server drops a non-admin's switch call, so a wrong flag gains nothing.
    internal static bool IsAdmin =>
        Multiplayer.session != null && (Multiplayer.LocalServer != null || adminSession == Multiplayer.session);

    public static void Postfix(float leftX, float width, ref float curBaseY)
    {
        try
        {
            stripShown = false;
            if (Multiplayer.Client == null || Multiplayer.game?.worldComp?.visitLinks == null) return;

            DrainNotices();

            var model = BuildModel();
            if (!model.Visible)
            {
                // An admin who plays a colony never sees the faction sidebar, so the switch that is off gets a card here.
                if (IsAdmin && Multiplayer.GameComp is { visitLink: false })
                {
                    stripShown = true;
                    var adminRect = new Rect(leftX + width - CardWidth, curBaseY - AdminCardHeight, CardWidth,
                        AdminCardHeight);
                    curBaseY -= AdminCardHeight;
                    DrawAdminCard(adminRect);
                }

                return;
            }

            stripShown = true;
            // The original DoTimespeedControls moves leftX right and narrows width to 150 before this postfix runs, so
            // leftX + width is the screen's right edge in both callers.
            var rect = new Rect(leftX + width - CardWidth, curBaseY - CardHeight, CardWidth, CardHeight);
            curBaseY -= CardHeight;
            if (Event.current.type == EventType.Repaint) Stats.Draws++;
            DrawCard(rect, model);
        }
        catch (Exception e)
        {
            Stats.Faults++;
            Log.ErrorOnce($"Visit link strip failed: {e}", 774205);
        }
    }

    private static StripModel BuildModel()
    {
        var viewer = Multiplayer.RealPlayerFaction;
        var viewed = WorldRendererUtility.WorldSelected ? -1 : Find.CurrentMap?.uniqueID ?? -1;
        var own = Find.Maps.Where(m => MapRouting.IsHomeOf(m, viewer)).Select(m => m.uniqueID).ToList();
        var known = VisitLinkCensus.Stats.Runs > 0 && VisitLinkCensus.Stats.LastVisitors != null;
        var input = new StripInput(Multiplayer.WorldComp.visitLinks.State, viewer.loadID, viewed, own,
            ParentFactionOf, FactionName, VisitLinkCensus.Stats.LastVisitors ?? new Dictionary<VisitKey, int>(),
            VisitLinkRules.MaxRunningTicks, VisitLinkRules.WarnTicks, known);
        return VisitLinkPanelRules.Build(input);
    }

    private static int? ParentFactionOf(int mapId)
    {
        foreach (var map in Find.Maps)
            if (map.uniqueID == mapId)
                return map.ParentFaction?.loadID;
        return null;
    }

    private static string FactionName(int factionId)
    {
        foreach (var faction in Find.FactionManager.AllFactionsListForReading)
            if (faction.loadID == factionId)
                return PlayerText.Show(faction.Name);
        return $"faction {factionId}";
    }

    private static void DrawCard(Rect rect, StripModel model)
    {
        Widgets.DrawBoxSolid(rect, new Color(0f, 0f, 0f, 0.35f));
        Widgets.DrawBox(rect);
        TooltipHandler.TipRegion(rect, new TipSignal(() => TooltipText(model), CardTipId));

        var old = (Text.Font, Text.Anchor, Text.WordWrap, GUI.color);
        Text.Font = GameFont.Tiny;
        Text.WordWrap = false;
        Text.Anchor = TextAnchor.MiddleLeft;
        GUI.color = model.Warn ? Amber : Color.white;

        var canEnd = model.Edges.Any(e => e.CanEnd);
        var canKeep = model.Edges.Any(e => e.CanKeep);
        var canAgain = model.Declined.Any(d => d.CanLinkAgain);
        var buttons = (canEnd ? 1 : 0) + (canKeep ? 1 : 0) + (canAgain ? 1 : 0);
        Widgets.Label(new Rect(rect.x + 4f, rect.y + 2f, rect.width - 8f - 48f * buttons, 20f), model.Title);
        var detail = new Rect(rect.x + 4f, rect.y + 22f, rect.width - 8f, 20f);
        Widgets.Label(detail, IsAdmin && armedOff ? "Click again to switch visit links off." : model.CardLine);
        (Text.Font, Text.Anchor, Text.WordWrap, GUI.color) = old;

        // An admin switches the visit links of the world by clicking the detail line; the tooltip names the state.
        if (IsAdmin) DoAdminSwitch(detail);

        var x = rect.xMax - 48f;
        if (canEnd) { DrawEnd(new Rect(x, rect.y + 2f, 46f, 20f), model); x -= 48f; }
        if (canKeep) { DrawKeep(new Rect(x, rect.y + 2f, 46f, 20f), model); x -= 48f; }
        if (canAgain) DrawLinkAgain(new Rect(x, rect.y + 2f, 46f, 20f), model);
    }

    private static void DrawAdminCard(Rect rect)
    {
        Widgets.DrawBoxSolid(rect, new Color(0f, 0f, 0f, 0.35f));
        Widgets.DrawBox(rect);
        var old = (Text.Font, Text.Anchor, Text.WordWrap);
        Text.Font = GameFont.Tiny;
        Text.WordWrap = true;
        Text.Anchor = TextAnchor.MiddleLeft;
        Widgets.Label(rect.ContractedBy(4f, 2f), VisitLinkTexts.AdminSwitchLine(false));
        (Text.Font, Text.Anchor, Text.WordWrap) = old;
        DoAdminSwitch(rect);
    }

    // Switching on takes one click. Switching off ends every link of the world, so it takes a second click.
    private static void DoAdminSwitch(Rect rect)
    {
        if (!Mouse.IsOver(rect)) armedOff = false;
        Widgets.DrawHighlightIfMouseover(rect);
        if (!Widgets.ButtonInvisible(rect)) return;
        if (Multiplayer.GameComp.visitLink && !armedOff)
        {
            armedOff = true;
            return;
        }

        armedOff = false;
        Multiplayer.GameComp.SetVisitLink(!Multiplayer.GameComp.visitLink);
    }

    // End takes one confirming click; with several edges each is a menu entry.
    private static void DrawEnd(Rect rect, StripModel model)
    {
        var ends = model.Edges.Where(e => e.CanEnd).ToList();
        TooltipHandler.TipRegion(rect, new TipSignal("End the link. Click twice to confirm.", EndTipId));
        var armed = ends.Count == 1 && armedEnd == ends[0].Key;
        if (!Mouse.IsOver(rect) && !Mouse.IsOver(rect.ExpandedBy(40f))) armedEnd = null;
        if (!Widgets.ButtonText(rect, armed ? "Sure?" : "End")) return;
        if (ends.Count > 1)
        {
            Find.WindowStack.Add(new FloatMenu(ends.Select(e =>
                new FloatMenuOption($"End: {e.HostName} and {e.VisitorName}", () => SendEnd(e.Key))).ToList()));
        }
        else if (armed)
        {
            armedEnd = null;
            SendEnd(ends[0].Key);
        }
        else armedEnd = ends[0].Key;
    }

    private static void DrawKeep(Rect rect, StripModel model)
    {
        var keeps = model.Edges.Where(e => e.CanKeep).ToList();
        TooltipHandler.TipRegion(rect, new TipSignal("Keep the link. The running time starts over.", KeepTipId));
        if (!Widgets.ButtonText(rect, "Keep")) return;
        if (keeps.Count > 1)
            Find.WindowStack.Add(new FloatMenu(keeps.Select(e =>
                new FloatMenuOption($"Keep: {e.VisitorName}", () => SendKeep(e.Key))).ToList()));
        else SendKeep(keeps[0].Key);
    }

    private static void DrawLinkAgain(Rect rect, StripModel model)
    {
        var rows = model.Declined.Where(d => d.CanLinkAgain).ToList();
        TooltipHandler.TipRegion(rect, new TipSignal("Link with these visitors again.", AgainTipId));
        if (!Widgets.ButtonText(rect, "Link")) return;
        if (rows.Count > 1)
            Find.WindowStack.Add(new FloatMenu(rows.Select(d =>
                new FloatMenuOption($"Link again: {d.VisitorName}", () => SendLinkAgain(d.Key))).ToList()));
        else SendLinkAgain(rows[0].Key);
    }

    private static void SendEnd(VisitKey key) =>
        Multiplayer.WorldComp.visitLinks.EndLink(key.HostMapId, key.VisitorFactionId);

    private static void SendKeep(VisitKey key) =>
        Multiplayer.WorldComp.visitLinks.KeepLink(key.HostMapId, key.VisitorFactionId);

    private static void SendLinkAgain(VisitKey key) =>
        Multiplayer.WorldComp.visitLinks.LinkAgain(key.HostMapId, key.VisitorFactionId);

    private static string TooltipText(StripModel model)
    {
        var text = new StringBuilder();
        text.AppendLine(model.Title);
        text.AppendLine(model.Detail);
        if (model.SuspendedLine != null) text.AppendLine(model.SuspendedLine);

        var viewed = WorldRendererUtility.WorldSelected ? -1 : Find.CurrentMap?.uniqueID ?? -1;
        var group = viewed < 0 ? Array.Empty<int>() : Multiplayer.WorldComp.visitLinks.GroupOf(viewed);
        if (group.Length > 1)
        {
            text.AppendLine();
            text.AppendLine("Linked maps: " + string.Join(", ", group.Select(MapLabel)));
            var speed = Find.CurrentMap?.AsyncTime()?.DesiredTimeSpeed;
            if (speed != null) text.AppendLine($"Shared speed: {speed}");
        }

        foreach (var edge in model.Edges)
            text.AppendLine($"{edge.HostName}'s map with {edge.VisitorName}'s visitors: {edge.MinutesLeft} min left" +
                            (edge.CanEnd ? ". You may end it." : "") + (edge.CanKeep ? " You may keep it." : ""));
        foreach (var row in model.Declined)
            text.AppendLine(VisitLinkTexts.LinkAgainLine(row.VisitorName));

        text.AppendLine();
        text.AppendLine("A link ends when the visitors leave, when 20 minutes of running play pass, or when the host or " +
                        "the visitor ends it.");
        if (IsAdmin)
            text.AppendLine(VisitLinkTexts.AdminSwitchLine(Multiplayer.GameComp.visitLink));
        return text.ToString().TrimEnd();
    }

    private static string MapLabel(int mapId)
    {
        foreach (var map in Find.Maps)
            if (map.uniqueID == mapId)
                return map.Parent?.Label ?? $"map {mapId}";
        return $"map {mapId}";
    }

    /// <summary>
    /// The footer line of the faction sidebar: the admin switch while no strip is shown.
    /// </summary>
    public static void DoSidebarFooter(Rect inRect)
    {
        if (!IsAdmin || stripShown || Multiplayer.GameComp == null) return;

        var line = VisitLinkTexts.AdminSwitchLine(Multiplayer.GameComp.visitLink);
        var rect = new Rect(inRect.x + 8f, inRect.yMax - 24f, inRect.width - 16f, 22f);
        var old = (Text.Font, Text.WordWrap);
        Text.Font = GameFont.Tiny;
        Text.WordWrap = false;
        Widgets.Label(rect, line);
        (Text.Font, Text.WordWrap) = old;
        DoAdminSwitch(rect);
    }

    /// <summary>
    /// Shows the start and end messages of the census. It runs only outside commands and ticks: a message shown during
    /// another player's command would be dropped by SilenceMessagesNotTargetedAtMe.
    /// </summary>
    public static void DrainNotices()
    {
        if (Multiplayer.ExecutingCmds || Multiplayer.Ticking) return;

        var viewer = Multiplayer.RealPlayerFaction.loadID;
        foreach (var notice in VisitLinkNotices.Drain())
        {
            if (!VisitLinkTexts.ShownTo(viewer, notice.HostFactionId, notice.VisitorFactionId)) continue;

            // The census sets the host faction to -1 when the host map is gone: no name then.
            var hostName = notice.HostFactionId < 0 ? "" : FactionName(notice.HostFactionId);
            var visitorName = FactionName(notice.VisitorFactionId);
            var other = viewer == notice.HostFactionId ? visitorName : hostName;
            var text = notice.Kind == VisitNoticeKind.Started
                ? VisitLinkTexts.StartMessage(other, visitorName, notice.Speed == 0)
                : VisitLinkTexts.EndMessage(other, notice.Reason, hostName, visitorName,
                    Multiplayer.GameComp.IsLowestWins);
            Messages.Message(text, MessageTypeDefOf.SilentInput, historical: false);
            Stats.Messages++;
        }
    }
}

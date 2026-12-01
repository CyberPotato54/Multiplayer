#nullable enable
using Multiplayer.Common.Social;
using Multiplayer.Client.Util;
using Multiplayer.Common.Exchange;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Exchange;

/// <summary>
/// A read-only window with the stock of one other colony. It holds a StockView and no game object. It refreshes and
/// decides its close only in the Layout event, so one snapshot serves every GUI call of a frame.
/// </summary>
public class StockViewWindow : Window
{
    private readonly StockView view;
    private float? lastRefresh;
    private Vector2 scroll;

    public StockViewWindow(int factionId)
    {
        view = new StockView(factionId);
        doCloseX = true;
        draggable = true;
        preventCameraMotion = false;
        onlyOneOfTypeAllowed = false;
    }

    public int FactionId => view.FactionId;

    public override Vector2 InitialSize { get; } = new(560f, 640f);

    public override void DoWindowContents(Rect inRect)
    {
        if (Event.current.type == EventType.Layout)
        {
            if (Multiplayer.Client == null)
            {
                Close(false);
                return;
            }

            var now = Time.realtimeSinceStartup;
            if (StockRules.RefreshDue(true, now, lastRefresh) && view.Refresh())
                lastRefresh = now;

            if (view.Snapshot.Gone)
            {
                Close(false);
                return;
            }
        }

        if (!Layouter.BeginArea(inRect)) return;
        Layouter.BeginScroll(ref scroll);

        if (view.Refreshes == 0)
            Layouter.Label(StockTexts.Updating);
        else
            DrawSnapshot(view.Snapshot);

        Layouter.EndScroll();
        Layouter.EndArea();
    }

    private static void DrawSnapshot(StockSnapshot snapshot)
    {
        using (MpStyle.Set(GameFont.Medium))
            Layouter.Label(StockTexts.Title(PlayerText.Show(snapshot.FactionName)));

        if (snapshot.Settlements.Count == 0)
        {
            Layouter.Label(StockTexts.NoSettlementMap);
            return;
        }

        foreach (var settlement in snapshot.Settlements)
        {
            using (MpStyle.Set(GameFont.Medium))
                Layouter.Label(settlement.Name);

            if (settlement.State == StockState.Failed)
            {
                Layouter.Label(StockTexts.ReadFailed);
                continue;
            }

            Layouter.Label(settlement.State == StockState.Updating
                ? StockTexts.OnBeacons + " (" + StockTexts.Updating + ")"
                : StockTexts.OnBeacons);

            if (settlement.State == StockState.NoBeacon)
            {
                Layouter.Label(StockTexts.NoBeacon);
            }
            else
            {
                foreach (var group in settlement.Beacons.Groups)
                    DrawGroup(group);

                if (settlement.Beacons.KeptStacks > 0)
                    Layouter.Label(StockTexts.Kept(settlement.Beacons.KeptStacks));

                var noPower = StockTexts.UnpoweredLine(settlement.BeaconCount, settlement.UnpoweredBeacons);
                if (noPower != null)
                    Layouter.Label(noPower);

                Layouter.Label(StockTexts.Footer);
            }

            Layouter.Label(StockTexts.Stockpiles);
            if (settlement.Readout.Count == 0)
                Layouter.Label(StockTexts.NoReadout);
            else
                foreach (var row in settlement.Readout)
                    DrawRow(row.DefName, null, row.Label, row.Count, null);
        }
    }

    private static void DrawGroup(StockGroup group)
    {
        var label = StockTexts.GroupLabel(group.Label,
            group.Quality >= 0 ? ((QualityCategory)group.Quality).GetLabel() : null, group.Minified);
        var hitPoints = group.HasHitPoints
            ? StockTexts.HitPoints(group.MinHitPointShare, group.MaxHitPointShare)
            : null;
        DrawRow(group.DefName, group.StuffDefName, label, group.Count, hitPoints);
    }

    private static void DrawRow(string defName, string? stuffName, string label, int count, string? hitPoints)
    {
        Layouter.BeginHorizontal();

        var iconRect = Layouter.Rect(24f, 24f);
        var def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
        if (def != null)
        {
            var stuff = stuffName == null ? null : DefDatabase<ThingDef>.GetNamedSilentFail(stuffName);
            Widgets.DefIcon(iconRect, def, stuff);
        }

        Layouter.Label(label);
        Layouter.Label(count.ToString());
        if (hitPoints != null)
            Layouter.Label(hitPoints);

        Layouter.EndHorizontal();
    }
}

#nullable enable
using Multiplayer.Common.Social;
using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.API;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Persistent;

/// <summary>
/// Cancel entries for pausing dialogs. Each cancel calls the method that the dialog's own Cancel button calls.
/// </summary>
public static class SessionCancel
{
    private static bool tableChecked;

    public static SessionCancelRow RowFor(Session s)
    {
        CheckTable();
        return SessionCancelRules.For(s.GetType().FullName);
    }

    /// <summary>The faction that owns the session, for display only.</summary>
    public static Faction? OwnerOf(Session s)
    {
        Faction? faction = s switch
        {
            MpTradeSession trade => trade.NegotiatorFaction,
            CaravanFormingSession forming => forming.faction,
            TransporterLoading loading => loading.faction,
            CaravanSplittingSession splitting => splitting.Caravan?.Faction,
            RitualSession ritual => ritual.data?.organizer?.Faction ?? MapRouting.OwnerOf(s.Map),
            _ => MapRouting.OwnerOf(s.Map)
        };

        return PlayerFactions.IsReal(faction) ? faction : null;
    }

    public static string MapLabel(Session s) => s.Map?.Parent?.LabelCap ?? "World";

    public static FloatMenuOption? OpenOption(Session s)
    {
        Pawn? pawn = s switch
        {
            MpTradeSession trade => trade.playerNegotiator,
            CaravanSplittingSession splitting => splitting.Caravan?.PawnsListForReading.FirstOrDefault(),
            _ => null
        };

        return s.GetBlockingWindowOptions(new ColonistBar.Entry(pawn, s.Map, -1));
    }

    /// <summary>The sessions that pause time, by the tests the tick rates use.</summary>
    public static IEnumerable<Session> PausingSessions()
    {
        var maps = Find.Maps;

        foreach (var s in Multiplayer.WorldComp.sessionManager.AllSessions)
            if (Pausing(s, null) || maps.Any(m => Pausing(s, m)))
                yield return s;

        foreach (var m in maps)
            foreach (var s in m.MpComp().sessionManager.AllSessions)
                if (Pausing(s, m))
                    yield return s;
    }

    private static bool Pausing(Session s, Map? map)
    {
        try
        {
            return s.IsCurrentlyPausing(map);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Pausing dialogs: {s.GetType().Name} failed: {e}", s.GetType().FullName.GetHashCode());
            return false;
        }
    }

    public static void AskCancel(Session s, string label)
    {
        if (RowFor(s).Entry != SessionCancelEntry.Cancel) return;

        var owner = OwnerOf(s);
        var text = SessionCancelRules.ConfirmText(label, PlayerText.Show(owner?.Name), owner == Multiplayer.RealPlayerFaction);
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(text, () => Send(s), true));
    }

    private static void Send(Session s)
    {
        if (!Multiplayer.ShouldSync || Multiplayer.Client == null) return;
        if (!StillListed(s)) return;

        switch (s)
        {
            case MpTradeSession trade:
                TradingWindow.CancelTradeSession(trade);
                break;
            case CaravanFormingSession forming:
                forming.Cancel();
                break;
            case RitualSession ritual:
                ritual.Remove();
                break;
            case PsychicRitualSession psychicRitual:
                psychicRitual.Remove();
                break;
            case TransporterLoading loading:
                loading.Remove();
                break;
            case MapPortalSession portal:
                portal.Remove();
                break;
        }
    }

    // A join point replaces every session object, so a confirmation opened before it holds a stale one.
    private static bool StillListed(Session s)
    {
        try
        {
            return Multiplayer.game.GetSessions(s.Map).Contains(s);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void CheckTable()
    {
        if (tableChecked) return;
        tableChecked = true;

        foreach (var type in new[]
                 {
                     typeof(MpTradeSession), typeof(CaravanFormingSession), typeof(RitualSession),
                     typeof(PsychicRitualSession), typeof(TransporterLoading), typeof(MapPortalSession)
                 })
        {
            if (SessionCancelRules.For(type.FullName).Entry != SessionCancelEntry.Cancel)
                Log.Error($"SessionCancel: the table has no Cancel entry for {type}.");
        }
    }
}

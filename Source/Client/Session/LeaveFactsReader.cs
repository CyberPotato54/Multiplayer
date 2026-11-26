#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.API;
using Multiplayer.Client.Persistent;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// Reads what keeps moving for the leave list (item 4 part 2) from the game. It reads in the interface only, outside
/// ticks and commands: no Rand, no messages, no letters, and no tick-keyed cache (Caravan.DaysWorthOfFood caches by
/// TicksGame, so the food comes from the static calculator). Each of the four reads fails on its own and leaves its list
/// empty. LeavePath calls it only in a multiplayer session.
/// </summary>
public static class LeaveFactsReader
{
    public static LeaveFacts Read(Faction faction) =>
        new(Caravans(faction), Pods(faction), Away(faction), Sessions(faction));

    private static List<CaravanFact> Caravans(Faction faction)
    {
        var list = new List<CaravanFact>();
        try
        {
            foreach (var c in Find.WorldObjects.Caravans)
            {
                if (c.Faction != faction) continue;
                var destination = c.pather.Moving ? Label(c.pather.Destination) : null;
                list.Add(new CaravanFact(c.Name, destination, DaysWorthOfFoodCalculator.ApproxDaysWorthOfFood(c)));
            }
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Leave list: reading the caravans failed: {e}", 0x4D460210);
            list.Clear();
        }
        return list;
    }

    private static List<PodsFact> Pods(Faction faction)
    {
        var list = new List<PodsFact>();
        try
        {
            foreach (var t in Find.WorldObjects.TravellingTransporters)
            {
                if (t.Faction != faction) continue;
                list.Add(new PodsFact(Label(t.destinationTile)));
            }
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Leave list: reading the transport pods failed: {e}", 0x4D460211);
            list.Clear();
        }
        return list;
    }

    private static List<AwayFact> Away(Faction faction)
    {
        var list = new List<AwayFact>();
        try
        {
            foreach (var map in Find.Maps)
            {
                if (map.ParentFaction == faction) continue;
                var people = 0;
                foreach (var p in map.mapPawns.SpawnedPawnsInFaction(faction))
                    if (p.RaceProps.Humanlike) people++;
                if (people == 0) continue;
                list.Add(new AwayFact(map.Parent?.LabelCap ?? "map " + map.uniqueID, people));
            }
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Leave list: reading the people away failed: {e}", 0x4D460212);
            list.Clear();
        }
        return list;
    }

    private static List<SessionFact> Sessions(Faction faction)
    {
        var list = new List<SessionFact>();
        try
        {
            foreach (var s in Multiplayer.WorldComp.sessionManager.AllSessions)
                AddSession(list, s, faction);
            foreach (var map in Find.Maps)
                foreach (var s in map.MpComp().sessionManager.AllSessions)
                    AddSession(list, s, faction);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Leave list: reading the open sessions failed: {e}", 0x4D460213);
            list.Clear();
        }
        return list;
    }

    private static void AddSession(List<SessionFact> list, Session s, Faction faction)
    {
        if (SessionCancel.OwnerOf(s) != faction) return;
        list.Add(new SessionFact(s.GetType().FullName, SessionCancel.MapLabel(s)));
    }

    private static string Label(PlanetTile tile) =>
        Find.WorldObjects.SettlementAt(tile)?.LabelCap ?? "tile " + tile.tileId;
}

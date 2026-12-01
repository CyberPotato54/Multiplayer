#nullable enable
using Multiplayer.Common.Social;
using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client.Factions;
using Multiplayer.Common;
using Multiplayer.Common.Presence;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// Reads what the Who is on window shows: every player colony, who is on it, where they look, and the clock of its home map.
/// It runs in the interface only and reads saved ticks (a held or unloaded colony is not advanced or ticked). It reads no
/// recounted value and changes no game state; its only state is the session-local time each colony was last seen online.
/// </summary>
public static class PresenceReader
{
    private const int ReadFailedKey = 0x50520001;

    // The real time (Time.realtimeSinceStartup) a player of the colony was last seen online, by faction id. Session local.
    private static readonly Dictionary<int, float> lastSeen = new();

    /// <summary>The source of the last visit of an empty colony. The null source answers nothing.</summary>
    public static IColonyAway Away { get; set; } = new PageColonyAway();

    public static void ResetSession() => lastSeen.Clear();

    /// <summary>How many reads threw. The harness reads it; a read that throws is logged once and gives null.</summary>
    public static int Failures { get; private set; }

    public static PresenceFacts? Read()
    {
        if (Multiplayer.Client == null || Multiplayer.session == null) return null;
        if (!Multiplayer.InInterface) return null;

        try
        {
            return ReadFacts();
        }
        catch (Exception e)
        {
            Failures++;
            Log.ErrorOnce($"Reading who is on failed: {e}", ReadFailedKey);
            return null;
        }
    }

    private static PresenceFacts ReadFacts()
    {
        var spectator = Multiplayer.WorldComp.spectatorFaction;
        var own = Multiplayer.RealPlayerFaction;
        var now = Time.realtimeSinceStartup;
        var colonies = new List<ColonyFacts>();
        var players = Multiplayer.session.players;

        foreach (var faction in Find.FactionManager.AllFactions)
        {
            if (!faction.IsPlayer || faction == spectator) continue;

            // The settlement maps of the colony, the lowest map id first: the first is its home map, as StockView orders them.
            var maps = Find.WorldObjects.Settlements
                .Where(s => s.Faction == faction && s.HasMap)
                .Select(s => s.Map)
                .OrderBy(m => m.uniqueID)
                .ToList();
            var home = maps.FirstOrDefault();

            var online = players
                .Where(p => p.factionId == faction.loadID && !p.IsArbiter)
                .Select(p => new PlayerLook(p.username, p.map == byte.MaxValue ? 255 : p.map))
                .ToList();
            if (online.Count > 0) lastSeen[faction.loadID] = now;

            var homeId = -1;
            var homeUniqueId = -1;
            long ticks = 0;
            byte speed = 0;
            var held = false;
            var date = "";
            if (home != null)
            {
                var comp = home.AsyncTime();
                homeId = home.Index;
                homeUniqueId = home.uniqueID;
                ticks = comp.mapTicks;
                speed = (byte)comp.DesiredTimeSpeed;
                held = HeldMaps.IsHeld(home);
                date = GenDate.DateReadoutStringAt((long)comp.GameStartAbsTickPeek + comp.mapTicks,
                    Find.WorldGrid.LongLatOf(home.Tile));
            }

            string? away = null;
            if (online.Count == 0)
            {
                away = Away.AwayText(faction.loadID);
                if (away == null && lastSeen.TryGetValue(faction.loadID, out var seen))
                    away = PresenceTexts.LeftAgo(PresenceTexts.Ago(TimeSpan.FromSeconds(now - seen)));
            }

            colonies.Add(new ColonyFacts(faction.loadID, ColonyName(faction), Rgb(faction.Color), faction == own, online,
                homeId, maps.Select(m => m.Index).ToList(), ticks, speed, held, date, away, homeUniqueId));
        }

        return new PresenceFacts(Multiplayer.AsyncWorldTime.worldTicks, colonies);
    }

    private static string ColonyName(Faction faction) => PlayerText.Show(faction.Name);

    private static int Rgb(Color c)
    {
        var c32 = (Color32)c;
        return (c32.r << 16) | (c32.g << 8) | c32.b;
    }
}

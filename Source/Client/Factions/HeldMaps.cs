#nullable enable
using System.Collections.Generic;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Util;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The server's offline holds as the simulation sees them (design 6.3). A held map's id is in
/// <c>VisitLinkState.HeldMaps</c>, which only map speed commands write (<c>VisitLinkRules.NoteServerPause</c> on a server
/// pause, <c>NoteResume</c>) and the census prunes of dead maps, all inside commands. The record is saved world state,
/// so a hold is the same on every PC at every tick. Holds exist only in a multifaction game with async time; anywhere
/// else, and with no client or no game, nothing is held.
/// </summary>
public static class HeldMaps
{
    // (map id, def name) pairs already logged. Log state only: nothing in the simulation reads it.
    private static readonly HashSet<(int, string)> logged = new();

    /// <summary>Whether the server holds the map: its <c>uniqueID</c> is in the world's held maps.</summary>
    public static bool IsHeld(Map? map)
    {
        if (map == null || Multiplayer.Client == null) return false;

        // Read through game?: Multiplayer.GameComp and WorldComp throw while game is null
        var game = Multiplayer.game;
        if (game?.gameComp is not { multifaction: true, asyncTime: true }) return false;

        var visitLinks = game.worldComp?.visitLinks;
        return visitLinks != null && visitLinks.State.HeldMaps.Contains(map.uniqueID);
    }

    /// <summary>
    /// HELD-c (design 6.2 rule 3): whether an incident a world-ticked quest fires is dropped. True only in the world
    /// tick and only when the target is a held map or a held caravan (HeldCaravans.IsHeld). Logs one debug line per
    /// target and def. A caravan's key is <c>-(ID + 1)</c>, which cannot meet a map's id.
    /// </summary>
    public static bool SkipsWorldIncident(IncidentDef def, IncidentParms parms)
    {
        if (!AsyncWorldTimeComp.tickingWorld) return false;

        int key;
        string what;
        if (parms?.target is Map map && IsHeld(map))
        {
            key = map.uniqueID;
            what = $"held map {map.uniqueID}";
        }
        else if (parms?.target is Caravan caravan && HeldCaravans.IsHeld(caravan))
        {
            key = -(caravan.ID + 1);
            what = $"held caravan {caravan.ID}";
        }
        else
            return false;

        if (logged.Add((key, def?.defName ?? "")))
            MpLog.Debug($"Dropped the world incident {def?.defName} at {what}");

        return true;
    }
}

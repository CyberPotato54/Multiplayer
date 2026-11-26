#nullable enable
using System.Collections.Generic;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Util;
using RimWorld;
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
    /// tick and only when the target is a held map. Logs one debug line per map and def.
    /// </summary>
    public static bool SkipsWorldIncident(IncidentDef def, IncidentParms parms)
    {
        if (!AsyncWorldTimeComp.tickingWorld) return false;
        if (parms?.target is not Map map || !IsHeld(map)) return false;

        if (logged.Add((map.uniqueID, def?.defName ?? "")))
            MpLog.Debug($"Dropped the world incident {def?.defName} at held map {map.uniqueID}");

        return true;
    }
}

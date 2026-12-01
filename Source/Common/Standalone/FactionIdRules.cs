using System;

namespace Multiplayer.Common;

public enum FactionIdVerdict : byte { Known, New, TooHigh }

/// <summary>
/// Which faction ids a standalone server lets a player move into (v0.1.2 B2). The server has no list of the world's
/// factions, so a colony that was just created is an id it has never seen. An unknown id is accepted as a new colony
/// only up to MaxNewIdGap above the highest id the server knows. The caller refuses a negative id before this.
/// </summary>
public static class FactionIdRules
{
    /// <summary>How far above the highest known id a new colony's id may be. The world's id counter also numbers temporary factions.</summary>
    public const int MaxNewIdGap = 100000;

    /// <summary>
    /// True for the host and spectator factions, the faction of any player other than mover, a colony of the faction
    /// memory that has a member, and the faction of a map in the map ownership table.
    /// </summary>
    public static bool IsKnown(MultiplayerServer server, ServerPlayer mover, int factionId)
    {
        var world = server.worldData;
        if (factionId == world.hostFactionId || factionId == world.spectatorFactionId) return true;
        foreach (var p in server.playerManager.Players)
            if (p != mover && p.FactionId == factionId) return true;
        if (server.factionMemory?.IsKnown(factionId, world.hostFactionId, world.spectatorFactionId) == true) return true;
        return server.offlinePolicy is { } offline && offline.Owners.MapsOf(factionId).Count > 0;
    }

    /// <summary>The highest id among the same sources as IsKnown, plus every colony id of the faction memory.</summary>
    public static long HighestKnown(MultiplayerServer server, ServerPlayer mover)
    {
        var world = server.worldData;
        long high = Math.Max(world.hostFactionId, world.spectatorFactionId);
        foreach (var p in server.playerManager.Players)
            if (p != mover && p.FactionId > high) high = p.FactionId;
        if (server.factionMemory is { } memory)
            foreach (var id in memory.FactionIds)
                if (id > high) high = id;
        if (server.offlinePolicy is { } offline)
            foreach (var id in offline.Owners.Factions)
                if (id > high) high = id;
        return high;
    }

    public static FactionIdVerdict Judge(MultiplayerServer server, ServerPlayer mover, int factionId)
    {
        if (IsKnown(server, mover, factionId)) return FactionIdVerdict.Known;
        return factionId <= HighestKnown(server, mover) + MaxNewIdGap ? FactionIdVerdict.New : FactionIdVerdict.TooHigh;
    }
}

using System;

namespace Multiplayer.Common;

public enum FactionIdVerdict : byte { Known, New, TooHigh, NotPlayer, Stale }

/// <summary>
/// Which faction ids a standalone server lets a player move into (v0.1.2 B2). The server has no list of the world's
/// factions, so a colony that was just created is an id it has never seen. Without a faction list, an unknown id is
/// accepted as a new colony only up to MaxNewIdGap above the highest id the server knows. With the list of the last
/// join point (v0.1.3), a listed NPC faction and an id below the world's counter that is not listed are refused, and a
/// new colony is an id from the counter up to MaxNewIdGapFromCounter above it. The caller refuses a negative id before
/// this.
/// </summary>
public static class FactionIdRules
{
    /// <summary>How far above the highest known id a new colony's id may be. The world's id counter also numbers temporary factions.</summary>
    public const int MaxNewIdGap = 100000;

    /// <summary>How far above the join point's id counter a new colony's id may be. Few factions are made between two join points.</summary>
    public const int MaxNewIdGapFromCounter = 10000;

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

    /// <summary>
    /// True when the join point list holds the faction and says it is no player faction. No list: false. The host and
    /// spectator factions are never NPC factions, whatever the list says (and whatever hostFactionId is when info.xml was unreadable).
    /// </summary>
    public static bool IsListedNpc(MultiplayerServer server, int factionId) =>
        factionId != server.worldData.hostFactionId && factionId != server.worldData.spectatorFactionId &&
        server.worldData.factionList is { } list && list.IsPlayerById.TryGetValue(factionId, out var isPlayer) && !isPlayer;

    /// <summary>
    /// True when the server knows the faction as a colony from a source that no player's own move can create: the host
    /// or spectator faction, a faction that holds a map an admin assigned or a vouched member claimed, or a faction memory colony with a member
    /// that an admin or the console recorded. A join point list comes from one client, so it never demotes a player in
    /// such a faction and never changes the memory of it. The factions of other connected players, a claim by a player's own
    /// move, and the moves the join point limiter noted are no record: a forged move writes all three.
    /// </summary>
    public static bool IsServerKnownColony(MultiplayerServer server, int factionId)
    {
        var world = server.worldData;
        if (factionId == world.hostFactionId || factionId == world.spectatorFactionId) return true;
        var memory = server.factionMemory;
        if (server.offlinePolicy is { } offline &&
            offline.Owners.HasTrustedMap(factionId, key => memory?.IsVouchedMember(key, factionId) == true))
            return true;
        return memory?.IsVouched(factionId) == true;
    }

    /// <summary>A faction the list calls an NPC faction and the server has no record of as a colony: the list's word is taken.</summary>
    public static bool IsHeldNpc(MultiplayerServer server, int factionId) =>
        IsListedNpc(server, factionId) && !IsServerKnownColony(server, factionId);

    public static FactionIdVerdict Judge(MultiplayerServer server, ServerPlayer mover, int factionId)
    {
        // The list's word comes first: a faction memory entry or a held player's id never makes an NPC faction known
        // (the host and spectator factions are exempt, as in IsListedNpc).
        if (IsHeldNpc(server, factionId)) return FactionIdVerdict.NotPlayer;
        if (IsKnown(server, mover, factionId)) return FactionIdVerdict.Known;
        if (server.worldData.factionList is { } list)
        {
            if (list.IsPlayerById.TryGetValue(factionId, out var isPlayer))
                return isPlayer ? FactionIdVerdict.Known : FactionIdVerdict.NotPlayer;
            if (factionId < list.NextId) return FactionIdVerdict.Stale;
            return factionId <= (long)list.NextId + MaxNewIdGapFromCounter ? FactionIdVerdict.New : FactionIdVerdict.TooHigh;
        }

        return factionId <= HighestKnown(server, mover) + MaxNewIdGap ? FactionIdVerdict.New : FactionIdVerdict.TooHigh;
    }
}

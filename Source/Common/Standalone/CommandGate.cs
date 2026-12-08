using System;
using System.Collections.Generic;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

/// <summary>
/// The command rules G1, G3 and G4 of a standalone server: what a client may send as a command, checked before the
/// command is stored or relayed. The map id rule G2 lives in <see cref="CommandHandler"/>. Built by the lag policy.
/// </summary>
public sealed class CommandGate
{
    public const int RefusalLogSeconds = 10;

    private sealed class LiveScan
    {
        public List<byte[]>? List;
        public int Scanned;
        public bool Found;
    }

    private readonly MultiplayerServer server;
    private readonly Func<long> seconds;
    private readonly Dictionary<int, long> lastRefusalLog = [];
    private readonly Dictionary<int, LiveScan> scans = [];

    public CommandGate(MultiplayerServer server, Func<long> seconds)
    {
        this.server = server;
        this.seconds = seconds;
    }

    /// <summary>
    /// True when the command may go on. A command that passes the rules also takes from the player's command budget
    /// (final sweep M-4). A refusal logs L410, at most once per player per 10 s; with it, a player over the budget,
    /// waiting for a drift reload or sending to a held colony is told.
    /// </summary>
    public bool Admit(ServerPlayer p, CommandType type, int mapId, byte[] data, out string reason)
    {
        reason = Check(p, type, data);

        // A player whose game differs from the reference waits for a reload (DriftHealer). Its orders come from a
        // diverged world and may name things the others do not have, so the server drops them. A dropped order is never
        // stamped, so no client runs it. The small commands that every client runs the same way still pass.
        // This is a deny list of three types: a type that G1 allows later passes the hold until it is added here. The
        // test DriftHealGateTest.EveryCommandType_HasADecidedOutcome fails for a new type until someone decides.
        var driftHeld = reason.Length == 0 && (type is CommandType.Sync or CommandType.Designator or CommandType.DebugTools) &&
                        server.driftHealer.IsHeld(p);
        if (driftHeld)
            reason = DriftHealTexts.ReasonHeld;

        var heldOwner = reason.Length == 0 ? HeldOwnerOf(p, type, mapId) : null;
        if (heldOwner is { } owner)
            reason = LagTexts.ReasonHeldMap(mapId, owner);

        // A refused command spends no budget, so the budget check comes after every rule.
        if (reason.Length == 0 && !p.traffic.TakeCommand(data.Length))
            reason = LagTexts.ReasonOverBudget;
        if (reason.Length == 0) return true;

        var now = seconds();
        if (!lastRefusalLog.TryGetValue(p.id, out var last) || now - last >= RefusalLogSeconds)
        {
            lastRefusalLog[p.id] = now;
            var typeText = Enum.IsDefined(typeof(CommandType), type) ? type.ToString() : ((byte)type).ToString();
            ServerLog.Log(LagTexts.L410(typeText, p.Username, reason));
            if (heldOwner is { } colony)
                p.SendMsg(LagTexts.HeldMapRefused(ColonyLabel.Of(server, colony)));
            else if (driftHeld)
                p.SendMsg(DriftHealTexts.HoldNotice);
            else if (ReferenceEquals(reason, LagTexts.ReasonOverBudget))
                p.SendMsg(LagTexts.OverBudgetNotice);
        }

        return false;
    }

    /// <summary>
    /// G5 (final sweep M-3, SEC1 N1): with factions = "Owned", a player's order or designation for a map that the
    /// console or an admin assigned to another colony waits for nobody while that colony is held: it is refused. A held
    /// colony's maps are paused and none of its players is in the game. Every other map stays open to every player,
    /// because a colony's visitors give orders on the map they visit. A claim is a client's report, so only an
    /// assignment counts. Admins and the colony's own members keep their powers. Returns the owning colony when the
    /// command is refused.
    /// </summary>
    private int? HeldOwnerOf(ServerPlayer p, CommandType type, int mapId)
    {
        if (type is not (CommandType.Sync or CommandType.Designator) || mapId < 0 || p.IsAdmin) return null;
        if (server.factionMemory is not { Mode: FactionMemoryMode.Owned } memory) return null;
        if (server.offlinePolicy is not { } offline) return null;
        if (offline.Owners.Get(mapId) is not { State: ClaimState.Assigned } claim) return null;
        if (claim.Faction == p.FactionId || !offline.IsColonyHeld(claim.Faction)) return null;
        // A member of the colony, in another faction for now or back in the game before the hold is lifted.
        if (p.Identity is { } identity && memory.IsMember(identity.Key, claim.Faction)) return null;
        return claim.Faction;
    }

    /// <summary>
    /// The command types only the server sends. G1 refuses them from a client on a standalone server, and
    /// ServerPlayingState.HandleClientCommand drops them in a hosted game, which has no gate.
    /// </summary>
    public static bool IsServerOnly(CommandType type) =>
        type is CommandType.PauseAll or CommandType.CreateJoinPoint or CommandType.InitPlayerData
            or CommandType.UnsafeActions or CommandType.Sitters;

    private static string Check(ServerPlayer p, CommandType type, byte[] data)
    {
        // G1: an allow list of what a client sends.
        // Adding a type here also decides the drift hold in Admit (a deny list of Sync, Designator and DebugTools).
        switch (type)
        {
            case CommandType.Sync:
            case CommandType.DebugTools:
            case CommandType.Designator:
            case CommandType.PlayerCount:
            case CommandType.MapTimeSpeed:
            case CommandType.GlobalTimeSpeed:
            case CommandType.TimeSpeedVote:
                break;
            case var _ when IsServerOnly(type):
                return LagTexts.ReasonServerOnly;
            default:
                return LagTexts.ReasonUnknownType((byte)type);
        }

        // G4: the time values.
        if (type is CommandType.MapTimeSpeed or CommandType.GlobalTimeSpeed)
        {
            if (data.Length != 1) return LagTexts.ReasonWrongLength;
            if (data[0] > 4) return LagTexts.ReasonSpeedRange(data[0]);
        }
        else if (type == CommandType.TimeSpeedVote)
        {
            if (data.Length != 5) return LagTexts.ReasonWrongLength;
            if (data[0] > (byte)TimeVote.ResetGlobal) return LagTexts.ReasonVoteRange(data[0]);
            // G3
            if (data[0] is (byte)TimeVote.ResetTickable or (byte)TimeVote.ResetGlobal && !p.IsAdmin)
                return LagTexts.ReasonAdminReset;
        }

        return "";
    }

    public bool IsKnownMap(int mapId) => server.commands.IsKnownMapId(mapId);

    /// <summary>A key of mapData, or a map whose command list holds a command that a player sent.</summary>
    public bool IsLiveMap(int mapId)
    {
        var world = server.worldData;
        if (world.mapData.ContainsKey(mapId)) return true;
        if (!world.mapCmds.TryGetValue(mapId, out var list))
        {
            scans.Remove(mapId);
            return false;
        }

        if (!scans.TryGetValue(mapId, out var scan) || !ReferenceEquals(scan.List, list) || scan.Scanned > list.Count)
            scans[mapId] = scan = new LiveScan { List = list };
        while (!scan.Found && scan.Scanned < list.Count)
        {
            var cmd = ScheduledCommand.Deserialize(new ByteReader(list[scan.Scanned++]));
            if (cmd.playerId != ScheduledCommand.NoPlayer) scan.Found = true;
        }

        return scan.Found;
    }
}

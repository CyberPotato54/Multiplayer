using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common
{
    public class CommandHandler
    {
        private MultiplayerServer server;

        public int SentCmds { get; private set; }

        // On a standalone server, how many map ids that are neither the world nor a map in the last join point's save
        // may receive commands until the next join point.
        public const int MaxUnsavedMapIds = 16;

        // On a standalone server, how many new map ids one account may introduce between two join points.
        public const int MaxNewMapIdsPerAccount = 4;

        // The per-account counts and the players who had R38, valid for the command log object they were counted
        // under: a join point replaces worldData.mapCmds and a load builds a new one.
        private object? shareOwner;
        private readonly Dictionary<string, int> newIdsPerAccount = new();
        private readonly HashSet<int> refusalNoticed = new();

        // Each player is told once per reason that a dev-mode command was refused (#1004), so a held key or a looping mod
        // cannot fill the chat. The set is small: players times two reasons.
        private readonly HashSet<(int Player, bool HostOnly)> devRefusalNoticed = new();

        // The most data a command can carry and still be relayed in one Server_Command packet, whose fields before the
        // data take 17 bytes (type, ticks, faction, map and player).
        public const int MaxRelayedDataLength = ConnectionBase.MaxSinglePacketSize - 17;

        public CommandHandler(MultiplayerServer server)
        {
            this.server = server;
        }

        public void Send(CommandType cmdType, int factionId, int mapId, byte[] data, ServerPlayer? sourcePlayer = null, ServerPlayer? fauxSource = null)
        {
            server.CheckServerThread();

            // policy
            if (sourcePlayer != null)
            {
                bool debugCmd =
                    cmdType == CommandType.DebugTools ||
                    cmdType == CommandType.Sync && server.InitData!.DebugOnlySyncCmds.Contains(BitConverter.ToInt32(data, 0));
                if (debugCmd && !RequireDevModeOrNotify(sourcePlayer))
                    return;

                bool hostOnly = cmdType == CommandType.Sync && server.InitData!.HostOnlySyncCmds.Contains(BitConverter.ToInt32(data, 0));
                if (hostOnly && !sourcePlayer.IsAdmin)
                    return;

                if (cmdType is CommandType.MapTimeSpeed or CommandType.GlobalTimeSpeed or CommandType.TimeSpeedVote &&
                    !TimeControlPolicy.Allows(server, sourcePlayer, cmdType, mapId, data, out var denial))
                {
                    if (server.IsStandaloneServer)
                        TimeControlPolicy.Refuse(server, sourcePlayer, cmdType, mapId, denial, data);
                    return;
                }

                // Every map id gets its own command file on a standalone server, rewritten at every save, so a player
                // cannot make up map ids without limit. A refused command is neither stored nor relayed.
                if (server.IsStandaloneServer && !AcceptsMapId(mapId, sourcePlayer))
                {
                    if (mapId >= 0 && refusalNoticed.Add(sourcePlayer.id))
                        sourcePlayer.SendMsg(LagTexts.NewMapRefused(mapId));
                    if (!sourcePlayer.mapIdRefusalLogged)
                    {
                        sourcePlayer.mapIdRefusalLogged = true;
                        ServerLog.Error($"Refused a command from {sourcePlayer.Username} for map {mapId}: the server " +
                                        "does not hold that map and takes no more new map ids before the next join " +
                                        "point. Later refusals for this player are not logged.");
                    }
                    return;
                }

                // A command too big to relay would be stored, reach no player and still be replayed by every later
                // joiner. It is refused before it is stored, and its sender is dropped as for a malformed packet.
                if (server.IsStandaloneServer && data.Length > MaxRelayedDataLength)
                    throw new PacketReadException($"Command {cmdType} with {data.Length} bytes of data is too big " +
                                                  $"to relay (at most {MaxRelayedDataLength})");
            }

            var cmd = new ScheduledCommand(
                cmdType,
                server.gameTimer,
                factionId,
                mapId,
                sourcePlayer?.id ?? fauxSource?.id ?? ScheduledCommand.NoPlayer,
                data)
            {
                order = NextOrder()
            };
            byte[] toSave = ScheduledCommand.Serialize(cmd);

            // todo cull target players if not global
            server.worldData.mapCmds.GetOrAddNew(mapId).Add(toSave);
            server.worldData.tmpMapCmds?.GetOrAddNew(mapId).Add(toSave);

            if (server.CanUseStandaloneMapStreaming(mapId))
            {
                var serialized = ServerCommandPacket.From(cmd).Serialize();
                foreach (var player in server.PlayingPlayers)
                {
                    if (!player.hasReportedCurrentMap || player.currentMapId < 0 || player.currentMapId == mapId)
                        player.conn.Send(serialized, true);
                }
            }
            else
            {
                server.SendToPlaying(ServerCommandPacket.From(cmd));
            }

            SentCmds++;
        }

        /// <summary>
        /// Adds a command to the log of the join point being created, and to nothing else: it is not sent, and the log
        /// that the running join point replaces does not hold it. Its tick and position are those of a command sent now,
        /// so it runs first for a joiner. Only the start of a join point calls this, before any later command is stored.
        /// </summary>
        public void AddToJoinPointLog(CommandType cmdType, int factionId, int mapId, byte[] data)
        {
            server.CheckServerThread();
            var tmp = server.worldData.tmpMapCmds ?? throw new InvalidOperationException("No join point is being created");
            var cmd = new ScheduledCommand(cmdType, server.gameTimer, factionId, mapId, ScheduledCommand.NoPlayer, data)
            {
                order = NextOrder()
            };
            tmp.GetOrAddNew(mapId).Add(ScheduledCommand.Serialize(cmd));
        }

        // The send position of the next stored command (ScheduledCommand.order). It only grows. When the log object
        // changes (a join point swaps in tmpMapCmds, a load fills a new one) or after ContinueOrderAfterLoad, it is
        // raised past the newest position the log holds: a server that loads stored command files starts at 0 and
        // must continue after them. Each list is in send order, so its last command holds its newest position.
        private object? orderOwner;
        private long nextOrder;

        private long NextOrder()
        {
            var log = server.worldData.mapCmds;
            if (!ReferenceEquals(orderOwner, log))
            {
                orderOwner = log;
                foreach (var list in log.Values)
                    if (list.Count > 0)
                        nextOrder = Math.Max(nextOrder, OrderOf(list[list.Count - 1]) + 1);
            }

            return nextOrder++;
        }

        private static long OrderOf(byte[] stored)
        {
            try { return ScheduledCommand.Deserialize(new ByteReader(stored)).order; }
            catch (Exception) { return ScheduledCommand.NoOrder; }
        }

        /// <summary>StandalonePersistence.LoadInto fills the log in place; the next command continues after it.</summary>
        public void ContinueOrderAfterLoad() => orderOwner = null;

        public void PauseAll()
        {
            if (server.settings.timeControl == TimeControl.LowestWins)
                Send(
                    CommandType.TimeSpeedVote,
                    ScheduledCommand.NoFaction,
                    ScheduledCommand.Global,
                    ByteWriter.GetBytes(TimeVote.ResetGlobal, -1)
                );
            else
                Send(
                    CommandType.PauseAll,
                    ScheduledCommand.NoFaction,
                    ScheduledCommand.Global,
                    Array.Empty<byte>()
                );
        }

        /// <summary>
        /// CanUseDevMode, and a chat line to the refused player that says why, once per player and reason (upstream #1004).
        /// The line names the setting that refused: dev mode off, or on for admins only.
        /// </summary>
        public bool RequireDevModeOrNotify(ServerPlayer player)
        {
            if (CanUseDevMode(player)) return true;

            var hostOnly = server.settings.debugMode;
            if (devRefusalNoticed.Add((player.id, hostOnly)))
                player.SendMsg(hostOnly ? LagTexts.DevModeHostOnly : LagTexts.DevModeDisabled);
            return false;
        }

        // The world; a map in the last join point's save; a map id that already has commands (a map created since the
        // last join point, also one restored from its command file after a restart); or a new map id while fewer than
        // MaxUnsavedMapIds such ids have commands and the sender's account has introduced fewer than
        // MaxNewMapIdsPerAccount since the last join point. A join point resets both counts, as it replaces mapData and
        // mapCmds.
        private bool AcceptsMapId(int mapId, ServerPlayer source)
        {
            var world = server.worldData;
            if (!ReferenceEquals(shareOwner, world.mapCmds))
            {
                shareOwner = world.mapCmds;
                newIdsPerAccount.Clear();
                refusalNoticed.Clear();
            }

            if (mapId == ScheduledCommand.Global) return true;
            if (mapId < 0) return false;
            if (IsKnownMapId(mapId)) return true;
            if (world.mapCmds.Keys.Count(k => k != ScheduledCommand.Global && !world.mapData.ContainsKey(k)) >=
                MaxUnsavedMapIds)
                return false;
            var account = JoinPointRequestLimiter.IssuerKey(source);
            newIdsPerAccount.TryGetValue(account, out var used);
            if (used >= MaxNewMapIdsPerAccount) return false;
            newIdsPerAccount[account] = used + 1;
            ServerLog.Detail(LagTexts.L424(source.Username, mapId));
            return true;
        }

        /// <summary>The world, a map in the last join point's save, or a map id that has a command list.</summary>
        public bool IsKnownMapId(int mapId) =>
            mapId == ScheduledCommand.Global || server.worldData.mapData.ContainsKey(mapId) ||
            server.worldData.mapCmds.ContainsKey(mapId);

        public bool CanUseDevMode(ServerPlayer player) =>
            server.settings.debugMode && server.settings.devModeScope switch
            {
                DevModeScope.Everyone => true,
                DevModeScope.HostOnly => player.IsAdmin
            };
    }
}

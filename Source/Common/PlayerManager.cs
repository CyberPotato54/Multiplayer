using System.Collections.Generic;
using System.Linq;
using System.Net;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common
{
    public class PlayerManager
    {
        private MultiplayerServer server;

        /// New connections one source may open: a burst, then a refill each second. Through playit every player
        /// arrives from one source address, so the limit is far above what friends need and only stops a flood; the
        /// waiting room below decides which connections stay.
        public const int ConnectBurst = 16, ConnectsPerSecond = 8, MaxConnectSources = 4096;
        // Connections left per source; a source back at the full burst has no entry. A token is taken only for a
        // connection that is let in. A full table makes room by dropping the entry added first, so it never refuses a
        // source for being new. connectOrder holds the keys in the order they were added; a key whose entry is gone
        // is skipped when met, so each drop costs O(1) amortized.
        private readonly Dictionary<object, int> connectTokens = new();
        private readonly Queue<object> connectOrder = new();

        /// Standalone server: connections that have not logged in (pending) hold no player slot. At most
        /// MaxPendingConnections wait at once. A new connection then closes a silent one (its client has sent no
        /// protocol packet) that waited SilentGraceSeconds; a game client sends that packet at once. Only when there is
        /// none does it close a connection at the login window that waited LoginWindowGraceSeconds. Either way it takes
        /// the connection from the source that holds the most waiting connections, the one that waited longest
        /// there. Otherwise the new connection is refused.
        ///
        /// The protocol packet is public, so a stranger's connection at the login window looks like a friend's
        /// until it sends a password. The room is sized against the rate of one address: in LoginWindowGraceSeconds
        /// one address opens at most ConnectBurst + ConnectsPerSecond * grace = 256 connections, half the room, so a
        /// flood from one address, the tunnel's included, always leaves a connection old enough to close, and the
        /// flood's own connections go first.
        ///
        /// 512 waiting connections cost about 10 MB: each is a LiteNetLib peer with one reliable channel (a few KB
        /// of window arrays and an MTU buffer), a ServerPlayer, its connection and traffic buckets. A waiting
        /// connection's packets (protocol and name) may not come in fragments, so it holds no reassembly buffer. That
        /// is about 1% of the 1 GiB container.
        public const int MaxPendingConnections = 512, SilentGraceSeconds = 1, LoginWindowGraceSeconds = 30;

        public const string PendingClosedText =
            "The server closed this connection because too many connections were waiting to log in. Join again.";

        public const string RejoinRefusedText =
            "The server refused your rejoin because you asked for one again so soon. Join the server again.";

        public List<ServerPlayer> Players { get; } = new();

        public IEnumerable<ServerPlayer> JoinedPlayers => Players.Where(p => p.HasJoined);
        public IEnumerable<ServerPlayer> PlayingPlayers => Players.Where(p => p.IsPlaying);

        /// The log of the connection and abuse limits, a few lines a minute.
        public LimitLog LimitLog { get; } = new();

        /// The limits on guesses at the shared server password (final sweep L-12).
        public SharedPasswordGate SharedPassword { get; }

        /// Seconds counted by OnSecond.
        public long Seconds { get; private set; }

        public PlayerManager(MultiplayerServer server)
        {
            this.server = server;
            SharedPassword = new SharedPasswordGate(LimitLog);
        }

        public void SendLatencies() =>
            server.SendToPlaying(
                ServerPlayerListPacket.Latencies(JoinedPlayers.Select(p => p.LatencyPacket())));

        private static bool IsPending(ServerPlayer p) => p.conn.username == null && !p.IsArbiter;

        // A standalone server counts the logged-in players, so idle connections cannot fill the slots (final sweep
        // H-2). A hosted game counts every connection, as upstream does.
        private int SlotsTaken() => server.IsStandaloneServer
            ? Players.Count(p => !p.IsArbiter && p.conn.username != null)
            : Players.Count(p => !p.IsArbiter);

        // id can be an IPAddress or CSteamID
        public MpDisconnectReason? OnPreConnect(object id)
        {
            if (server.FullyStarted is false && !server.BootstrapMode)
                return MpDisconnectReason.ServerStarting;

            if (id is IPAddress addr && IPAddress.IsLoopback(addr))
                return null;

            if (server.settings.maxPlayers > 0 && SlotsTaken() >= server.settings.maxPlayers)
                return MpDisconnectReason.ServerFull;

            if (connectTokens.TryGetValue(id, out var left) && left <= 0)
            {
                if (server.IsStandaloneServer)
                    LimitLog.Line($"Refused a connection from {id}: the address opened more than {ConnectBurst} " +
                                  $"connections at once, or more than {ConnectsPerSecond} a second.");
                return MpDisconnectReason.Throttled;
            }

            if (server.IsStandaloneServer && Players.Count(IsPending) >= MaxPendingConnections &&
                !ClosePendingUnderPressure())
            {
                LimitLog.Line($"Refused a connection from {id}: {MaxPendingConnections} connections are waiting to " +
                              "log in, and none of them has waited long enough to be closed.");
                return MpDisconnectReason.Throttled;
            }

            TakeConnectToken(id);
            return null;
        }

        private void TakeConnectToken(object id)
        {
            if (!connectTokens.TryGetValue(id, out var left))
            {
                while (connectTokens.Count >= MaxConnectSources && connectOrder.Count > 0)
                    connectTokens.Remove(connectOrder.Dequeue());
                connectOrder.Enqueue(id);
                left = ConnectBurst;
            }

            connectTokens[id] = left - 1;
        }

        private static string SourceOf(ServerPlayer p) => p.conn.RemoteAddress ?? "";

        // A silent connection first, then one at the login window. Within each: a source without a logged-in player
        // before one with, the source holding the most waiting connections, and there the one that waited longest.
        // The logged-in rule protects a group on direct connections; behind the tunnel every connection shares one
        // source, so there it changes nothing.
        private bool ClosePendingUnderPressure()
        {
            const int t = MultiplayerServer.NetTicksPerSecond;
            var waitingBySource = Players.Where(IsPending).GroupBy(SourceOf).ToDictionary(g => g.Key, g => g.Count());
            var playingFrom = new HashSet<string>(Players.Where(p => !IsPending(p) && !p.IsArbiter).Select(SourceOf));
            var victim =
                PendingToClose(p => !p.protocolAccepted, server.NetTimer - SilentGraceSeconds * t, waitingBySource,
                    playingFrom) ??
                PendingToClose(p => p.protocolAccepted, server.NetTimer - LoginWindowGraceSeconds * t, waitingBySource,
                    playingFrom);
            if (victim == null) return false;

            var where = victim.protocolAccepted ? "at the login window" : "silent";
            LimitLog.Line($"Closed {victim.conn}: {MaxPendingConnections} connections were waiting to log in, and " +
                          $"its address held {waitingBySource[SourceOf(victim)]} of them ({where}).");
            victim.Disconnect(PendingClosedText);
            return true;
        }

        private ServerPlayer? PendingToClose(System.Func<ServerPlayer, bool> kind, int connectedBy,
            Dictionary<string, int> waitingBySource, HashSet<string> playingFrom) =>
            Players.Where(p => IsPending(p) && kind(p) && p.connectedAtNetTimer <= connectedBy)
                .OrderBy(p => playingFrom.Contains(SourceOf(p)))
                .ThenByDescending(p => waitingBySource[SourceOf(p)])
                .ThenBy(p => p.connectedAtNetTimer)
                .FirstOrDefault();

        /// <summary>
        /// Standalone server: a login takes a player slot here. Refuses it with ServerFull when maxPlayers others are
        /// logged in already. False when the player was refused and disconnected.
        /// </summary>
        public bool AdmitLogin(ServerPlayer player)
        {
            player.loggedInAtNetTimer = server.NetTimer;
            if (!server.IsStandaloneServer || server.settings.maxPlayers <= 0) return true;

            var others = Players.Count(p => p != player && !p.IsArbiter && p.conn.username != null);
            if (others < server.settings.maxPlayers) return true;

            LimitLog.Line($"Refused the login of {player.Username}: the server is full ({server.settings.maxPlayers} " +
                          "players).");
            player.Disconnect(MpDisconnectReason.ServerFull);
            return false;
        }

        /// <summary>
        /// Standalone server: a rejoin sends the whole world. A connection may rejoin once per
        /// PlayerTraffic.RejoinMinSeconds, and not while the world it was sent last is still queued. A refused rejoin
        /// closes the connection, since the client has left its game to wait for the world. False when refused.
        /// </summary>
        public bool AdmitRejoin(ServerPlayer player)
        {
            if (!server.IsStandaloneServer) return true;

            var traffic = player.traffic;
            string? reason = null;
            if (player.conn.QueuedReliablePackets > PlayerTraffic.WorldQueuedPackets)
                reason = "the world it was sent last is still on its way";
            else if (traffic.LastRejoinAt is { } last && Seconds - last < PlayerTraffic.RejoinMinSeconds)
                reason = $"it rejoined {Seconds - last} seconds ago (at most once every " +
                         $"{PlayerTraffic.RejoinMinSeconds} seconds)";

            if (reason == null)
            {
                traffic.LastRejoinAt = Seconds;
                return true;
            }

            LimitLog.Line($"Refused a rejoin of {player.Username}: {reason}. The connection is closed.");
            player.Disconnect(RejoinRefusedText);
            return false;
        }

        /// <summary>
        /// Standalone server: true when the player's relayed packet of this kind is within its budget. An
        /// over-budget packet is dropped and logged at most once a minute per player and kind.
        /// </summary>
        public bool AdmitRelay(ServerPlayer player, Relay relay)
        {
            if (!server.IsStandaloneServer) return true;

            var traffic = player.traffic;
            var bucket = traffic.BucketOf(relay);
            if (bucket.TryTake()) return true;

            if (traffic.ShouldLog(relay, Seconds))
                LimitLog.Line($"Dropped {relay} packets from {player.Username}: more than {bucket.Capacity} at once, " +
                              $"then {bucket.RefillPerSecond} a second.");
            return false;
        }

        /// Called once a second from the net loop: refills the budgets and counts the minute of the limit logs.
        public void OnSecond()
        {
            Seconds++;

            foreach (var id in connectTokens.Keys.ToList())
            {
                var left = connectTokens[id] + ConnectsPerSecond;
                if (left >= ConnectBurst) connectTokens.Remove(id);
                else connectTokens[id] = left;
            }

            // Keys whose entries are gone stay in the queue until met; keep it to the live keys once a second.
            if (connectOrder.Count > connectTokens.Count)
            {
                var live = connectOrder.Where(connectTokens.ContainsKey).Distinct().ToList();
                connectOrder.Clear();
                foreach (var id in live) connectOrder.Enqueue(id);
            }

            foreach (var player in Players)
                player.traffic.OnSecond();

            SharedPassword.OnSecond();
            LimitLog.OnSecond();
        }

        private int nextPlayerId;

        public ServerPlayer OnConnected(ConnectionBase conn)
        {
            if (conn.serverPlayer != null)
                ServerLog.Error($"Connection {conn} already has a server player");

            conn.serverPlayer = new ServerPlayer(nextPlayerId++, conn);
            conn.serverPlayer.connectedAtNetTimer = server.NetTimer;
            conn.serverPlayer.loggedInAtNetTimer = server.NetTimer;
            Players.Add(conn.serverPlayer);
            ServerLog.Log($"New connection: {conn}");

            return conn.serverPlayer;
        }

        /// A connection whose client has not sent a protocol the server accepts is closed after this many seconds. A
        /// game client sends it at once.
        public const int HandshakeTimeoutSeconds = 20;

        /// A connection at the login window (the protocol was accepted) is closed after this many seconds without a
        /// login. A friend may be typing a password, or setting one up.
        public const int UnauthenticatedTimeoutSeconds = 180;

        /// A login that is still in the Joining state after this many seconds is closed. A joiner may sit at the mod
        /// window for a while; a slot is not held for good.
        public const int JoiningTimeoutSeconds = 300;

        // Why the connection is overdue, or null.
        private static string? Overdue(ServerPlayer player, int netTimer)
        {
            const int t = MultiplayerServer.NetTicksPerSecond;
            if (player.conn.username == null)
            {
                var waited = netTimer - player.connectedAtNetTimer;
                if (!player.protocolAccepted && waited >= HandshakeTimeoutSeconds * t)
                    return $"no login within {HandshakeTimeoutSeconds} seconds (no protocol packet)";
                return waited >= UnauthenticatedTimeoutSeconds * t
                    ? $"no login within {UnauthenticatedTimeoutSeconds} seconds"
                    : null;
            }

            if (player.conn.State == ConnectionStateEnum.ServerJoining &&
                netTimer - player.loggedInAtNetTimer >= JoiningTimeoutSeconds * t)
                return $"still joining {JoiningTimeoutSeconds} seconds after the login";

            return null;
        }

        public void DropUnauthenticated(int netTimer)
        {
            if (!server.IsStandaloneServer) return;

            foreach (var player in Players.ToList())
            {
                if (Overdue(player, netTimer) is not { } reason) continue;

                try
                {
                    LimitLog.Line($"Disconnected {player.conn}: {reason}.");
                    player.Disconnect(MpDisconnectReason.Generic);
                }
                catch (System.Exception e)
                {
                    ServerLog.Error($"Exception dropping unauthenticated connection {player.conn}: {e}");
                }
            }
        }

        public void SetDisconnected(ConnectionBase conn, MpDisconnectReason reason)
        {
            if (conn.State == ConnectionStateEnum.Disconnected) return;
            server.CheckServerThread();

            // OnDisconnect resumes a joiner asked for the init data with null. Marked dead first, it stops there; still
            // alive, it would ask again on the connection that is going away, and nobody else could join until a
            // restart, since nothing would ever answer that request.
            if (server.IsStandaloneServer && conn.StateObj != null)
                conn.StateObj.alive = false;

            conn.StateObj?.OnDisconnect();

            ServerPlayer player = conn.serverPlayer;
            Players.Remove(player);
            if (server.IsStandaloneServer) server.syncMonitor.Forget(player);
            server.modPin?.OnLeft(player);
            if (player != null) server.plannedMods?.Forget(player);
            server.lagPolicy?.Forget(player);
            server.joinPointLimiter?.Forget(player);

            if (server.worldData.CreatingJoinPoint)
            {
                if (server.IsStandaloneServer && server.worldData.JoinPointIssuerId == player.id)
                {
                    server.worldData.AbortJoinPointCreation();
                    ServerLog.Log($"Join point aborted: the issuer {player.Username} left.");
                    server.events.Raise("joinpoint.aborted", $"Join point aborted: the issuer {player.Username} left.",
                        player.Username, new Dictionary<string, string> { ["reason"] = "issuer_left" });
                }
                else if (player.IsHost || !Players.Any(p => p.hasJoined))
                {
                    server.worldData.AbortJoinPointCreation();
                    ServerLog.Log("Aborted join point creation because no players remain.");
                    server.events.Raise("joinpoint.aborted", "Aborted join point creation because no players remain.",
                        data: new Dictionary<string, string> { ["reason"] = "no_players" });
                }
            }

            if (player.hasJoined)
            {
                // Send PlayerCount command to remove the player from their last known map
                if (player.currentMapId != -1)
                {
                    byte[] playerCountData = ByteWriter.GetBytes(player.currentMapId, -1); // previousMap: player's map, newMap: -1 (disconnected)
                    server.commands.Send(CommandType.PlayerCount, ScheduledCommand.NoFaction, ScheduledCommand.Global, playerCountData);
                }
                server.offlinePolicy?.OnPlayerLeft(player);

                server.SendNotification("MpPlayerDisconnected", conn.username);
                server.SendChat($"{conn.username} has left.");

                server.SendToPlaying(ServerPlayerListPacket.Remove(player.id));

                player.ResetTimeVotes();
            }

            conn.ChangeState(ConnectionStateEnum.Disconnected);

            ServerLog.Log($"Disconnected ({reason}): {conn}");

            if (server.IsStandaloneServer && !server.Stopping && player.hasJoined && !server.PlayingPlayers.Any())
                server.PersistCommandLog("last player left");

            if (player.hasJoined)
                server.events.Raise("player.left", $"{conn.username} left.", conn.username);
        }

        public void OnDesync(ServerPlayer player, int tick, int diffAt)
        {
            if (server.IsStandaloneServer)
            {
                OnStandaloneDesync(player, tick, diffAt);
                return;
            }

            player.UpdateStatus(PlayerStatus.Desynced);
            server.HostPlayer.SendPacket(ServerTracesPacket.Request(tick, diffAt, player.id));

            player.ResetTimeVotes();

            if (server.settings.pauseOnDesync)
                server.commands.PauseAll();

            if (server.settings.autoJoinPoint.HasFlag(AutoJoinPointFlags.Desync))
                server.worldData.TryStartJoinPointCreation(true);
        }

        // A standalone server has no host: the reference client takes its place and is never HostPlayer.
        private void OnStandaloneDesync(ServerPlayer player, int tick, int diffAt)
        {
            // One report per player until it rejoins or leaves, which is when the monitor forgets it. The status is no
            // guard here: outside Report mode a report leaves the status as it is.
            if (!server.syncMonitor.MarkReported(player)) return;

            ServerLog.Log($"Desync reported by {player.Username} at tick {tick}.");
            server.events.Raise("desync.reported", $"Desync reported by {player.Username} at tick {tick}.",
                player.Username, new Dictionary<string, string> { ["tick"] = tick.ToString() });

            // Outside Report mode nothing reaches the players: the report is only logged.
            if (server.settings.standaloneDesyncCheck != StandaloneDesyncCheck.Report) return;

            player.UpdateStatus(PlayerStatus.Desynced);

            // A diverged issuer's upload would become the stored world, so its running join point ends here.
            if (server.worldData.CreatingJoinPoint && server.worldData.JoinPointIssuerId == player.id)
            {
                server.worldData.AbortJoinPointCreation();
                ServerLog.Log($"Join point aborted: the issuer {player.Username} reported a desync.");
                server.events.Raise("joinpoint.aborted", $"Join point aborted: the issuer {player.Username} reported a desync.",
                    player.Username, new Dictionary<string, string> { ["reason"] = "issuer_desynced" });
            }

            var reference = server.syncMonitor.Reference;
            var otherReference = reference != null && reference != player && reference.status != PlayerStatus.Desynced
                ? reference
                : null;
            otherReference?.SendPacket(ServerTracesPacket.Request(tick, diffAt, player.id));

            player.ResetTimeVotes();

            if (server.settings.pauseOnDesync)
                server.commands.PauseAll();

            // Without a reference there is nobody to build a trustworthy join point from.
            if (reference != null && server.settings.autoJoinPoint.HasFlag(AutoJoinPointFlags.Desync))
                server.worldData.TryStartJoinPointCreation(true, sourcePlayer: otherReference,
                    cause: JoinPointCauses.Desync);
        }

        public static ColorRGB[] PlayerColors =
        {
            new(0,125,255),
            new(255,0,0),
            new(0,255,45),
            new(255,0,150),
            new(80,250,250),
            new(200,255,75),
            new(100,0,75)
        };

        public static Dictionary<string, ColorRGB> givenColors = new();

        public void OnJoin(ServerPlayer player)
        {
            server.CheckServerThread();
            player.hasJoined = true;
            var standalonePrimaryPlayer = server.IsStandaloneServer &&
                !server.JoinedPlayers.Any(p => p != player && !p.IsArbiter);

            if (server.factionMemory is { } memory && server.settings.multifaction && player.Identity is { } identity)
            {
                player.FactionId = memory.FactionOf(identity.Key) ?? server.worldData.spectatorFactionId;
                // An account remembered in a faction the join point list calls an NPC faction, and that the server does not
                // know as a colony, is a spectator for this session. The memory keeps its entry as it is.
                if (server.IsStandaloneServer && FactionIdRules.IsHeldNpc(server, player.FactionId))
                    player.FactionId = server.worldData.spectatorFactionId;
            }
            else
                player.FactionId = standalonePrimaryPlayer || player.id == 0 || !server.settings.multifaction ?
                    server.worldData.hostFactionId :
                    server.worldData.spectatorFactionId;

            server.SendNotification("MpPlayerConnected", player.Username);
            server.SendChat($"{player.Username} has joined.");

            if (!player.IsArbiter)
            {
                if (!givenColors.TryGetValue(player.Username, out ColorRGB color))
                    givenColors[player.Username] = color = PlayerColors[givenColors.Count % PlayerColors.Length];
                player.color = color;
            }

            server.SendToPlaying(ServerPlayerListPacket.Add(player.PlayerInfoPacket()));

            server.events.Raise("player.joined", $"{player.Username} joined.", player.Username);
            server.sitters?.SendTableIfChanged();
        }

        public void SendInitDataCommand(ServerPlayer player)
        {
            server.commands.Send(
                CommandType.InitPlayerData,
                ScheduledCommand.NoFaction, ScheduledCommand.Global,
                ByteWriter.GetBytes(player.id, server.commands.CanUseDevMode(player))
            );
            SendUnsafeActionsCommand();
            // A hosted game has no sitters and keeps the two commands it always sent (MakeHost adds an empty table only
            // when the host loaded one). A standalone server sends the
            // whole table to everyone at each join, so a joiner reads the table a veteran has and a table left over
            // in a stored world is replaced.
            if (server.IsStandaloneServer)
                SendSittersCommand();
        }

        /// <summary>
        /// Writes the table of sitting players into the simulation: every client replaces its table by this one at the
        /// same tick. The pairs come from the sitter service; without one the table is empty.
        /// </summary>
        public void SendSittersCommand()
        {
            server.sitters?.EndGrantsDue();   // a grant whose time is up ends before its pairs are read
            var pairs = server.sitters?.SittingPairs() ?? [];
            server.sitters?.NoteSent(pairs);
            server.commands.Send(
                CommandType.Sitters,
                ScheduledCommand.NoFaction, ScheduledCommand.Global,
                SittersPayload.Write(pairs)
            );
        }

        /// <summary>
        /// Writes allowUnsafeActions into the simulation, so every client reads the same value at the same tick.
        /// </summary>
        public void SendUnsafeActionsCommand()
        {
            server.commands.Send(
                CommandType.UnsafeActions,
                ScheduledCommand.NoFaction, ScheduledCommand.Global,
                new[] { (byte)(server.settings.allowUnsafeActions ? 1 : 0) }
            );
        }

        public void DisconnectAllForStop()
        {
            foreach (var player in Players.ToList())
            {
                try { player.Disconnect(MpDisconnectReason.ServerClosed); }
                catch (System.Exception e) { ServerLog.Error($"Exception disconnecting {player.conn} for the stop: {e}"); }
            }
        }

        public void OnServerStop()
        {
            foreach (var player in Players)
                player.conn.Close(MpDisconnectReason.ServerClosed);

            Players.Clear();
        }

        /// <summary>
        /// <paramref name="loadedSittersTable"/>: the game the host loaded holds a sitter table (a save made on a standalone
        /// server during a sit). A hosted game has no sitters and never receives a table, so the stale pairs would refuse
        /// whoever gets that player id for good; the host sends one empty table, which every client applies through the
        /// normal command path. When the loaded table is empty nothing is sent and a hosted game starts as before.
        /// </summary>
        public void MakeHost(ServerPlayer host, bool loadedSittersTable = false)
        {
            host.Identity = new PlayerIdentity(host.Username, verified: false, admin: false);
            OnJoin(host);

            host.conn.ChangeState(ConnectionStateEnum.ServerPlaying);
            host.SendPlayerList();
            SendInitDataCommand(host);
            if (loadedSittersTable)
                SendSittersCommand();
            host.UpdateStatus(PlayerStatus.Playing);
        }

        public ServerPlayer? GetPlayer(string username)
        {
            return Players.Find(player => player.Username == username);
        }

        public ServerPlayer? GetPlayer(int id)
        {
            return Players.Find(player => player.id == id);
        }
    }
}

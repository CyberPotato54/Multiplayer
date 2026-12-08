using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;

namespace Multiplayer.Common
{
    public class MultiplayerServer
    {
        static MultiplayerServer()
        {
            MpConnectionState.SetImplementation(ConnectionStateEnum.ServerSteam, typeof(ServerSteamState));
            MpConnectionState.SetImplementation(ConnectionStateEnum.ServerJoining, typeof(ServerJoiningState));
            MpConnectionState.SetImplementation(ConnectionStateEnum.ServerBootstrap, typeof(ServerBootstrapState));
            MpConnectionState.SetImplementation(ConnectionStateEnum.ServerLoading, typeof(ServerLoadingState));
            MpConnectionState.SetImplementation(ConnectionStateEnum.ServerPlaying, typeof(ServerPlayingState));
        }

        public static MultiplayerServer? instance;

        public const int DefaultPort = 30502;
        public const int LanBroadcastPort = 5100;
        public const string LanBroadcastName = "mp-server";
        public const int MaxUsernameLength = 15;
        public const int MinUsernameLength = 3;
        public const char EndpointSeparator = '&';
        public const int NetTicksPerSecond = 30; // Not an exact amount. The net loop isn't particularly precise.

        // $ also matches before a final line feed, so the pattern ends in \z (final sweep L-15).
        public static readonly Regex UsernamePattern = new(@"^[a-zA-Z0-9_]+\z");

        public WorldData worldData;
        public FreezeManager freezeManager;
        public CommandHandler commands;
        public ChatCommandManager chatCmdManager;
        public PlayerManager playerManager;
        public StandaloneSyncMonitor syncMonitor;
        public DriftHealer driftHealer;
        public List<INetManager> netManagers = [];
        public IEnumerable<ServerPlayer> JoinedPlayers => playerManager.JoinedPlayers;
        public IEnumerable<ServerPlayer> PlayingPlayers => playerManager.PlayingPlayers;
        public IEnumerable<ServerPlayer> PlayingIngamePlayers => playerManager.PlayingPlayers.Where(p => p.status == PlayerStatus.Playing);

        public string? hostUsername;
        public int gameTimer;
        public int startingTimer;
        public int workTicks;
        public ActionQueue queue = new();
        public ServerSettings settings;
        // Tables of settings.toml that only a standalone server reads. Never null, replaced as a whole.
        public StandaloneSettings standaloneSettings = StandaloneSettings.Default;

        // The event stream of the server. A hosted game never subscribes to it.
        public readonly ServerEvents events;

        // The clock of the server. Tests replace it.
        public Func<DateTime> UtcNow = () => DateTime.UtcNow;

        /// Raised once per second from the server's net tick, on the server thread. Handlers do no blocking work.
        public event Action? EverySecond;

        /// Calls each EverySecond handler by itself. A handler that throws is logged with its exception type and stack
        /// trace, never its message, and the next one still runs.
        public void RaiseEverySecond()
        {
            var handlers = EverySecond;
            if (handlers == null)
                return;

            foreach (var handler in handlers.GetInvocationList())
            {
                try
                {
                    ((Action)handler)();
                }
                catch (Exception e)
                {
                    ServerLog.Error("An EverySecond handler failed: " + ServerEvents.Describe(e));
                }
            }
        }

        public ServerInitData? InitData => initDataSource.Task.ResultNowOrNull();
        private TaskCompletionSource<ServerInitData?> initDataSource = new();
        public InitDataState InitDataState =>
            InitData != null ? InitDataState.Complete :
            // started init data must've completed with null, meaning the client disconnected while waiting for the data,
            // so we are waiting again
            initDataSource.Task.IsCompleted ? InitDataState.Waiting :
            InitDataState.Requested;

        public volatile bool running;
        public Thread? serverThread;
        // Atomic latch: TryStop may be called both from a handler and from Run's
        // exit; teardown must run only once.
        private int stopFlag;

        public bool ArbiterPlaying => PlayingPlayers.Any(p => p.IsArbiter && p.status == PlayerStatus.Playing);
        public ServerPlayer HostPlayer => PlayingPlayers.First(p => p.IsHost);

        public bool FullyStarted => running && worldData.savedGame != null;

        public const float StandardTimePerTick = 1000.0f / 60.0f;

        public float serverTimePerTick = StandardTimePerTick;
        public int sentCmdsSnapshot;

        public int NetTimer { get; private set; }

        public bool IsStandaloneServer { get; set; }
        public StandalonePersistence? persistence;
        public JoinPointRequestLimiter? joinPointLimiter;   // set by HistoryModule on every standalone server, history on or off
        public ServerAutosave? autosave;   // set by HistoryModule on every standalone server, history on or off
        public Func<DateTime, (IReadOnlyList<string> Names, bool Complete)>? joinersSince;   // set only by NotesModule: names that joined after a time, and whether the journal reaches back that far
        public StandaloneHistory? history;   // set only by HistoryModule; null on a hosted game
        public IWorldAuditor? auditor;   // set by HistoryModule; null on a hosted game
        public IGenerationExporter? exporter;   // set by HistoryModule; null on a hosted game
        public ModPin? modPin;   // set only by HistoryModule; null on a hosted game
        public ReadySignal? readySignal;   // set only by HistoryModule; null on a hosted game
        public PlannedModList? plannedMods;   // set only by HistoryModule; null on a hosted game
    public EvidencePolicy? evidence;   // set only by HistoryModule; null on a hosted game
        public Func<HostStatusExtras>? hostStatusExtras;   // set only by OpsRuntime.AfterLoad; null on a hosted game
        public ShutdownCountdown? shutdown;
        public IPageAnswers? pages;   // set only by PageModule; null on a hosted game

        /// <summary>
        /// Answers a pre-login status probe (endpoint, buffer, offset, length) with the bytes to send back, or null for
        /// no answer. Set only by the social module of a standalone server; null on a hosted game and on the arbiter.
        /// </summary>
        public Func<IPEndPoint, byte[], int, int, byte[]?>? statusProbe;
        public SettingsReloader? settingsReloader;
        public AccountRegistry? accounts;
        public LoginSecret? loginSecret;   // set by IdentityModule.AfterLoad
        public ScramVerifier? serverVerifier;   // the server password as a verifier; set by IdentityModule.AfterLoad and every reload
        public FactionMemory? factionMemory;

        /// <summary>Factions for which a join point list that contradicts the server's records was logged in this run.</summary>
        public readonly System.Collections.Generic.HashSet<int> listContradictionLogged = new();
        public SitterService? sitters;   // set only by LagModule on a standalone server; null on a hosted game and before the lag module
        public ServerTimings? timings;   // set only by OpsModule.AfterLoad; null on a hosted game

        private int offThreadCalls;
        public int OffThreadCalls => offThreadCalls;

        public MultiplayerServer(ServerSettings settings)
        {
            this.settings = settings;

            events = new ServerEvents(this);
            worldData = new WorldData(this);
            freezeManager = new FreezeManager(this);
            commands = new CommandHandler(this);
            chatCmdManager = new ChatCommandManager(this);
            playerManager = new PlayerManager(this);
            syncMonitor = new StandaloneSyncMonitor(this);
            driftHealer = new DriftHealer(this);
            EverySecond += driftHealer.OnSecond;

            ChatCommandRegistry.Register(chatCmdManager, this);

            initDataSource.SetResult(null);
        }

        // Set only by the lag module, on a standalone server.
        public LagPolicy? lagPolicy;

        // Set only by LagModule, on a standalone server with persistence.
        public OfflinePolicy? offlinePolicy;

        // The loop's budget of real time in ms. Tests set it.
        internal double realTime;

        /// One pass of the loop's inner body. True when the game clock advanced.
        internal bool ClockStep()
        {
            var limits = lagPolicy?.Limits ?? LagLimits.Default;
            var counted = (lagPolicy?.Waited(PlayingIngamePlayers) ?? PlayingIngamePlayers).ToList();
            Func<ServerPlayer, int> behind = IsStandaloneServer ? LagPolicy.BehindOf : p => p.ExtrapolatedTicksBehind;

            var playersBehind = counted.Where(p => behind(p) > limits.PauseBehindTicks).ToList();
            var close = PlayingPlayers.Any(p => behind(p) < LagPolicy.CloseTicks);
            var advanced = false;

            if (!freezeManager.Frozen && close && playersBehind.Count == 0)
            {
                offlinePolicy?.BeforeAdvance();
                AdvanceGameTimer();
                lagPolicy?.NoteAdvanced();
                advanced = true;
            }
            else if (playersBehind.Count > 0)
            {
                if (lagPolicy != null)
                    lagPolicy.NoteHolding(playersBehind, !freezeManager.Frozen && close);
                else
                    ServerLog.Log("Simulation paused because some players are too far behind: " +
                                  playersBehind.Join(p => $"{p.Username}"));
            }

            if (IsStandaloneServer && timings != null)
            {
                var stopLine = timings.ClockStops.Observe(advanced, PlayingIngamePlayers.Any(),
                    playersBehind.Select(p => p.Username).ToArray(), freezeManager.Frozen,
                    worldData.CreatingJoinPoint, gameTimer, TimingClock.NowMs());
                if (stopLine != null)
                    ServerLog.Log(stopLine);
            }

            // Run up to three times slower depending on max ticksBehind
            var max = counted.MaxOrZero(p => p.ticksBehind);
            if (IsStandaloneServer && max < 0)
                max = 0;
            var slowdown = 1f + Math.Min(max / 60f, limits.MaxSlowdown);
            realTime -= serverTimePerTick * slowdown;
            lagPolicy?.NoteClockStep(advanced, counted, slowdown, serverTimePerTick);

            return advanced;
        }

        public void Run()
        {
            serverThread = Thread.CurrentThread;
            ServerLog.Detail("Server started");

            Stopwatch time = Stopwatch.StartNew();
            Stopwatch tickTime = Stopwatch.StartNew();
            while (running)
            {
                try
                {
                    double elapsed = time.ElapsedMillisDouble();
                    time.Restart();
                    realTime += elapsed;

                    tickTime.Restart();

                    freezeManager.Tick();
                    queue.RunQueue(ServerLog.Error);
                    netManagers.ForEach(manager => manager.Tick());
                    TickNet();

                    int ticked = 0;
                    while (realTime > 0 && ticked < 2)
                    {
                        ClockStep();
                        ticked++;
                    }

                    if (realTime > 0)
                        realTime = 0f;

                    // A time per tick that is not a finite number makes realTime NaN or infinite, which fails every
                    // comparison above, so the clock would never tick again. It starts over from zero instead.
                    if (double.IsNaN(realTime) || double.IsInfinity(realTime))
                        realTime = 0;

                    if (MpVersion.IsDebug && tickTime.ElapsedMillisDouble() > 15f)
                        ServerLog.Log($"Server tick took {tickTime.ElapsedMillisDouble()}ms");

                    if (IsStandaloneServer && timings != null)
                    {
                        var passLine = timings.SlowPasses.Observe(tickTime.ElapsedMillisDouble(), TimingClock.NowMs());
                        if (passLine != null)
                            ServerLog.Log(passLine);
                    }

                    // On Windows, the clock ticks 64 times a second and sleep durations too close to a multiple of 15.625ms
                    // tend to be rounded up, so we sleep for a bit less
                    int sleepFor = (int)Math.Floor((1000d / NetTicksPerSecond - tickTime.ElapsedMillisDouble()) * 0.9f);
                    if (sleepFor > 0)
                        Thread.Sleep(sleepFor);
                }
                catch (Exception e)
                {
                    ServerLog.Log($"Exception ticking the server: {e}");
                }
            }

            try
            {
                TryStop();
            }
            catch (Exception e)
            {
                ServerLog.Log($"Exception stopping the server: {e}");
            }
        }

        /// <summary>
        /// Advances the lockstep timer by one tick. sentCmdsSnapshot then counts every command of the earlier ticks:
        /// the time control packet lets a client simulate them once it has received that many commands.
        /// </summary>
        public void AdvanceGameTimer()
        {
            gameTimer++;
            sentCmdsSnapshot = commands.SentCmds;
        }

        internal void TickNet()
        {
            NetTimer++;

            if (NetTimer % NetTicksPerSecond == 0)
            {
                playerManager.SendLatencies();
                playerManager.DropUnauthenticated(NetTimer);
                playerManager.OnSecond();
                worldData.AbortOverdueJoinPoint(NetTimer);
                RaiseEverySecond();
            }

            if (IsStandaloneServer && NetTimer % (NetTicksPerSecond * PeriodicSaveSeconds) == 0)
                PersistCommandLogIfChanged();

            if (IsStandaloneServer && timings != null &&
                NetTimer % (NetTicksPerSecond * ServerTimings.SummarySeconds) == 0 &&
                timings.Opinions.TakeLine(TimingClock.NowMs()) is { } opinionLine)
                ServerLog.Log(opinionLine);

            if (NetTimer % (NetTicksPerSecond / 5) == 0)
            {
                foreach (var player in JoinedPlayers) {
                    player.SendKeepAlivePacket();
                }
            }

            // Send to simulating players as well to update the simulation window for them and actually update further
            // during the same simulation.
            SendToPlaying(new ServerTimeControlPacket(gameTimer, sentCmdsSnapshot, serverTimePerTick), false);

            var limits = lagPolicy?.Limits ?? LagLimits.Default;
            serverTimePerTick = (lagPolicy?.Waited(PlayingIngamePlayers) ?? PlayingIngamePlayers).MaxOrZero(p => p.frameTime);

            if (serverTimePerTick < StandardTimePerTick)
                serverTimePerTick = StandardTimePerTick;

            if (serverTimePerTick > StandardTimePerTick * limits.MaxFrameTimeFactor)
                serverTimePerTick = StandardTimePerTick * limits.MaxFrameTimeFactor;
        }

        public Thread StartServer(string threadName = "Server thread")
        {
            // #993 review: starting the same instance twice would leak a second
            // loop thread racing on shared state, so require a clean slate.
            if (serverThread != null)
                throw new InvalidOperationException("Server loop thread is already running; stop the server before starting it again.");

            serverThread = new Thread(Run) { Name = threadName };
            serverThread.Start();
            return serverThread;
        }

        // Waits for the server loop to end before tearing down, so nulling
        // instance can't race with Tick (#991). Callers must clear running first.
        // Never joins the loop thread itself, which would deadlock Run -> TryStop.
        public void TryStop()
        {
            if (serverThread is { } thread && thread != Thread.CurrentThread)
            {
                if (!thread.Join(TimeSpan.FromSeconds(5)))
                    ServerLog.Error("Server loop thread did not stop within 5 seconds, proceeding with shutdown");
            }

            if (Interlocked.CompareExchange(ref stopFlag, 1, 0) != 0)
                return;

            ServerLog.Detail("Server shutting down...");

            if (IsStandaloneServer)
                events.Raise("server.stopping", "The server is stopping.", data: shutdown?.StopData);

            if (IsStandaloneServer && !BootstrapMode)
            {
                // Disconnect everyone through the normal path first, so their leave commands land in the log as if
                // they had quit, then save the log. Nothing here waits on a client.
                Stopping = true;
                syncMonitor.LogWindowSummary();
                try { playerManager.DisconnectAllForStop(); }
                catch (Exception e) { ServerLog.Error($"Exception disconnecting players for the stop: {e}"); }
                PersistCommandLog("stop");
            }

            playerManager.OnServerStop();
            netManagers.ForEach(manager => manager.Stop());

            instance = null;
        }

        public const int PeriodicSaveSeconds = 60;

        // On a standalone server, a player's join point request (Client_Autosaving) within this many seconds of the
        // last one that started a join point is ignored, so a player cannot make the issuer save and reload over and over.
        public const int RequestedJoinPointIntervalSeconds = 120;

        // On a standalone server, a join point whose issuer has not uploaded the world this many seconds after it
        // started is aborted and the issuer disconnected, as if it had left: the players waiting to join load the
        // stored world, and the next autosave can start a new join point. Before uploading, the issuer reaches the join
        // point's tick, saves and reloads; the upload itself is up to 32 MiB through the tunnel, which takes several
        // minutes for a large world on a slow uplink. The limit stays well above that. It is counted in loop
        // iterations, and the loop runs up to about an eighth more often than NetTicksPerSecond times a second, so the
        // abort can come a minute or two sooner.
        public const int JoinPointTimeoutSeconds = 15 * 60;

        // commands.SentCmds at the last successful command log save.
        private int persistedSentCmds;

        // True when the log changed without a command being sent (a debug reset clears it), until the next save.
        private bool commandLogChanged;

        // True once a failed retry of the last join point's write has been logged, until a retry succeeds.
        private bool joinPointRetryFailureLogged;

        // True from the commandlog.failed event until a save succeeds and raises commandlog.recovered.
        private bool commandLogFailing;

        private void CommandLogFailed(string trigger, string text, string reason)
        {
            if (commandLogFailing) return;
            commandLogFailing = true;
            events.Raise("commandlog.failed", text,
                data: new Dictionary<string, string> { ["trigger"] = trigger, ["reason"] = reason });
        }

        /// Makes the next periodic save write the command log even if no command was sent since the last save.
        public void MarkCommandLogChanged() => commandLogChanged = true;

        /// The periodic save: writes the command log only when it changed since the last save, or when the last join
        /// point still has to be written again, and never while stopping. It also runs while a join point is pending:
        /// the full log is saved against the base save still on disk, which is consistent, the same as the stop path does.
        public bool PersistCommandLogIfChanged()
        {
            if (Stopping || (!commandLogChanged && commands.SentCmds == persistedSentCmds && !worldData.JoinPointWriteFailed))
                return false;

            return PersistCommandLog("periodic");
        }

        // True while the server stops: players disconnecting then must not trigger the last-player save.
        public bool Stopping { get; private set; }

        /// Writes the command log and the current tick next to the stored base save. Refuses (returns false, writes
        /// nothing) without a standalone server in normal mode, a persistence directory, a loaded world and a base
        /// save on disk: the log only means something next to the join point it began at. The log written is mapCmds,
        /// the full log since the base save on disk, also while a join point is pending (its base is not written yet).
        /// If the last join point could not be written, it is first written again from memory; if that fails too the
        /// log is not saved, since Saved/ then holds a base save of unknown age.
        public bool PersistCommandLog(string trigger)
        {
            if (!IsStandaloneServer || persistence == null || BootstrapMode || worldData.savedGame == null ||
                !persistence.HasValidState())
                return false;

            if (worldData.JoinPointWriteFailed)
            {
                // The periodic save retries every minute; while the failure lasts it says so once.
                var quiet = trigger == "periodic" && joinPointRetryFailureLogged;
                if (!worldData.RetryJoinPointWrite(gameTimer, trigger, logFailure: !quiet))
                {
                    const string reason = "the last join point could not be written, so the base save in Saved/ is of unknown age";
                    if (!quiet)
                        ServerLog.Error($"Did not save the command log ({trigger}): {reason}.");
                    CommandLogFailed(trigger, $"The command log could not be saved ({trigger}): {reason}.", reason);
                    joinPointRetryFailureLogged = true;
                    return false;
                }

                joinPointRetryFailureLogged = false;
            }

            try
            {
                var sentCmds = commands.SentCmds;
                var writeStart = TimingClock.Timestamp();
                persistence.WriteCommandLog(worldData, gameTimer);
                var writeMs = TimingClock.Ms(writeStart, TimingClock.Timestamp());
                persistedSentCmds = sentCmds;
                commandLogChanged = false;
                ServerLog.Log($"Saved the command log ({trigger}) at tick {gameTimer}.");
                if (commandLogFailing)
                {
                    commandLogFailing = false;
                    events.Raise("commandlog.recovered", $"The command log is saved again at tick {gameTimer}.");
                }
                if (timings != null)
                {
                    var commandCount = worldData.mapCmds.Sum(kv => kv.Value.Count);
                    ServerLog.Log(ServerTimingText.CommandLog(trigger,
                        (long)Math.Round(writeMs, MidpointRounding.AwayFromZero), commandCount));
                }
                return true;
            }
            catch (Exception e)
            {
                ServerLog.Error($"Failed to save the command log ({trigger}): {e}");
                CommandLogFailed(trigger, $"The command log could not be saved ({trigger}): {e.Message}", e.Message);
                return false;
            }
        }

        public void Enqueue(Action action)
        {
            queue.Enqueue(action);
        }

        /// Server state isn't thread-safe and the server thread defines the order of commands, so mutations from
        /// other threads can race the tick loop. Use Enqueue to get onto the server thread.
        public void CheckServerThread([CallerMemberName] string caller = "")
        {
            var thread = serverThread;
            if (thread == null || thread == Thread.CurrentThread || !running) return;

            // Limit the log spam, one stack trace is enough to find the culprit
            if (Interlocked.Increment(ref offThreadCalls) <= 10)
                ServerLog.Error($"{caller} called outside the server thread " +
                                $"(thread {Thread.CurrentThread.ManagedThreadId}): {Environment.StackTrace}");
        }

        public void SendToPlaying<T>(T packet, bool reliable = true, ServerPlayer? excluding = null) where T : IPacket
        {
            var serialized = packet.Serialize();
            foreach (ServerPlayer player in PlayingPlayers)
                if (player != excluding)
                    player.conn.Send(serialized, reliable);
        }

        public void SendToIngame<T>(T packet, bool reliable = true, ServerPlayer? excluding = null) where T : IPacket
        {
            var serialized = packet.Serialize();
            foreach (ServerPlayer player in PlayingIngamePlayers)
                if (player != excluding)
                    player.conn.Send(serialized, reliable);
        }

        public bool CanUseStandaloneMapStreaming(int mapId) => false;

        public void SendMapResponse(ServerPlayer player, int mapId)
        {
            if (!CanUseStandaloneMapStreaming(mapId))
                return;

            ByteWriter writer = new ByteWriter();
            writer.WriteInt32(mapId);

            var mapCmds = worldData.mapCmds.GetValueSafe(mapId) ?? [];
            writer.WriteInt32(mapCmds.Count);
            foreach (var cmd in mapCmds)
                writer.WritePrefixedBytes(cmd);

            writer.WritePrefixedBytes(worldData.mapData[mapId]);
            player.conn.SendFragmented(Packets.Server_MapResponse, writer.ToArray());
        }

        public ServerPlayer? GetPlayer(string username)
        {
            return playerManager.GetPlayer(username);
        }

        public ServerPlayer? GetPlayer(int id)
        {
            return playerManager.GetPlayer(id);
        }

        public void SendChat(string msg)
        {
            ServerLog.Detail($"[Chat] {msg}");
            SendToPlaying(ServerChatPacket.Create(msg));
        }

        public void SendNotification(string key, params string[] args) =>
            SendToPlaying(new ServerNotificationPacket(key) { args = args });

        public void RegisterChatCommand(string commandName, IChatCommand command) =>
            chatCmdManager.AddCommand(commandName, command);

        public void RegisterChatCommand(string[] commandNames, IChatCommand command, string description = "", string usage = "", bool requiresHost = false) =>
            chatCmdManager.AddCommands(commandNames, command, description, usage, requiresHost);

        [Obsolete("Use RegisterChatCommand instead.")]
        public void RegisterChatCmd(string cmdName, ChatCmdHandler handler) =>
            RegisterChatCommand(cmdName, handler);

        public void HandleChatCommand(IChatSource source, string command) => chatCmdManager.Handle(source, command);

        [Obsolete("Use HandleChatCommand instead.")]
        public void HandleChatCmd(IChatSource source, string cmd) => HandleChatCommand(source, cmd);

        public Task<ServerInitData?> InitDataTask() => initDataSource.Task;

        public bool BootstrapMode { get; set; }

        // The world rules of a settings.toml that this server wrote from a client's upload while it had none. The
        // server keeps running on the settings it started with until its restart, so the world that follows the upload
        // is held to these. Null when the server started with its settings file.
        public BootstrapWorldRules? BootstrapUploadedRules { get; set; }

        /// Replaces the reference with data: the init data becomes a new completed source that holds it.
        public void SetInitData(ServerInitData data)
        {
            var source = new TaskCompletionSource<ServerInitData?>();
            source.SetResult(data);
            initDataSource = source;
        }

        /// Drops the reference: the init data is a completed source with null again, so the next joiner is asked.
        public void ClearInitData()
        {
            var source = new TaskCompletionSource<ServerInitData?>();
            source.SetResult(null);
            initDataSource = source;
        }

        /// Can only start one init data at a time. A StartInitData is considered complete once
        /// TaskCompletionResult.SetResult is called. Until that time no new calls to StartInitData will succeed.
        public TaskCompletionSource<ServerInitData?> StartInitData()
        {
            if (InitDataState != InitDataState.Waiting)
                throw new InvalidOperationException($"Can't start init data in state {InitDataState}");
            return initDataSource = new TaskCompletionSource<ServerInitData?>();
        }
    }

    public enum InitDataState
    {
        Waiting,
        Requested,
        Complete
    }
}

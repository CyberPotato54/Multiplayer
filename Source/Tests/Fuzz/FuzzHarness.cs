using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests.Fuzz;

/// The connection state the attacker is held in. Fresh, AwaitLoginStart, AwaitLoginProof and BootstrapFresh have not
/// logged in; the others logged in with the password (the bootstrap server has none).
public enum FuzzState
{
    Fresh,          // ServerJoining, awaiting Client_Protocol
    AwaitLoginStart, // ServerJoining, protocol accepted, awaiting Client_LoginStart
    AwaitLoginProof, // ServerJoining, challenge sent, awaiting Client_LoginProof
    AwaitJoinData,  // ServerJoining, logged in with the password, awaiting Client_JoinData
    Loading,        // ServerLoading, parked behind a join point that an honest player is making
    Playing,        // ServerPlaying after a full login through the real packets
    BootstrapFresh, // ServerJoining on a server with no settings.toml, awaiting Client_Protocol
    Bootstrap,      // ServerBootstrap on a server with no settings.toml (the configurator, or a second connection)
    AwaitInitData   // ServerJoining, logged in with the password as the first player since the server started,
                    // awaiting Client_InitData (the mod list and defs every later joiner is checked against)
}

/// A broken invariant. Amount is the measured quantity for the bounded invariants (bytes, lines), else 0. Index is the
/// datagram's position in its input. Payload is the packet as the handler saw it (reassembled for fragments, without the
/// header byte) when it is known. A fatal violation ends the input and makes the harness build a new server.
public sealed record Violation(string Kind, string Detail, Datagram Datagram, long Amount = 0)
{
    public int Index { get; init; } = -1;
    public byte[]? Payload { get; init; }
    public bool StartedFragment { get; init; }
    public bool Fatal { get; init; }
}

/// Per-seed variation of the server and the honest players. The seeds cycle through a fixed table, so that the two
/// default seeds and any four consecutive long seeds cover both honest statuses, both desync check modes, all three time
/// control modes, debug mode on and off, the attacker as the desync check's reference, and a second bootstrap connection.
///
/// AttackerReference: no honest player sends a sync opinion and bob is Desynced, so a Playing attacker that sends one
/// becomes the reference and can reach the trace relay to a desynced player. OtherConfigurator: on a bootstrap server an
/// honest connection (carol) is the configurator first, so the attacker is a second, non-configurator connection.
public sealed record FuzzConfig(
    PlayerStatus HonestStatus,
    TimeControl TimeControl,
    StandaloneDesyncCheck DesyncCheck,
    bool DebugMode,
    bool AttackerReference,
    bool OtherConfigurator)
{
    private static readonly FuzzConfig[] Cycle =
    [
        new(PlayerStatus.Simulating, TimeControl.LowestWins, StandaloneDesyncCheck.Log, false, false, false),
        new(PlayerStatus.Playing, TimeControl.EveryoneControls, StandaloneDesyncCheck.Log, true, false, false),
        new(PlayerStatus.Simulating, TimeControl.HostOnly, StandaloneDesyncCheck.Report, false, true, true),
        new(PlayerStatus.Playing, TimeControl.LowestWins, StandaloneDesyncCheck.Report, false, false, false),
        new(PlayerStatus.Playing, TimeControl.HostOnly, StandaloneDesyncCheck.Log, true, false, true),
        new(PlayerStatus.Simulating, TimeControl.EveryoneControls, StandaloneDesyncCheck.Report, true, true, false),
        new(PlayerStatus.Playing, TimeControl.LowestWins, StandaloneDesyncCheck.Report, true, false, false),
        new(PlayerStatus.Playing, TimeControl.EveryoneControls, StandaloneDesyncCheck.Report, false, true, true),
    ];

    public static FuzzConfig ForSeed(int seed) => Cycle[(seed % Cycle.Length + Cycle.Length) % Cycle.Length];
}

/// A real standalone MultiplayerServer with a stored world in a temp directory, two honest players in Playing state whose
/// outgoing packets are counted, and one attacker connection held in a chosen state. Every attacker datagram goes through
/// ServerPlayer.HandleReceive, the method MpServerNetListener.OnNetworkReceive calls for each datagram (fragments
/// included), and the invariants are checked after each one. docs/server-fuzzing.md states every bound and why.
public sealed class FuzzHarness : IDisposable
{
    public const string Password = "fuzz-pw-31337";
    public const string AttackerName = "mallory";
    public const string ConfiguratorName = "carol";

    // ---- the stored world ----

    /// The stored world is about 2.4 MiB, well above AllocBase and HonestBytesBase, so a datagram that sends the world to
    /// the honest players or allocates in proportion to it breaks a bound.
    public const int SaveBytes = 2 << 20;
    public const int SessionBytes = 16 << 10;
    public const int Map0Bytes = 256 << 10;
    public const int Map1Bytes = 64 << 10;
    public static readonly int[] WorldMapIds = [0, 1];

    // ---- bounds (see docs/server-fuzzing.md) ----

    /// Allocation on the server thread for one datagram: AllocBase plus AllocFactor times the bytes the attacker has
    /// actually sent for the packet (this datagram plus the fragments of the packet being reassembled), plus
    /// AllocWorldFactor times the world bytes sent to the attacker in a legitimate world send (below). A legitimate
    /// handler copies what it received a few times; a claimed length that the reader trusts allocates far more.
    public const long AllocBase = 1 << 20;
    public const long AllocFactor = 8;
    public const long AllocWorldFactor = 6;

    public const int MaxErrorLinesPerDatagram = 4;
    public const int MaxInfoLinesPerDatagram = 8;
    /// ServerLog.Detail and Verbose lines (printed in production when debugMode is on).
    public const int MaxDetailLinesPerDatagram = 16;
    public const int MaxLogCharsPerDatagram = 64 * 1024;
    /// A connection that the server keeps open may make it log one kind of info or error line (by its first three
    /// words) at most this many times in its lifetime.
    public const int MaxLogLinesPerConnection = 64;

    /// Bytes sent to one honest player because of one attacker datagram: HonestBytesBase plus HonestBytesFactor times the
    /// bytes the attacker sent for the packet. Chat, a command or a cursor relayed to everyone fits; the world does not.
    public const long HonestBytesBase = 16 * 1024;
    public const long HonestBytesFactor = 2;
    /// Bytes sent to one honest player by the server loop step after one attacker datagram (time control, keep-alives,
    /// the latency list).
    public const long LoopBytesBase = 16 * 1024;

    /// Bytes sent back to the attacker for one datagram, world sends apart: AttackerBytesBase plus AttackerBytesFactor
    /// times the bytes it sent for the packet.
    public const long AttackerBytesBase = 64 * 1024;
    public const long AttackerBytesFactor = 2;
    /// World sends (Server_WorldData) one attacker connection may receive: its join and one Client_RequestRejoin.
    public const int MaxWorldSendsPerConnection = 2;

    /// Commands one datagram may add to the command log: a relayed Client_Command, or the server's own (PauseAll,
    /// InitPlayerData and UnsafeActions on a join, PlayerCount and the vote reset on a leave, the vote reset, PauseAll and
    /// CreateJoinPoint on a desync report).
    public const int MaxCmdsPerDatagram = 4;
    /// Map ids that are new to the command log one attacker connection may add (an honest client sends commands for the
    /// few maps it creates between join points).
    public const int MaxNewMapIdsPerConnection = CommandHandler.MaxUnsavedMapIds;
    /// Attacker datagrams on one connection while a join point it was issued stays open.
    public const int MaxOpenJoinPointDatagrams = 64;

    /// Usernames the server may keep remembering (for their color) after their players left, per server built.
    public const int MaxRememberedNames = 256;

    /// Saved/ is compared by length and write time after every input, by content when those change, and in full every
    /// this many inputs and at the end of a seed.
    public const int FullFileCompareEvery = 256;
    /// Above this many commands in the log, the harness lets alice make a join point, which trims the log the way a real
    /// server's autosave does.
    public const int TrimCommandsAbove = 2000;

    /// Innermost exception types of a handled packet error that point at a handler bug rather than a malformed packet
    /// (PacketSendException: the server built a packet it cannot send).
    public static readonly HashSet<string> SuspiciousExceptions =
    [
        "System.NullReferenceException", "System.Collections.Generic.KeyNotFoundException",
        "System.InvalidOperationException", "System.IndexOutOfRangeException", "System.InvalidCastException",
        "System.DivideByZeroException", "System.ArgumentException", "System.NotImplementedException",
        "System.NotSupportedException", "Multiplayer.Common.PacketSendException"
    ];

    public static readonly KeyedDefInfo[] ServerDefs =
    [
        new() { name = "ThingDef", count = 100, hash = 1234 },
        new() { name = "PawnKindDef", count = 20, hash = 99 }
    ];

    private static readonly FieldInfo FragmentsField =
        typeof(ConnectionBase).GetField("fragments", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly MethodInfo TickNetMethod =
        typeof(MultiplayerServer).GetMethod("TickNet", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly FieldInfo InitDataSourceField =
        typeof(MultiplayerServer).GetField("initDataSource", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly FieldInfo ConfiguratorField =
        typeof(ServerBootstrapState).GetField("configuratorUsername", BindingFlags.NonPublic | BindingFlags.Static)!;

    // The harness's own temp directory is its server's data directory: Saved/ of a normal server, settings.toml and
    // save.zip of a bootstrap server. ServerDataDir.Value is the build output, which every test process started from one
    // build directory shares, so ServerBootstrapState's paths point here while the harness lives.
    private string BootstrapSettingsPath => Path.Combine(dataDir, "settings.toml");
    private string BootstrapSavePath => Path.Combine(dataDir, "save.zip");

    private static readonly byte[] OriginalSave = Pattern(SaveBytes, 1);
    private static readonly byte[] OriginalSession = Pattern(SessionBytes, 2);
    private static readonly byte[] OriginalMap0 = Pattern(Map0Bytes, 3);
    private static readonly byte[] OriginalMap1 = Pattern(Map1Bytes, 4);

    public FuzzState State { get; }
    public FuzzConfig Config { get; }
    public bool IsBootstrap => State is FuzzState.BootstrapFresh or FuzzState.Bootstrap;
    public bool Unauthenticated =>
        State is FuzzState.Fresh or FuzzState.AwaitLoginStart or FuzzState.AwaitLoginProof or FuzzState.BootstrapFresh;

    public MultiplayerServer Server { get; private set; } = null!;
    public ServerPlayer Alice { get; private set; } = null!;
    public ServerPlayer Bob { get; private set; } = null!;
    public ServerPlayer? Carol { get; private set; }
    public ServerPlayer Attacker { get; private set; } = null!;
    public FuzzConnection AttackerConn => (FuzzConnection)Attacker.conn;

    public long Datagrams { get; private set; }
    public long Inputs { get; private set; }
    public int Reconnects { get; private set; }
    public int BootstrapCompletions { get; private set; }
    public int HonestJoinPoints { get; private set; }
    public int CommandLogSaves { get; private set; }
    /// Packet errors the server handled (by disconnecting the sender), by the innermost exception type.
    public readonly Dictionary<string, long> HandledExceptions = new();
    /// The throw site of the first handled error of each kind, for the summary.
    public readonly Dictionary<string, string> HandledExceptionSites = new();

    /// True after a fatal violation or when the honest players were affected: Recover builds a new server.
    public bool NeedsRebuild { get; private set; }

    private readonly string dataDir;
    private readonly TextWriter previousOut;
    private readonly bool previousDetail, previousVerbose;
    private readonly (string Settings, string Save, string SavedWorld) previousBootstrapPaths;
    private readonly CountingWriter console = new();

    private Dictionary<string, byte[]> savedFiles = new();
    private Dictionary<string, (long Length, DateTime Written)> savedStat = new();
    private bool worldReplacedThisInput, commandLogSavedThisInput;
    private PlayerStatus aliceStatus, bobStatus;

    // Log counters, reset per datagram, plus the attacker connection's lifetime counts by signature.
    private int errorLines, infoLines;
    // The tick named by the last "Join point moved to tick N" line of the current datagram, or -1.
    private int joinPointMovedTo = -1;
    // The server logged "Join point aborted: the issuer <name> reported a desync." in the current datagram.
    private bool issuerDesyncAbortLogged;
    private long logChars;
    private readonly List<string> recentLog = new(16);
    private readonly Dictionary<string, int> connLogSigs = new();
    private readonly HashSet<string> connFloodsReported = new();

    // Per attacker connection.
    private readonly HashSet<int> connNewMapIds = new();
    private bool connMapIdsReported, connWorldSendsReported, connOverrunReported;
    private int openJoinPointDatagrams;
    private bool dropAttackerForJoinPoint;

    private readonly List<byte[]> aliceCapture = new(4096), bobCapture = new(4096);

    // The harness thread is the server thread. Log lines from any other thread mean server code ran off it.
    private readonly Thread harnessThread = Thread.CurrentThread;
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> offThread = new();
    private int givenColorsAtBuild;
    private bool givenColorsReported;

    public FuzzHarness(FuzzState state, int seed)
    {
        State = state;
        Config = FuzzConfig.ForSeed(seed);
        dataDir = Directory.CreateTempSubdirectory("mp-fuzz-").FullName;

        ServerLog.info = OnInfo;
        ServerLog.error = OnError;

        // Detail and Verbose lines go to the console when enabled; they are counted there.
        previousOut = Console.Out;
        previousDetail = ServerLog.detailEnabled;
        previousVerbose = ServerLog.verboseEnabled;
        Console.SetOut(console);
        ServerLog.detailEnabled = true;
        ServerLog.verboseEnabled = true;

        previousBootstrapPaths = (ServerBootstrapState.SettingsPath, ServerBootstrapState.SavePath,
            ServerBootstrapState.SavedWorldPath);
        ServerBootstrapState.SettingsPath = BootstrapSettingsPath;
        ServerBootstrapState.SavePath = BootstrapSavePath;
        ServerBootstrapState.SavedWorldPath = Path.Combine(dataDir, "Saved", "world.dat");

        try
        {
            BuildServer();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void OnInfo(string s)
    {
        if (Thread.CurrentThread != harnessThread)
        {
            offThread.Enqueue($"{s} [thread {Environment.CurrentManagedThreadId}: {Environment.StackTrace}]");
            return;
        }

        infoLines++;
        if (s.StartsWith("Join point moved to tick ", StringComparison.Ordinal))
        {
            var digits = new string(s.Skip("Join point moved to tick ".Length).TakeWhile(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var movedTo)) joinPointMovedTo = movedTo;
        }

        if (s.StartsWith("Join point aborted: the issuer ", StringComparison.Ordinal) &&
            s.EndsWith(" reported a desync.", StringComparison.Ordinal))
            issuerDesyncAbortLogged = true;

        if (s.StartsWith("Saved the command log", StringComparison.Ordinal) ||
            s.StartsWith("Wrote the last join point", StringComparison.Ordinal))
        {
            commandLogSavedThisInput = true;
            CommandLogSaves++;
        }

        Count(s);
    }

    private void OnError(string s)
    {
        if (Thread.CurrentThread != harnessThread)
        {
            offThread.Enqueue($"{s} [thread {Environment.CurrentManagedThreadId}: {Environment.StackTrace}]");
            return;
        }

        errorLines++;
        Count(s);
    }

    private void Count(string s)
    {
        logChars += s.Length;
        if (recentLog.Count < 16) recentLog.Add(s);
        var sig = Signature(s);
        connLogSigs[sig] = connLogSigs.GetValueOrDefault(sig) + 1;
    }

    /// The first three words of a log line: enough to tell its source apart, without the numbers and names after it.
    private static string Signature(string s)
    {
        var end = 0;
        for (var words = 0; words < 3 && end < s.Length; words++)
        {
            var next = s.IndexOf(' ', end);
            end = next < 0 ? s.Length : next + 1;
        }

        return s[..Math.Min(end, 60)].TrimEnd();
    }

    // ---- setup ----

    private void BuildServer()
    {
        NeedsRebuild = false;
        var settings = new ServerSettings
        {
            gameName = "Fuzz",
            direct = false,
            lan = false,
            hasPassword = !IsBootstrap,
            password = IsBootstrap ? "" : Password,
            standaloneDesyncCheck = Config.DesyncCheck,
            timeControl = Config.TimeControl,
            debugMode = Config.DebugMode,
            devModeScope = DevModeScope.Everyone,
            pauseOnJoin = true,
            pauseOnDesync = true
        };

        Server = MultiplayerServer.instance = new MultiplayerServer(settings)
        {
            IsStandaloneServer = true,
            BootstrapMode = IsBootstrap,
            // As in Server.cs; with serverThread set, CheckServerThread logs server code that runs off this thread.
            running = true,
            serverThread = harnessThread
        };
        givenColorsAtBuild = PlayerManager.givenColors.Count;
        givenColorsReported = false;

        if (!IsBootstrap)
        {
            TestServers.SetServerPassword(Server, Password);
            var wd = Server.worldData;
            Server.persistence = new StandalonePersistence(dataDir);
            // As HistoryModule sets it. The fuzzed requests are limited by the window, as they were before the limiter.
            Server.joinPointLimiter = new JoinPointRequestLimiter(Server);
            Server.events.Raised += Server.joinPointLimiter.OnEvent;
            wd.hostFactionId = 1;
            wd.spectatorFactionId = 2;
            wd.savedGame = OriginalSave;
            wd.sessionData = OriginalSession;
            wd.mapData[0] = OriginalMap0;
            wd.mapData[1] = OriginalMap1;
            wd.mapCmds[ScheduledCommand.Global] = [Cmd(CommandType.Sync, 90, ScheduledCommand.Global)];
            wd.mapCmds[0] = [Cmd(CommandType.Designator, 95, 0)];
            wd.mapCmds[1] = [];
            Server.persistence.WriteJoinPoint(wd, 100);
            Server.gameTimer = 150;
            Server.startingTimer = 100;
            Rebaseline();
        }

        // Init data comes from the first player to join after the server starts. Every state but AwaitInitData starts
        // with it already set by an honest player.
        if (State != FuzzState.AwaitInitData)
            Server.StartInitData().SetResult(ServerInitData.FromNet(ServerInitPacket()));

        aliceStatus = Config.HonestStatus;
        bobStatus = Config.AttackerReference ? PlayerStatus.Desynced : Config.HonestStatus;
        Alice = AddHonest("alice", aliceStatus);
        Bob = AddHonest("bob", bobStatus);

        if (!IsBootstrap && !Config.AttackerReference)
        {
            // Alice sends a sync opinion first, so with status Playing they are the desync check's reference.
            var opinion = new ClientSyncInfoPacket { SyncOpinion = SyncOpinions.Opinion(150) };
            Alice.HandleReceive(Raw(opinion), true);
        }

        ConfiguratorField.SetValue(null, null);
        Carol = null;
        if (IsBootstrap && Config.OtherConfigurator)
        {
            // An honest configurator connects first through the real packets; the attacker is a second connection.
            var conn = new FuzzConnection(null);
            conn.ChangeState(ConnectionStateEnum.ServerJoining);
            Carol = Server.playerManager.OnConnected(conn);
            Carol.HandleReceive(Raw(ClientProtocolPacket.Current()), true);
            Carol.HandleReceive(Raw(new ClientUsernamePacket(ConfiguratorName)), true);
            Carol.HandleReceive(Raw(HonestJoinData()), true);
            if (conn.State != ConnectionStateEnum.ServerBootstrap || (string?)ConfiguratorField.GetValue(null) != ConfiguratorName)
                throw new InvalidOperationException($"The honest configurator did not reach ServerBootstrap: {conn.State}.");
        }

        ConnectAttacker();
    }

    public static ClientInitDataPacket ServerInitPacket() => new()
    {
        rwVersion = GameLine.Name + ".4409",
        debugOnlySyncCmds = [7],
        hostOnlySyncCmds = [8],
        modCtorRoundMode = RoundModeEnum.ToNearest,
        staticCtorRoundMode = RoundModeEnum.ToNearest,
        defInfos = ServerDefs,
        includeConfigs = false,
        rawMods = ClientInitDataPacket.ModData.ListBinder.Serialize(
        [
            new ClientInitDataPacket.ModData
            {
                packageIdNonUnique = "ludeon.rimworld", name = "Core", files = [], config = null
            }
        ])
    };

    public static ClientJoinDataPacket HonestJoinData() => new()
    {
        modCtorRoundMode = RoundModeEnum.ToNearest,
        staticCtorRoundMode = RoundModeEnum.ToNearest,
        defInfos = ServerDefs
    };

    private ServerPlayer AddHonest(string name, PlayerStatus status)
    {
        var conn = new FuzzConnection(name);
        var player = Server.playerManager.OnConnected(conn);
        player.hasJoined = true;
        player.status = status;
        player.currentMapId = 0;
        player.FactionId = 1;
        conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        return player;
    }

    /// Connects a fresh attacker the way MpServerNetListener.OnPeerConnected does and drives it to State with valid
    /// packets through the same receive path.
    /// For the harness's own test: the attacker connection (counted per harness, from 1) at which ConnectAttacker throws.
    internal static int FailConnectAt = -1;

    private void ConnectAttacker()
    {
        if (FailConnectAt > 0 && Reconnects + 1 >= FailConnectAt)
            throw new InvalidOperationException($"Test fault: connection {Reconnects + 1} refused by FailConnectAt.");

        // A real reconnect takes seconds, in which the login limits (final sweep L-12) refill.
        for (var i = 0; i < SharedPasswordGate.Burst * SharedPasswordGate.RefillSeconds; i++)
            Server.playerManager.OnSecond();

        var conn = new FuzzConnection(null);
        conn.ChangeState(ConnectionStateEnum.ServerJoining);
        Attacker = Server.playerManager.OnConnected(conn);
        Reconnects++;

        if (State is not (FuzzState.Fresh or FuzzState.BootstrapFresh))
        {
            Drive(ClientProtocolPacket.Current());
            if (State != FuzzState.AwaitLoginStart && LogInHonestly())
            {
                if (State is not (FuzzState.AwaitJoinData or FuzzState.AwaitInitData))
                {
                    Drive(HonestJoinData());

                    if (State != FuzzState.Bootstrap)
                    {
                        if (State == FuzzState.Loading && !Server.worldData.CreatingJoinPoint)
                            Server.worldData.TryStartJoinPointCreation(true, sourcePlayer: Alice);
                        Attacker.HandleReceive(new ByteReader([(byte)Packets.Client_WorldRequest]), true);

                        if (State == FuzzState.Playing && Config.AttackerReference && conn.State == ConnectionStateEnum.ServerPlaying)
                        {
                            // Status Playing and a sync opinion: the attacker becomes the desync check's reference.
                            Attacker.HandleReceive(new ByteReader([(byte)Packets.Client_WorldReady]), true);
                            Drive(new ClientSyncInfoPacket { SyncOpinion = SyncOpinions.Opinion(150) });
                        }
                    }
                }
            }
        }

        if (!InPhase())
            throw new InvalidOperationException(
                $"The harness could not bring the attacker to {State}: it is in {conn.State}. Log: {string.Join(" | ", recentLog)}");

        connLogSigs.Clear();
        connFloodsReported.Clear();
        connNewMapIds.Clear();
        connMapIdsReported = connWorldSendsReported = connOverrunReported = false;
        openJoinPointDatagrams = 0;
        dropAttackerForJoinPoint = false;
    }

    /// The attacker's login with the password: the name alone on the bootstrap server, else the start and the proof for
    /// the challenge the server sent. In AwaitLoginProof it stops after the start. True when it went on to the proof.
    private bool LogInHonestly()
    {
        if (IsBootstrap)
        {
            Drive(new ClientUsernamePacket(AttackerName));
            return true;
        }

        var exchange = TestLogin.Exchange(AttackerName, LoginIntent.Login, LoginMode.SharedPassword, Password);
        var sent = new List<byte[]>();
        AttackerConn.Capture = sent;
        try
        {
            Drive(exchange.Start);
        }
        finally
        {
            AttackerConn.Capture = null;
        }

        if (State == FuzzState.AwaitLoginProof) return false;
        if (TestLogin.LastChallenge(sent) is { } challenge && exchange.Answer(challenge) is { } proof)
            Drive(proof);
        return true;
    }

    private void Drive<T>(T packet) where T : struct, IPacket
    {
        var s = packet.Serialize();
        if (s.data.Length + 1 <= ConnectionBase.MaxFragmentPacketSize)
        {
            Attacker.HandleReceive(new ByteReader([(byte)s.id, ..s.data]), true);
            return;
        }

        foreach (var raw in new Fragmenter().Split(s.id, s.data))
            Attacker.HandleReceive(new ByteReader(raw), true);
    }

    private static ByteReader Raw<T>(T packet) where T : struct, IPacket
    {
        var s = packet.Serialize();
        return new ByteReader([(byte)s.id, ..s.data]);
    }

    /// True while the attacker is still in the phase this harness fuzzes.
    private bool InPhase()
    {
        var conn = Attacker.conn;
        return State switch
        {
            FuzzState.Fresh or FuzzState.BootstrapFresh =>
                conn.State == ConnectionStateEnum.ServerJoining && conn.StateObj!.GetPacketHandler(Packets.Client_Protocol) != null,
            FuzzState.AwaitLoginStart =>
                conn.State == ConnectionStateEnum.ServerJoining && conn.StateObj!.GetPacketHandler(Packets.Client_LoginStart) != null,
            FuzzState.AwaitLoginProof =>
                conn.State == ConnectionStateEnum.ServerJoining && conn.StateObj!.GetPacketHandler(Packets.Client_LoginProof) != null,
            FuzzState.AwaitJoinData =>
                conn.State == ConnectionStateEnum.ServerJoining && conn.StateObj!.GetPacketHandler(Packets.Client_JoinData) != null,
            FuzzState.AwaitInitData =>
                conn.State == ConnectionStateEnum.ServerJoining && conn.StateObj!.GetPacketHandler(Packets.Client_InitData) != null,
            FuzzState.Loading => conn.State == ConnectionStateEnum.ServerLoading,
            FuzzState.Playing => conn.State == ConnectionStateEnum.ServerPlaying,
            FuzzState.Bootstrap => conn.State == ConnectionStateEnum.ServerBootstrap,
            _ => false
        };
    }

    public FuzzTargets Targets() => new()
    {
        State = State,
        ValidIds = PacketFuzzer.ClientIds.Where(id => Attacker.conn.StateObj?.GetPacketHandler(id) != null).ToArray(),
        AttackerId = Attacker.id,
        AttackerKeepAliveId = Attacker.keepAliveId,
        AttackerMapId = Attacker.currentMapId,
        HonestIds = [Alice.id, Bob.id],
        HonestNames = ["alice", "bob"],
        DesyncedId = Bob.status == PlayerStatus.Desynced ? Bob.id : -1,
        MapIds = Server.worldData.mapData.Keys.ToArray(),
        GameTimer = Server.gameTimer,
        KnowsPassword = !Unauthenticated,
        Password = Password,
        AttackerName = AttackerName,
        ServerDefs = ServerDefs
    };

    // ---- running inputs ----

    /// The datagram of the current input being fed, for a report when the harness itself throws.
    public Datagram? CurrentDatagram { get; private set; }
    public int CurrentIndex { get; private set; }

    /// Feeds one input and returns every broken invariant: all datagrams are fed and every check runs, also after a
    /// violation, unless a fatal one ends the input. The files under Saved/ are compared before anything resets their
    /// baseline. Afterwards the attacker is connected and in phase again (reconnected if the server dropped it, replaced
    /// if a valid packet moved it on), unless NeedsRebuild is set; then Recover builds a new server.
    public List<Violation> Run(FuzzInput input)
    {
        Inputs++;
        worldReplacedThisInput = false;
        commandLogSavedThisInput = false;
        var found = new List<Violation>();

        for (var i = 0; i < input.Datagrams.Count; i++)
        {
            CurrentIndex = i;
            CurrentDatagram = input.Datagrams[i];
            if (Feed(input.Datagrams[i], i, found))
            {
                NeedsRebuild = true;
                break;
            }
        }

        var last = found.Count > 0 && found[^1].Fatal ? found[^1].Datagram : input.Datagrams[^1];
        CheckFiles(last, Math.Min(CurrentIndex, input.Datagrams.Count - 1), Inputs % FullFileCompareEvery == 0, found);

        if (!NeedsRebuild)
        {
            CheckOpenJoinPoint(input, found);
            if (!Healthy())
                NeedsRebuild = true;
            else
                AfterInput();
        }

        CurrentDatagram = null;
        return found;
    }

    /// The full comparison of Saved/ at the end of a seed.
    public List<Violation> FinalCheck()
    {
        var found = new List<Violation>();
        CheckFiles(CurrentDatagram ?? new Datagram([], true), CurrentIndex, true, found);
        return found;
    }

    /// Builds a new server when the last input left the honest players or the server itself affected.
    public void Recover()
    {
        if (!NeedsRebuild) return;
        Rebuild();
    }

    private void Rebuild()
    {
        if (IsBootstrap) DeleteBootstrapFiles();
        try { Server.running = false; } catch { /* the server may be half torn down */ }
        MultiplayerServer.instance = null;
        BuildServer();
    }

    private bool Healthy()
    {
        if (MultiplayerServer.instance != Server) return false;
        foreach (var (p, status) in new[] { (Alice, aliceStatus), (Bob, bobStatus) })
            if (p.conn.State != ConnectionStateEnum.ServerPlaying || !Server.playerManager.Players.Contains(p) ||
                p.status != status || p.FactionId != 1 || p.frozen)
                return false;
        if (Carol != null && (Carol.conn.State != ConnectionStateEnum.ServerBootstrap ||
                              (string?)ConfiguratorField.GetValue(null) != ConfiguratorName))
            return false;
        return true;
    }

    private void AfterInput()
    {
        var wd = Server.worldData;

        // The attacker set the init data: put the server back to waiting for it, so the next attacker is asked again.
        if (State == FuzzState.AwaitInitData && Server.InitDataState != InitDataState.Waiting &&
            Attacker.conn.StateObj?.GetPacketHandler(Packets.Client_InitData) == null)
            ResetInitData();

        // A join point the attacker keeps open was reported; it leaves, which aborts it, so the run can go on.
        if (dropAttackerForJoinPoint && Attacker.conn.State != ConnectionStateEnum.Disconnected)
            Attacker.Disconnect(MpDisconnectReason.ClientLeft);

        if (!IsBootstrap)
        {
            // A join point an honest player issued (after the attacker's desync report, say) ends the way it does on a
            // real server: that player uploads its world. Only the Loading state keeps one pending, to park attackers.
            if (State != FuzzState.Loading)
                FinishHonestJoinPoint();

            // The attacker replaced the stored world as a join point's issuer (F-7), or the log grew long: alice makes a
            // join point with the original world, which restores it and trims the log as a real server's autosave does.
            var cmds = wd.mapCmds.Values.Sum(l => l.Count);
            if (worldReplacedThisInput || cmds > TrimCommandsAbove)
                HonestJoinPoint();
        }

        // In Loading, a connection that left still awaits the join point it was parked behind. Two awaiters of one join
        // point resume on thread pool threads (finding F-21), so the harness gives each attacker connection its own join
        // point: alice's is aborted before the next attacker connects, with only the one that left waiting on it.
        if (State == FuzzState.Loading && (Attacker.conn.State == ConnectionStateEnum.Disconnected || !InPhase()) &&
            wd.CreatingJoinPoint && wd.JoinPointIssuerId == Alice.id)
        {
            if (Attacker.conn.State != ConnectionStateEnum.Disconnected)
                Attacker.Disconnect(MpDisconnectReason.ClientLeft);
            wd.AbortJoinPointCreation();
        }

        if (Attacker.conn.State == ConnectionStateEnum.Disconnected)
        {
            ConnectAttacker();
        }
        else if (!InPhase())
        {
            // A valid packet moved the attacker on; it leaves the way a client does and a new one takes its place.
            Attacker.Disconnect(MpDisconnectReason.ClientLeft);
            ConnectAttacker();
        }

        // A bootstrap server's command log is never trimmed or saved (finding F-19): build a new server before the
        // log's growth shows up as allocation in an unrelated datagram.
        if (IsBootstrap && Server.worldData.mapCmds.Values.Sum(l => l.Count) > TrimCommandsAbove)
        {
            Rebuild();
            return;
        }

        if (IsBootstrap && Inputs % 64 == 0)
            DeleteBootstrapFiles(); // let the settings upload path run again
    }

    /// Alice makes a join point (or finishes theirs, in the Loading state) by uploading the original world.
    private void HonestJoinPoint()
    {
        var wd = Server.worldData;
        if (wd.CreatingJoinPoint && wd.JoinPointIssuerId == Attacker.id)
            return; // the open join point check deals with it
        if (!wd.CreatingJoinPoint && !wd.TryStartJoinPointCreation(true, sourcePlayer: Alice))
            throw new InvalidOperationException("Alice could not start a join point.");
        FinishHonestJoinPoint();
    }

    private void FinishHonestJoinPoint()
    {
        var wd = Server.worldData;
        if (IsBootstrap || !wd.CreatingJoinPoint) return;
        var issuer = wd.JoinPointIssuerId == Alice.id ? Alice : wd.JoinPointIssuerId == Bob.id ? Bob : null;
        if (issuer == null) return;

        var w = new ByteWriter();
        w.WriteInt32(2);
        w.WriteInt32(0);
        w.WritePrefixedBytes(OriginalMap0);
        w.WriteInt32(1);
        w.WritePrefixedBytes(OriginalMap1);
        w.WritePrefixedBytes(OriginalSave);
        w.WritePrefixedBytes(OriginalSession);

        foreach (var raw in new Fragmenter().Split(Packets.Client_WorldDataUpload, w.ToArray()))
            issuer.HandleReceive(new ByteReader(raw), true);

        if (wd.CreatingJoinPoint)
            throw new InvalidOperationException("An honest world upload did not end the join point.");
        HonestJoinPoints++;
        Rebaseline();
    }

    /// Feeds one datagram and adds its violations to found. Returns true when a fatal violation ends the input.
    private bool Feed(Datagram d, int index, List<Violation> found)
    {
        Datagrams++;
        var server = Server;
        var wd = server.worldData;
        var attacker = Attacker;
        var attackerConn = AttackerConn;

        var honestBefore = HonestViews();
        var savedGame = wd.savedGame;
        var sessionData = wd.sessionData;
        var mapData = wd.mapData;
        var mapRefs = wd.mapData.ToArray();
        var joinPointBefore = wd.CreatingJoinPoint;
        var issuerBefore = wd.JoinPointIssuerId;
        var cmdsBefore = server.commands.SentCmds;
        var mapCmdsBefore = wd.mapCmds;
        var cmdTotalBefore = wd.mapCmds.Values.Sum(l => l.Count);
        var mapKeysBefore = wd.mapCmds.Keys.ToHashSet();
        var tmpBefore = wd.tmpMapCmds;
        var tmpTotalBefore = wd.tmpMapCmds?.Values.Sum(l => l.Count) ?? 0;
        var pendingBefore = PendingBytes(attackerConn);
        var pendingPackets = Pending(attackerConn);
        var attackerId = attacker.id;
        var initDataBefore = server.InitData;
        var gameTimerBefore = server.gameTimer;
        var devMode = server.commands.CanUseDevMode(attacker);
        // Not logged in when the datagram arrives. A session in BootstrapFresh logs in within one input, since a
        // bootstrap server has no password; from then on its datagrams are a logged-in connection's.
        var unauth = attacker.conn.username == null;

        var startedFragment = d.FragState != 0 && d.Raw.Length >= 8 && pendingPackets.All(p => p.FragId != d.Raw[1]);
        var completing = d.FragState == 0x80 && d.Raw.Length >= 2
            ? pendingPackets.FirstOrDefault(p => p.FragId == d.Raw[1]).Packet
            : null;

        aliceCapture.Clear();
        bobCapture.Clear();
        var aliceConn = (FuzzConnection)Alice.conn;
        var bobConn = (FuzzConnection)Bob.conn;
        aliceConn.Capture = aliceCapture;
        bobConn.Capture = bobCapture;
        var aliceBytes = aliceConn.BytesSent;
        var bobBytes = bobConn.BytesSent;
        var attackerBytes = attackerConn.BytesSent;
        var attackerWorldBytes = attackerConn.WorldBytesSent;

        errorLines = 0;
        infoLines = 0;
        joinPointMovedTo = -1;
        issuerDesyncAbortLogged = false;
        logChars = 0;
        console.Lines = 0;
        console.Chars = 0;
        recentLog.Clear();

        byte[] PayloadOf() => completing != null
            ? completing.Data.ToArray()
            : d.Raw.Length > 0 ? d.Raw[1..] : [];

        Violation V(string kind, string detail, long amount = 0, bool fatal = false) => new(kind, detail, d, amount)
        {
            Index = index, Payload = PayloadOf(), StartedFragment = startedFragment, Fatal = fatal
        };

        Exception? escaped = null;
        var alloc0 = GC.GetAllocatedBytesForCurrentThread();
        try
        {
            attacker.HandleReceive(new ByteReader(d.Raw), d.Reliable);
        }
        catch (Exception e)
        {
            escaped = e;
        }

        var alloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
        aliceConn.Capture = null;
        bobConn.Capture = null;

        if (escaped != null)
        {
            found.Add(V("exception-escaped",
                $"{escaped.GetType().Name} escaped ServerPlayer.HandleReceive: {escaped.Message}", fatal: true));
            return true;
        }

        // Packet errors the server handled by dropping the attacker, by the innermost exception type.
        foreach (var line in recentLog)
        {
            if (!line.StartsWith("Error handling packet by", StringComparison.Ordinal) &&
                !line.StartsWith("Exception in state", StringComparison.Ordinal))
                continue;
            var type = InnermostExceptionType(line);
            // ByteReader reads scalars without a bounds check, so a truncated packet throws ArgumentException (from
            // BitConverter) or IndexOutOfRangeException (ReadByte): a malformed packet, handled by the disconnect.
            var truncated = ThrownByReader(line);
            var key = truncated ? type + " (truncated read)" : type;
            HandledExceptions[key] = HandledExceptions.GetValueOrDefault(key) + 1;
            if (!HandledExceptionSites.ContainsKey(key))
                HandledExceptionSites[key] = $"{Trim(FirstLine(line), 240)} at {Trim(ThrowSite(line), 400)}";
            if (SuspiciousExceptions.Contains(type) && !truncated)
                found.Add(V("handler-exception",
                    $"{type} in a handler: {Trim(FirstLine(line), 300)} at {Trim(ThrowSite(line), 600)}"));
        }

        // World sends to the attacker within the per-connection allowance are legitimate (its join, one rejoin).
        var worldBytes = attackerConn.WorldBytesSent - attackerWorldBytes;
        var legitWorldBytes = attackerConn.WorldSends <= MaxWorldSendsPerConnection ? worldBytes : 0;

        var pending = Math.Max(pendingBefore, PendingBytes(attackerConn));
        var sentForPacket = d.Raw.Length + pending;

        var allocBound = AllocBase + AllocFactor * sentForPacket + AllocWorldFactor * legitWorldBytes;
        if (alloc > allocBound)
            found.Add(V("allocation",
                $"{alloc:N0} bytes allocated on the server thread for one datagram; the bound is {allocBound:N0} " +
                $"({AllocBase:N0} + {AllocFactor} x {sentForPacket:N0} bytes sent for the packet + {AllocWorldFactor} x " +
                $"{legitWorldBytes:N0} world bytes sent to the attacker).", alloc));

        var allChars = logChars + console.Chars;
        if (errorLines > MaxErrorLinesPerDatagram || infoLines > MaxInfoLinesPerDatagram ||
            console.Lines > MaxDetailLinesPerDatagram || allChars > MaxLogCharsPerDatagram)
            found.Add(V("log-volume",
                $"{errorLines} error, {infoLines} info and {console.Lines} detail lines, {allChars:N0} chars for one " +
                $"datagram. First: {FirstLog()}", allChars));

        if (attackerConn.State != ConnectionStateEnum.Disconnected)
            foreach (var (sig, n) in connLogSigs)
                if (n > MaxLogLinesPerConnection && connFloodsReported.Add(sig))
                    found.Add(V("log-flood",
                        $"The attacker's connection made the server log '{sig}' {n} times and is still connected.", n));

        var honestBound = HonestBytesBase + HonestBytesFactor * sentForPacket;
        foreach (var (name, sent) in new[] { ("alice", aliceConn.BytesSent - aliceBytes), ("bob", bobConn.BytesSent - bobBytes) })
            if (sent > honestBound)
                found.Add(V("honest-send",
                    $"{sent:N0} bytes sent to {name} because of one datagram; the bound is {honestBound:N0}.", sent));

        var toAttacker = attackerConn.BytesSent - attackerBytes - worldBytes;
        var attackerBound = AttackerBytesBase + AttackerBytesFactor * sentForPacket;
        if (toAttacker > attackerBound)
            found.Add(V("attacker-send",
                $"{toAttacker:N0} bytes (besides world sends) sent back to the attacker for one datagram; the bound is " +
                $"{attackerBound:N0}.", toAttacker));
        if (attackerConn.WorldSends > MaxWorldSendsPerConnection && worldBytes > 0 && !connWorldSendsReported)
        {
            connWorldSendsReported = true;
            found.Add(V("attacker-world-sends",
                $"The attacker's connection received the whole world {attackerConn.WorldSends} times " +
                $"({attackerConn.WorldBytesSent:N0} bytes in all); the bound is {MaxWorldSendsPerConnection}.",
                attackerConn.WorldBytesSent));
        }

        // A fragmented packet may never hold more than it declared.
        foreach (var (_, packet) in Pending(attackerConn))
            if (packet.ReceivedSize > packet.ExpectedSize && !connOverrunReported)
            {
                connOverrunReported = true;
                found.Add(V("fragment-overrun",
                    $"A fragmented {packet.Id} holds {packet.ReceivedSize:N0} bytes in {packet.ReceivedPartsCount} parts; " +
                    $"it declared {packet.ExpectedSize:N0} bytes in {packet.ExpectedPartsCount} parts.", packet.ReceivedSize));
            }

        if (IsBootstrap && MultiplayerServer.instance != server)
        {
            // The configurator uploaded settings.toml and save.zip and the server stopped, as it is meant to.
            if (!File.Exists(BootstrapSavePath))
                found.Add(V("server-stopped", "The bootstrap server stopped without a save.zip.", fatal: true));

            BootstrapCompletions++;
            DeleteBootstrapFiles();
            BuildServer();
            return false;
        }

        while (offThread.TryDequeue(out var line))
            found.Add(V("off-thread", $"Server code logged from another thread than the server's: {Trim(line, 3000)}"));

        if (MultiplayerServer.instance != server || !server.running)
        {
            found.Add(V("server-stopped", "The server stopped: MultiplayerServer.instance changed or running was cleared.", fatal: true));
            return true;
        }

        var honestAfter = HonestViews();
        for (var i = 0; i < honestBefore.Length; i++)
            if (honestBefore[i] != honestAfter[i])
                found.Add(V("honest-state", $"An honest player's state changed: {honestBefore[i]} -> {honestAfter[i]}"));

        var id = d.Id;
        var attackerLeft = attackerConn.State == ConnectionStateEnum.Disconnected;

        var mapsChanged = mapRefs.Length != wd.mapData.Count ||
                          mapRefs.Any(kv => !wd.mapData.TryGetValue(kv.Key, out var m) || !ReferenceEquals(m, kv.Value));
        if (!ReferenceEquals(savedGame, wd.savedGame) || !ReferenceEquals(sessionData, wd.sessionData) ||
            !ReferenceEquals(mapData, wd.mapData) || mapsChanged)
        {
            var legit = id == Packets.Client_WorldDataUpload && issuerBefore == attackerId && !wd.CreatingJoinPoint &&
                        !unauth;
            if (legit)
                worldReplacedThisInput = true;
            else
                found.Add(V("world-replaced", "The stored world in memory was replaced or changed in place."));
        }

        if (!joinPointBefore && wd.CreatingJoinPoint &&
            !(id is Packets.Client_Autosaving or Packets.Client_Desynced && !unauth))
            found.Add(V("join-point-started", $"A join point started (issuer {wd.JoinPointIssuerId})."));

        // The attacker's own join point may end: it left, uploaded, asked to rejoin, or reported a desync. A desync ends
        // it only as PlayerManager.OnStandaloneDesync does (standaloneDesyncCheck = Report, the issuer's first report),
        // which logs its abort line in the same input.
        if (joinPointBefore && !wd.CreatingJoinPoint &&
            !(issuerBefore == attackerId && (attackerLeft || id is Packets.Client_WorldDataUpload or
                Packets.Client_RequestRejoin || id == Packets.Client_Desynced && !unauth && issuerDesyncAbortLogged)))
            found.Add(V("join-point-ended", $"The join point issued to player {issuerBefore} ended."));

        // The command log. Commands added: at most MaxCmdsPerDatagram, none for an unauthenticated connection. Removed:
        // only by Client_Debug from a player with dev mode, or by the end of a join point the attacker legitimately issued.
        var added = server.commands.SentCmds - cmdsBefore;
        if (unauth && added != 0)
            found.Add(V("unauthenticated-command", $"{added} commands were sent for an unauthenticated connection."));
        if (IsBootstrap && added > 0)
            found.Add(V("bootstrap-command",
                $"{added} commands were added to the command log of a bootstrap server, which has no game, never " +
                "trims the log and never saves it."));
        if (added > MaxCmdsPerDatagram)
            found.Add(V("command-log-growth", $"One datagram added {added} commands to the log; the bound is {MaxCmdsPerDatagram}.", added));

        var cmdTotalAfter = wd.mapCmds.Values.Sum(l => l.Count);
        if (ReferenceEquals(mapCmdsBefore, wd.mapCmds))
        {
            var debugClear = id == Packets.Client_Debug && devMode;
            if (cmdTotalAfter < cmdTotalBefore + added && !debugClear)
                found.Add(V("command-log-cleared",
                    $"The command log lost commands: {cmdTotalBefore} + {added} sent, {cmdTotalAfter} after."));
            if (cmdTotalAfter > cmdTotalBefore + added)
                found.Add(V("command-log-unsent",
                    $"The command log gained {cmdTotalAfter - cmdTotalBefore - added} commands that were not sent to the " +
                    $"players ({cmdTotalBefore} + {added} sent, {cmdTotalAfter} after); every later joiner replays them."));
            if (unauth && (cmdTotalAfter != cmdTotalBefore || wd.mapCmds.Count != mapKeysBefore.Count ||
                                    !ReferenceEquals(tmpBefore, wd.tmpMapCmds) ||
                                    (wd.tmpMapCmds?.Values.Sum(l => l.Count) ?? 0) != tmpTotalBefore))
                found.Add(V("command-log-changed", "The command log changed during an unauthenticated datagram."));
            // A join point started after a map command of its tick moves one tick on, and the server logs it.
            var joinPointMoved = !joinPointBefore && wd.CreatingJoinPoint &&
                                 id is Packets.Client_Autosaving or Packets.Client_Desynced &&
                                 joinPointMovedTo == gameTimerBefore + 1 && server.gameTimer == gameTimerBefore + 1;
            if (gameTimerBefore != server.gameTimer && !debugClear && !joinPointMoved)
                found.Add(V("game-timer", $"The game timer moved from {gameTimerBefore} to {server.gameTimer}."));

            foreach (var key in wd.mapCmds.Keys)
                if (key != ScheduledCommand.Global && !mapKeysBefore.Contains(key) && !WorldMapIds.Contains(key))
                    connNewMapIds.Add(key);
            if (connNewMapIds.Count > MaxNewMapIdsPerConnection && !connMapIdsReported)
            {
                connMapIdsReported = true;
                found.Add(V("command-log-map-ids",
                    $"One connection added commands for {connNewMapIds.Count} map ids the log did not hold, the server " +
                    $"holds {wd.mapData.Count} maps; the bound is {MaxNewMapIdsPerConnection}. The command log now has " +
                    $"{wd.mapCmds.Count} map entries.", connNewMapIds.Count));
            }
        }
        else if (!worldReplacedThisInput)
        {
            found.Add(V("command-log-replaced", "The command log was replaced without a legitimate join point."));
        }

        foreach (var raw in aliceCapture)
        {
            if (raw.Length == 0 || (Packets)(raw[0] & 0x3F) != Packets.Server_Command || (raw[0] & 0xC0) != 0)
                continue;
            var cmd = new ServerCommandPacket();
            cmd.Bind(new PacketReader(new ByteReader(raw[1..])));

            // Command types only the server issues, undefined ones, and the vote values only the server sends (a client
            // votes a speed or resets its own or a tickable's vote). When the attacker leaves, the server itself resets
            // its votes with PlayerResetGlobal under the attacker's id, so that value counts only while it stays.
            var serverOnly = cmd.type is CommandType.PauseAll or CommandType.CreateJoinPoint or CommandType.InitPlayerData ||
                             (byte)cmd.type > (byte)CommandType.PlayerCount ||
                             cmd.type == CommandType.TimeSpeedVote && cmd.data.Length > 0 &&
                             (cmd.data[0] == (byte)TimeVote.ResetGlobal ||
                              cmd.data[0] == (byte)TimeVote.PlayerResetGlobal && !attackerLeft);
            if (id == Packets.Client_Command && cmd.playerId == attackerId && serverOnly)
                found.Add(V("forged-command",
                    $"The server relayed a client command of type {cmd.type} ({(byte)cmd.type}) on map {cmd.mapId} to every player."));

            var pause = cmd.type == CommandType.PauseAll ||
                        cmd.type == CommandType.TimeSpeedVote && cmd.data.Length > 0 && cmd.data[0] == (byte)TimeVote.ResetGlobal;
            if (pause && id is not (Packets.Client_JoinData or Packets.Client_Desynced))
                found.Add(V("pause", $"The server paused the game ({cmd.type})" +
                                     (id == Packets.Client_Command && cmd.playerId == attackerId
                                         ? ", a forged client command."
                                         : ".")));
        }

        // Init data that a joiner started must end, set or abandoned, once that joiner has gone; until it does, every
        // later joiner waits for it.
        if (attackerLeft && server.InitDataState == InitDataState.Requested)
            found.Add(V("init-data-stuck",
                "The attacker left while the server's init data was requested and it stays requested: every later " +
                $"joiner waits forever. Log: {string.Join(" | ", recentLog.Select(l => Trim(l, 200)))}"));

        // The init data the attacker set is what an honest player's /mods reads.
        if (State == FuzzState.AwaitInitData && initDataBefore == null && server.InitData != null)
        {
            var modsBound = AllocBase + AllocFactor * sentForPacket;
            var modsAlloc0 = GC.GetAllocatedBytesForCurrentThread();
            Alice.HandleReceive(Raw(new ClientChatPacket { msg = "/mods" }), true);
            var modsAlloc = GC.GetAllocatedBytesForCurrentThread() - modsAlloc0;
            if (modsAlloc > modsBound)
                found.Add(V("honest-action-cost",
                    $"An honest player's /mods allocated {modsAlloc:N0} bytes after the attacker set the init data; " +
                    $"the bound is {modsBound:N0}.", modsAlloc));
        }

        // An honest player's valid packet is still handled.
        var keepAliveId = Alice.keepAliveId;
        try
        {
            Alice.HandleReceive(Raw(new ClientKeepAlivePacket(keepAliveId, 0, false, 0)), false);
        }
        catch (Exception e)
        {
            found.Add(V("server-unusable", $"An honest keep-alive threw {e.GetType().Name}: {e.Message}", fatal: true));
            return true;
        }

        if (Alice.keepAliveId != keepAliveId + 1 || Alice.conn.State != ConnectionStateEnum.ServerPlaying)
        {
            found.Add(V("server-unusable", "An honest keep-alive was not handled.", fatal: true));
            return true;
        }

        // One step of the server loop (the part of Run before the tick), the periodic command log save included.
        var aliceLoop = aliceConn.BytesSent;
        var bobLoop = bobConn.BytesSent;
        try
        {
            server.freezeManager.Tick();
            server.queue.RunQueue(ServerLog.Error);
            TickNetMethod.Invoke(server, null);
        }
        catch (Exception e)
        {
            var inner = e is TargetInvocationException { InnerException: { } x } ? x : e;
            found.Add(V("server-loop", $"The server loop step threw {inner}", fatal: true));
            return true;
        }

        foreach (var (name, sent) in new[] { ("alice", aliceConn.BytesSent - aliceLoop), ("bob", bobConn.BytesSent - bobLoop) })
            if (sent > LoopBytesBase)
                found.Add(V("honest-send", $"The loop step after one datagram sent {sent:N0} bytes to {name}; the bound is {LoopBytesBase:N0}.", sent));

        if (!float.IsFinite(server.serverTimePerTick) || server.serverTimePerTick < MultiplayerServer.StandardTimePerTick)
            found.Add(V("server-loop",
                $"serverTimePerTick is {server.serverTimePerTick} after the loop step; the loop's clock cannot advance."));

        return false;
    }

    /// A join point issued to the attacker that stays open blocks every joiner (they wait in ServerLoading) and every
    /// honest autosave ("already creating one"); an honest issuer finishes or leaves.
    private void CheckOpenJoinPoint(FuzzInput input, List<Violation> found)
    {
        // PlayerManager.givenColors is static and keeps a color for every username that ever joined.
        var remembered = PlayerManager.givenColors.Count - givenColorsAtBuild;
        if (remembered > MaxRememberedNames && !givenColorsReported)
        {
            givenColorsReported = true;
            found.Add(new Violation("given-colors",
                $"PlayerManager.givenColors holds {remembered} more usernames than when this server was built; the bound " +
                $"is {MaxRememberedNames}.", input.Datagrams[^1], remembered) { Index = input.Datagrams.Count - 1 });
        }

        var wd = Server.worldData;
        if (wd.CreatingJoinPoint && wd.JoinPointIssuerId == Attacker.id && Attacker.conn.State != ConnectionStateEnum.Disconnected)
        {
            openJoinPointDatagrams += input.Datagrams.Count;
            if (openJoinPointDatagrams > MaxOpenJoinPointDatagrams && !dropAttackerForJoinPoint)
            {
                dropAttackerForJoinPoint = true;
                found.Add(new Violation("join-point-left-open",
                    $"A join point issued to the attacker is still open after {openJoinPointDatagrams} more datagrams; " +
                    "joiners wait in ServerLoading and honest autosaves are refused until it ends.",
                    input.Datagrams[^1], openJoinPointDatagrams) { Index = input.Datagrams.Count - 1 });
            }
        }
        else
        {
            openJoinPointDatagrams = 0;
        }
    }

    private static readonly Regex InnerType = new(@"---> ([\w.`+]+?):", RegexOptions.Compiled);
    private static readonly Regex TopType = new(@"([\w.`+]+Exception):", RegexOptions.Compiled);

    public static string InnermostExceptionType(string line)
    {
        var inner = InnerType.Matches(line);
        if (inner.Count > 0) return inner[^1].Groups[1].Value;
        var top = TopType.Match(line);
        return top.Success ? top.Groups[1].Value : "?";
    }

    /// The first stack frames of the innermost exception in a logged exception text.
    public static string ThrowSite(string line)
    {
        var inner = InnerType.Matches(line);
        var from = inner.Count > 0 ? inner[^1].Index : 0;
        var frames = line[from..].Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("at ", StringComparison.Ordinal))
            .Take(4);
        return string.Join(" | ", frames);
    }

    /// A read past the end of the packet: BitConverter's message for a scalar read, or an index error raised while the
    /// packet is bound (ReadByte), which the JIT may inline into the binder, so the binder's frame is accepted too.
    /// The JIT may also inline the binder and the reader into the typed packet invoker, so the throw site then reads as
    /// the invoker. Such a read is decided by decoding the payload offline (see TruncatedInInvoker).
    public static bool ThrownByReader(string line)
    {
        if (line.Contains("is not long enough to read a value of the specified type")) return true;
        var site = ThrowSite(line);
        if (site.Contains("Multiplayer.Common.ByteReader.") || site.Contains("System.BitConverter.")) return true;
        var type = InnermostExceptionType(line);
        if (type == "System.IndexOutOfRangeException" &&
            (site.Contains(".Bind(") || site.Contains("<.cctor>") ||
             site.StartsWith("at Multiplayer.Common.ConnectionBase.HandleReceiveFragment(")))
            return true;
        return site.StartsWith(InvokerFramePrefix, StringComparison.Ordinal) && TruncatedInInvoker(line, site, type);
    }

    private const string InvokerFramePrefix = "at TypedPacketHandlerInvoker_";

    private static readonly Regex HandlingPacket = new(
        @"Exception handling packet (\w+) in state \w+ \(first (\d+)/(\d+) bytes: ([0-9a-fA-F]*)\)",
        RegexOptions.Compiled);

    private static readonly Lazy<Dictionary<Packets, Type>> PacketStructs = new(() =>
        typeof(IPacket).Assembly.GetTypes()
            .Where(t => t.IsValueType && typeof(IPacket).IsAssignableFrom(t))
            .Select(t => (Type: t, Def: t.GetCustomAttribute<PacketDefinitionAttribute>()))
            .Where(x => x.Def != null)
            .ToDictionary(x => x.Def!.packet, x => x.Type));

    /// The innermost frame is the typed invoker of the packet in the log line, the exception is one a short read
    /// raises, and binding the logged payload offline through the packet's struct throws one too. A handler body
    /// inlined into the invoker leaves the payload bindable, so its exception stays a handler-exception.
    private static bool TruncatedInInvoker(string line, string site, string type)
    {
        if (type != "System.IndexOutOfRangeException" && type != "System.ArgumentException") return false;

        var m = HandlingPacket.Match(line);
        if (!m.Success || !Enum.TryParse(m.Groups[1].Value, out Packets packet)) return false;
        if (!site.StartsWith($"{InvokerFramePrefix}{packet}_", StringComparison.Ordinal)) return false;

        // The log shows at most the first bytes of a payload: a shortened one cannot be decoded.
        var hex = m.Groups[4].Value;
        if (m.Groups[2].Value != m.Groups[3].Value || hex.Length != 2 * int.Parse(m.Groups[2].Value)) return false;
        if (!PacketStructs.Value.TryGetValue(packet, out var structType)) return false;

        var payload = Convert.FromHexString(hex);
        var bind = structType.GetMethod(nameof(IPacket.Bind), [typeof(PacketBuffer)]);
        if (bind == null) return false;

        try
        {
            bind.Invoke(Activator.CreateInstance(structType), [new PacketReader(new ByteReader(payload))]);
            return false;
        }
        catch (TargetInvocationException e)
        {
            return e.InnerException is IndexOutOfRangeException or ArgumentException;
        }
    }

    private static string FirstLine(string s)
    {
        var nl = s.IndexOf('\n');
        return nl < 0 ? s : s[..nl];
    }

    private void ResetInitData()
    {
        var waiting = new TaskCompletionSource<ServerInitData?>();
        waiting.SetResult(null);
        InitDataSourceField.SetValue(Server, waiting);
    }

    private string FirstLog() => recentLog.Count == 0 ? "(none)" : Trim(recentLog[0], 300);

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max] + "...";

    private HonestView[] HonestViews() => [View(Alice), View(Bob)];

    private HonestView View(ServerPlayer p) => new(
        Server.playerManager.Players.Contains(p), p.conn.State, p.status, p.FactionId, p.frozen, p.currentMapId,
        p.hasJoined, ((FuzzConnection)p.conn).Closed, p.keepAliveId, p.frameTime, p.ticksBehind, p.simulating, p.color);

    private readonly record struct HonestView(
        bool Listed, ConnectionStateEnum ConnState, PlayerStatus Status, int Faction, bool Frozen, int MapId,
        bool HasJoined, bool Closed, int KeepAliveId, float FrameTime, int TicksBehind, bool Simulating, ColorRGB Color);

    private static List<(byte FragId, FragmentedPacket Packet)> Pending(ConnectionBase conn) =>
        ((List<(byte, FragmentedPacket)>)FragmentsField.GetValue(conn)!).ToList();

    internal static long PendingBytes(ConnectionBase conn)
    {
        var list = (List<(byte, FragmentedPacket)>)FragmentsField.GetValue(conn)!;
        long sum = 0;
        foreach (var (_, packet) in list)
            sum += packet.ReceivedSize;
        return sum;
    }

    // ---- stored world files ----

    /// The files under Saved/: world.dat, session.dat and maps/<id>.dat (the base save, which only a join point writes),
    /// and world_cmds.dat, maps/<id>_cmds.dat and state.bin (the command log and its tick, which a join point and the
    /// command log save write). Any other file (a .tmp, a .bad, cut.bin) must not appear.
    ///
    /// After an input from an unauthenticated connection nothing may change. After a logged-in attacker's input the base
    /// save may change only when the attacker, as the join point's issuer, uploaded the world for it (an honest issuer
    /// does that too; F-7), and the command log files only when a command log save or a join point wrote them during the
    /// input (any joined client's commands reach them that way). The command log itself is checked in memory per
    /// datagram. Files the harness writes (its own join points) are baselined right after.
    private void CheckFiles(Datagram last, int index, bool full, List<Violation> found)
    {
        if (!IsBootstrap)
        {
            var stat = StatSaved();
            var statChanged = stat.Count != savedStat.Count ||
                              stat.Any(kv => !savedStat.TryGetValue(kv.Key, out var old) || old != kv.Value);
            if (full || statChanged)
            {
                var now = ReadSavedFiles();
                var changed = now.Keys.Union(savedFiles.Keys)
                    .Where(k => !now.TryGetValue(k, out var a) || !savedFiles.TryGetValue(k, out var b) ||
                                !a.AsSpan().SequenceEqual(b))
                    .ToList();

                var disallowed = changed.Where(k => !FileChangeAllowed(k)).ToList();
                if (disallowed.Count > 0)
                    found.Add(new Violation("stored-world-files",
                        $"Files under Saved/ changed: {string.Join(", ", disallowed)} (world replaced by its issuer: " +
                        $"{worldReplacedThisInput}, command log saved: {commandLogSavedThisInput}).", last) { Index = index });

                savedFiles = now;
            }

            savedStat = stat;
        }

        // On a bootstrap server anyone may log in (there is no password) and the first to send Client_JoinData
        // configures it, so the files may appear in both bootstrap states; on a normal server never.
        if (!IsBootstrap && (File.Exists(BootstrapSettingsPath) || File.Exists(BootstrapSavePath)))
        {
            DeleteBootstrapFiles();
            found.Add(new Violation("bootstrap-files", $"settings.toml or save.zip was written in the {State} state.", last)
                { Index = index });
        }
    }

    private bool FileChangeAllowed(string relative)
    {
        if (Unauthenticated) return false;
        var name = relative.Replace('\\', '/');
        var isBase = name is "world.dat" or "session.dat" ||
                     name.StartsWith("maps/") && name.EndsWith(".dat") && !name.EndsWith("_cmds.dat") &&
                     int.TryParse(name[5..^4], out _);
        var isLog = name is "world_cmds.dat" or "state.bin" ||
                    name.StartsWith("maps/") && name.EndsWith("_cmds.dat") && int.TryParse(name[5..^9], out _);
        if (isBase) return worldReplacedThisInput;
        if (isLog) return worldReplacedThisInput || commandLogSavedThisInput;
        return false;
    }

    private void Rebaseline()
    {
        savedFiles = ReadSavedFiles();
        savedStat = StatSaved();
    }

    private Dictionary<string, byte[]> ReadSavedFiles()
    {
        var saved = Path.Combine(dataDir, "Saved");
        if (!Directory.Exists(saved)) return new();
        return Directory.GetFiles(saved, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(saved, f), File.ReadAllBytes);
    }

    private Dictionary<string, (long, DateTime)> StatSaved()
    {
        var saved = new DirectoryInfo(Path.Combine(dataDir, "Saved"));
        if (!saved.Exists) return new();
        return saved.EnumerateFiles("*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(saved.FullName, f.FullName), f => (f.Length, f.LastWriteTimeUtc));
    }

    private void DeleteBootstrapFiles()
    {
        foreach (var path in new[] { BootstrapSettingsPath, BootstrapSavePath, BootstrapSettingsPath + ".tmp", BootstrapSavePath + ".tmp" })
            if (File.Exists(path))
                File.Delete(path);
    }

    private static byte[] Pattern(int length, int salt)
    {
        var b = new byte[length];
        for (var i = 0; i < length; i++) b[i] = (byte)(i * 31 + salt * 7 + (i >> 12));
        return b;
    }

    private static byte[] Cmd(CommandType type, int tick, int mapId) =>
        ScheduledCommand.Serialize(new ScheduledCommand(type, tick, 0, mapId, 0, []));

    private void RestoreGlobals()
    {
        ServerLog.detailEnabled = previousDetail;
        ServerLog.verboseEnabled = previousVerbose;
        Console.SetOut(previousOut);
        (ServerBootstrapState.SettingsPath, ServerBootstrapState.SavePath, ServerBootstrapState.SavedWorldPath) =
            previousBootstrapPaths;
    }

    /// Restores the globals the constructor set and deletes the data directory, a bootstrap server's files included. The
    /// constructor calls it when it fails.
    public void Dispose()
    {
        ConfiguratorField.SetValue(null, null);
        MultiplayerServer.instance = null;
        RestoreGlobals();
        try { Directory.Delete(dataDir, true); }
        catch (IOException) { }
    }

    /// Counts the lines and characters ServerLog.Detail and Verbose print, without keeping them.
    private sealed class CountingWriter : TextWriter
    {
        public int Lines;
        public long Chars;
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value) => Chars++;
        public override void Write(string? value) => Chars += value?.Length ?? 0;
        public override void WriteLine() => Lines++;

        public override void WriteLine(string? value)
        {
            Lines++;
            Chars += value?.Length ?? 0;
        }
    }
}

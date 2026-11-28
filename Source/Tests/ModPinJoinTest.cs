using System.Diagnostics;
using LiteNetLib;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Task 13: the pinned reference in the join. The one polling fixture of plan 2: the server runs on its own thread
// and the test thread reads only the player count and the clients' volatile statics until the server has stopped.
[TestFixture]
[NonParallelizable]
public class ModPinJoinTest
{
    private static readonly DateTime PinnedAt = new(2026, 11, 14, 19, 0, 0, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private readonly List<string> logs = [];
    private readonly List<Action> teardown = [];
    private MultiplayerServer server = null!;
    private EventRecorder events = null!;
    private Thread? serverThread;
    private int port;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        lock (logs) logs.Clear();
        ServerLog.info = s => { lock (logs) logs.Add(s); };
        ServerLog.error = s => { lock (logs) logs.Add(s); };
        PinnedJoiningState.Reached = null;
        PinnedJoiningState.DefInfos = [];
        PinnedJoiningState.ExpectJoin = true;
        PinnedJoiningState.Password = null;
        LeavingJoiningState.Reached = null;
        SupplyingLeavingJoiningState.Reached = null;
    }

    [TearDown]
    public void TearDown()
    {
        StopServer();
        foreach (var action in teardown) action();
        teardown.Clear();
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static ClientInitDataPacket Reference(string version, params (string name, int count, int hash)[] defs) =>
        new()
        {
            rwVersion = version,
            debugOnlySyncCmds = [],
            hostOnlySyncCmds = [],
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = defs.Select(d => new KeyedDefInfo { name = d.name, count = d.count, hash = d.hash }).ToArray(),
            includeConfigs = false,
            rawMods = ClientInitDataPacket.ModData.ListBinder.Serialize([])
        };

    private static byte[] PinBytes(ClientInitDataPacket packet) =>
        ModPin.Encode(ModPin.PayloadOf(packet), "dylan", PinnedAt);

    // modpin.bin and the modpin.build this build writes for it, so the start loads the pin.
    private void WritePin(ClientInitDataPacket packet)
    {
        WriteLegacyPin(packet);
        File.WriteAllText(Path.Combine(dir.Path, ModPin.BuildFileName),
            MpVersion.Version + "\n" + HistoryText.Sha256Hex(PinBytes(packet)) + "\n");
    }

    // modpin.bin alone, as every build before Task 9 left it.
    private void WriteLegacyPin(ClientInitDataPacket packet) =>
        File.WriteAllBytes(Path.Combine(dir.Path, ModPin.FileName), PinBytes(packet));

    private void Start(bool standalone, Action<MultiplayerServer> arrange)
    {
        server = MultiplayerServer.instance = new MultiplayerServer(new ServerSettings
        {
            gameName = "Test",
            direct = true,
            directAddress = "127.0.0.1:0",
            lan = false,
            autoJoinPoint = 0
        })
        {
            running = true
        };
        server.worldData.savedGame = Array.Empty<byte>();
        events = new EventRecorder(server);

        if (standalone)
        {
            server.IsStandaloneServer = true;
            server.modPin = new ModPin(server, dir.Path);
        }

        Assert.That(server.settings.TryParseEndpoints(out var endpoints), Is.Null);
        Assert.That(LiteNetManager.Create(server, endpoints, out var liteNet), Is.True);
        server.netManagers.Add(liteNet);
        port = liteNet.netManagers[0].manager.LocalPort;

        arrange(server);

        serverThread = new Thread(server.Run) { IsBackground = true };
        server.serverThread = serverThread;
        serverThread.Start();
    }

    private void StopServer()
    {
        if (serverThread == null) return;
        server.running = false;
        serverThread.Join(TimeSpan.FromSeconds(5));
        serverThread = null;
    }

    private static bool WaitUntil(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 10_000)
        {
            if (condition()) return true;
            Thread.Sleep(50);
        }

        return condition();
    }

    private PinnedNetListener Connect(Type stateType, Func<ConnectionBase, MpConnectionState> create)
    {
        var listener = new PinnedNetListener(stateType, create);
        var client = new NetManager(listener);
        client.Start();
        client.Connect("127.0.0.1", port, "");
        teardown.Add(() => client.Stop());
        new Thread(() =>
        {
            while (client.IsRunning)
            {
                client.PollEvents();
                Thread.Sleep(20);
            }
        }) { IsBackground = true }.Start();
        return listener;
    }

    private PinnedNetListener ConnectPinned() =>
        Connect(typeof(PinnedJoiningState), c => new PinnedJoiningState(c));

    private PinnedNetListener ConnectPlain() =>
        Connect(typeof(TestJoiningState), c => new TestJoiningState(c));

    private static void PinOn(MultiplayerServer s) =>
        HistoryTestSettings.Change(s, h => h with { Mods = h.Mods with { Pin = PinMode.On } });

    private List<string> Logs()
    {
        lock (logs) return logs.ToList();
    }

    private int Count(string text) => Logs().Count(l => l == text);

    [Test]
    public void PinnedServer_SendsNoInitDataRequest_AndTheJoinerJoins()
    {
        WritePin(Reference(GameLine.Name + ".4633", ("ThingDef", 1, 1)));
        Start(true, s =>
        {
            PinOn(s);
            s.modPin!.LoadAtStart();
        });
        PinnedJoiningState.DefInfos = [new KeyedDefInfo { name = "ThingDef", count = 1, hash = 1 }];
        ConnectPinned();

        Assert.That(WaitUntil(() => PinnedJoiningState.Reached == "worldData"), Is.True,
            "reached " + PinnedJoiningState.Reached);
    }

    [Test]
    public void HostedJoin_GetsTheInitDataRequestAsToday()
    {
        Start(false, _ => { });
        var listener = ConnectPlain();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        StopServer();
        Assert.That(server.modPin, Is.Null);
        Assert.That(server.InitData, Is.Not.Null);
        Assert.That(server.InitData!.ModsHash, Is.EqualTo(""));
    }

    [Test]
    public void ArmedVerifiedLogin_GetsARequestBeforeUsernameOk_ThenJoins()
    {
        WritePin(Reference(GameLine.Name + ".4633", ("ThingDef", 1, 1)));
        Start(true, s =>
        {
            PinOn(s);
            s.modPin!.LoadAtStart();
            s.modPin.IsVerified = p => p.Username == "test1";
            s.modPin.Arm("test1", "console");
        });
        var listener = ConnectPlain();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        StopServer();
        Assert.That(ModPin.Decode(File.ReadAllBytes(server.modPin!.FilePath)).PinnedBy, Is.EqualTo("test1"));
        Assert.That(server.InitData!.RwVersion, Is.EqualTo(GameLine.Name + ".0"));
        Assert.That(server.modPin.ArmedName, Is.Null);
        Assert.That(Logs().Any(l => l.StartsWith($"Mods: test1 replaced the mod reference (RimWorld {GameLine.Name}.0, 0 def types, hash ")),
            Is.True);
    }

    [Test]
    public void JoinerWithOtherDefHashes_GetsJoinData_IsNotJoined_AndM6AppearsOnce()
    {
        WritePin(Reference(GameLine.Name + ".4633", ("ThingDef", 1, 1), ("PawnKindDef", 1, 1)));
        Start(true, s =>
        {
            PinOn(s);
            s.modPin!.LoadAtStart();
        });
        PinnedJoiningState.ExpectJoin = false;
        PinnedJoiningState.DefInfos = [new KeyedDefInfo { name = "ThingDef", count = 2, hash = 1 }];

        for (var round = 0; round < 2; round++)
        {
            PinnedJoiningState.Reached = null;
            ConnectPinned();
            Assert.That(WaitUntil(() => PinnedJoiningState.Reached == "joinData"), Is.True);
            Assert.That(WaitUntil(() => server.playerManager.Players.Count == 0), Is.True);
        }

        StopServer();
        Assert.That(PinnedJoiningState.Reached, Is.EqualTo("joinData"));
        Assert.That(
            Count("Mods: test1 differs from the mod reference in 2 of 2 def types (first: ThingDef Count_Diff). Not joined."),
            Is.EqualTo(1));
        var mismatches = events.Events.Where(e => e.Kind == "mods.mismatch").ToList();
        Assert.That(mismatches, Has.Count.EqualTo(1));
        Assert.That(mismatches[0].Data!["count"], Is.EqualTo("2"));
        Assert.That(mismatches[0].Data!["first"], Is.EqualTo("ThingDef Count_Diff"));
        Assert.That(mismatches[0].Text, Is.EqualTo("Mods: test1 differs from the mod reference."));
    }

    [Test]
    public void JoinerWithOtherHandlerList_IsNotJoined()
    {
        WritePin(Reference(GameLine.Name + ".4633", ("ThingDef", 1, 1), ("SyncHandlers", 4, 10)));
        Start(true, s =>
        {
            PinOn(s);
            s.modPin!.LoadAtStart();
        });
        PinnedJoiningState.ExpectJoin = false;
        PinnedJoiningState.DefInfos =
        [
            new KeyedDefInfo { name = "ThingDef", count = 1, hash = 1 },
            new KeyedDefInfo { name = "SyncHandlers", count = 4, hash = 11 }
        ];

        ConnectPinned();
        Assert.That(WaitUntil(() => PinnedJoiningState.Reached == "joinData"), Is.True);
        Assert.That(WaitUntil(() => server.playerManager.Players.Count == 0), Is.True);

        StopServer();
        Assert.That(Logs().Any(l => l.Contains("(first: SyncHandlers Hash_Diff)")), Is.True);
    }

    [Test]
    public void RealisticInitDataRequest_KeepsTheModListRefusal()
    {
        Start(true, s =>
        {
            PinOn(s);
            s.modPin!.IsVerified = _ => true;
            s.modPin.Arm("test1", "console");
        });
        var listener = Connect(typeof(BadModsJoiningState), c => new BadModsJoiningState(c));

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        StopServer();
        Assert.That(server.InitData, Is.Null);
        Assert.That(File.Exists(server.modPin!.FilePath), Is.False);
        Assert.That(Logs().Any(l => l.Contains("Refused the init data of")), Is.True);
        Assert.That(listener.RefusalBytes, Is.Not.Null);
    }

    [Test]
    public void WrongPassword_LeavesTheArming()
    {
        WritePin(Reference(GameLine.Name + ".4633", ("ThingDef", 1, 1)));
        Start(true, s =>
        {
            PinOn(s);
            TestServers.SetServerPassword(s, "pw");
            s.modPin!.LoadAtStart();
            s.modPin.IsVerified = _ => true;
            s.modPin.Arm("test1", "console");
        });
        PinnedJoiningState.Password = "wrong";
        var listener = ConnectPinned();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        StopServer();
        Assert.That(server.modPin!.ArmedName, Is.EqualTo("test1"));
        Assert.That(Logs().Any(l => l.Contains("logged in while armed")), Is.False);
    }

    [Test]
    public void ArmedLoginThatLeavesWithoutAnswering_LeavesTheArming()
    {
        var reference = Reference(GameLine.Name + ".4633", ("ThingDef", 1, 1));
        WritePin(reference);
        Start(true, s =>
        {
            PinOn(s);
            s.modPin!.LoadAtStart();
            s.modPin.IsVerified = p => p.Username == "test1";
            s.modPin.Arm("test1", "console");
        });
        Connect(typeof(LeavingJoiningState), c => new LeavingJoiningState(c));

        Assert.That(WaitUntil(() => LeavingJoiningState.Reached == "left"), Is.True);
        Assert.That(WaitUntil(() => server.playerManager.Players.Count == 0), Is.True);
        StopServer();
        Assert.That(server.modPin!.ArmedName, Is.EqualTo("test1"));
        Assert.That(File.ReadAllBytes(server.modPin.FilePath), Is.EqualTo(PinBytes(reference)));
    }

    [Test]
    public void UnverifiedArmedLogin_GetsNoRequest_AndTheArmingStays()
    {
        WritePin(Reference(GameLine.Name + ".4633", ("ThingDef", 1, 1)));
        Start(true, s =>
        {
            PinOn(s);
            s.modPin!.LoadAtStart();
            s.modPin.Arm("test1", "console");
        });
        PinnedJoiningState.DefInfos = [new KeyedDefInfo { name = "ThingDef", count = 1, hash = 1 }];
        ConnectPinned();

        Assert.That(WaitUntil(() => PinnedJoiningState.Reached == "worldData"), Is.True,
            "reached " + PinnedJoiningState.Reached);
        StopServer();
        Assert.That(server.modPin!.ArmedName, Is.EqualTo("test1"));
        Assert.That(Logs().Count(l => l.StartsWith("Mods: test1 logged in while armed")), Is.EqualTo(1));
    }

    [Test]
    public void PinOnWithoutAReference_RefusesANonAdmin()
    {
        Start(true, PinOn);
        var listener = ConnectPlain();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        StopServer();
        Assert.That(server.InitData, Is.Null);
        Assert.That(Count("Mods: refused test1: the server has no mod reference and test1 is not a verified admin."),
            Is.EqualTo(1));
    }

    [Test]
    public void PinFromAnotherBuild_RefusesANonAdmin_WithTheNewBuildText()
    {
        WritePin(Reference(GameLine.Name + ".4633", ("ThingDef", 1, 1)));
        File.WriteAllText(Path.Combine(dir.Path, ModPin.BuildFileName), "0.11.5+0000000\n");
        Start(true, s => { PinOn(s); s.modPin!.LoadAtStart(); });
        var listener = ConnectPlain();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        var refusal = ClientLoginPolicy.ReadRefusal(listener.RefusalBytes);
        Assert.That(refusal!.Value.Text, Is.EqualTo(ModPin.NewBuildText));
    }

    // I-1 of the whole-branch review: a pin without modpin.build (the live pin at the switch release) counts as another
    // build, so a friend who joins before the owner gets the new build text and never sees the old mod list.
    [Test]
    public void PinWithoutModpinBuild_RefusesANonAdmin_WithTheNewBuildText()
    {
        WriteLegacyPin(Reference(GameLine.Name + ".4633", ("ThingDef", 1, 1)));
        Start(true, s => { PinOn(s); s.modPin!.LoadAtStart(); });
        var listener = ConnectPlain();

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        var refusal = ClientLoginPolicy.ReadRefusal(listener.RefusalBytes);
        Assert.That(refusal, Is.Not.Null, "the server refused the join");
        Assert.That(refusal!.Value.Text, Is.EqualTo(ModPin.NewBuildText));
        StopServer();
        Assert.That(server.InitData, Is.Null);
    }

    // I-1 of the Task 9 review. The join tests stand in for the first admin with the armed account's verified login.
    private byte[] StartOnAnotherBuild(Type stateType, Func<ConnectionBase, MpConnectionState> create,
        out PinnedNetListener listener)
    {
        WritePin(Reference(GameLine.Name + ".4633", ("ThingDef", 1, 1)));
        var before = PinBytes(Reference(GameLine.Name + ".4633", ("ThingDef", 1, 1)));
        File.WriteAllText(Path.Combine(dir.Path, ModPin.BuildFileName),
            "0.11.5+0000000\n" + HistoryText.Sha256Hex(before) + "\n");
        Start(true, s =>
        {
            PinOn(s);
            s.modPin!.LoadAtStart();
            s.modPin.IsVerified = p => p.Username == "test1";
            s.modPin.Arm("test1", "console");
        });
        listener = Connect(stateType, create);
        return before;
    }

    [Test]
    public void PinFromAnotherBuild_ASupplierWhoLeavesBeforeTheWorldRequest_StoresNothing()
    {
        var buildPath = Path.Combine(dir.Path, ModPin.BuildFileName);
        var before = StartOnAnotherBuild(typeof(SupplyingLeavingJoiningState), c => new SupplyingLeavingJoiningState(c),
            out var listener);
        var buildBefore = File.ReadAllText(buildPath);

        Assert.That(WaitUntil(() => SupplyingLeavingJoiningState.Reached == "joinData"), Is.True,
            "reached " + SupplyingLeavingJoiningState.Reached);
        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        Assert.That(WaitUntil(() => server.playerManager.Players.Count == 0), Is.True);
        StopServer();

        Assert.That(File.ReadAllBytes(server.modPin!.FilePath), Is.EqualTo(before));
        Assert.That(File.ReadAllText(buildPath), Is.EqualTo(buildBefore));
        Assert.That(server.InitData, Is.Null);
        Assert.That(server.modPin.BuildChanged, Is.True);
        Assert.That(server.modPin.ArmedName, Is.EqualTo("test1"));
        Assert.That(Count("Mods: test1 left before the join finished on this build. Nothing was pinned, and the " +
                          "server waits for an admin again."), Is.EqualTo(1));
    }

    [Test]
    public void PinFromAnotherBuild_ASupplierWhoReachesTheWorldRequest_PinsWithThisBuild()
    {
        var buildPath = Path.Combine(dir.Path, ModPin.BuildFileName);
        var before = StartOnAnotherBuild(typeof(TestJoiningState), c => new TestJoiningState(c), out var listener);

        Assert.That(WaitUntil(() => listener.Disconnected), Is.True);
        Assert.That(WaitUntil(() => server.playerManager.Players.Count == 0), Is.True);
        StopServer();

        var stored = File.ReadAllBytes(server.modPin!.FilePath);
        Assert.That(stored, Is.Not.EqualTo(before));
        Assert.That(ModPin.Decode(stored).PinnedBy, Is.EqualTo("test1"));
        Assert.That(File.ReadAllText(buildPath), Is.EqualTo(MpVersion.Version + "\n" + HistoryText.Sha256Hex(stored) + "\n"));
        Assert.That(File.ReadAllBytes(server.modPin.PrevFilePath), Is.EqualTo(before));
        Assert.That(server.modPin.BuildChanged, Is.False);
        Assert.That(server.modPin.Pinned, Is.True);
        Assert.That(server.modPin.ArmedName, Is.Null);
    }
}

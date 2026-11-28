using System.Reflection;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests.Fuzz;

/// One small deterministic test per server defect the packet fuzzer found (docs/server-fuzzing.md lists them). Each
/// asserts the behaviour the server should have, so it fails until the defect is fixed; [Explicit] keeps the default
/// suite green until then and is removed once the defect is fixed. Every packet goes through
/// ServerPlayer.HandleReceive, the entry the network layer calls.
[TestFixture]
[NonParallelizable]
public class FuzzFindingsTest
{
    private const string Pw = "pw";
    private List<string> logs = null!;
    private string dir = null!;

    [SetUp]
    public void SetUp()
    {
        logs = new List<string>();
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        dir = Directory.CreateTempSubdirectory("mp-fuzz-finding-").FullName;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        Directory.Delete(dir, true);
    }

    // ---- F-1 ----

    // Fixed (final sweep L-14): the buffer grows with the bytes that arrive, up to the declared total.
    [Test]
    public void F1_FragmentHeader_AllocatesNothingForItsDeclaredTotal()
    {
        var server = NewServer();
        var mallory = Login(server, "mallory"); // awaits Client_JoinData, which may come in fragments

        // One 12-byte datagram: the first fragment of a Client_JoinData that claims the maximum total size.
        var w = new ByteWriter();
        w.WriteByte((byte)Packets.Client_JoinData | 0x40);
        w.WriteByte(7); // fragment id
        w.WriteUShort(2); // parts
        w.WriteUInt32(ConnectionBase.MaxFragmentPacketTotalSize);
        w.WriteRaw([1, 2, 3, 4]);

        var allocated = Allocated(() => mallory.HandleReceive(new ByteReader(w.ToArray()), true));

        Assert.That(mallory.conn.State, Is.EqualTo(ConnectionStateEnum.ServerJoining), "the connection is kept");
        Assert.That(allocated, Is.LessThan(FuzzHarness.AllocBase), "bytes allocated for a 12-byte datagram");
    }

    // ---- F-2 ----

    // Fixed: init data stayed requested for good when the first joiner left while the server waited for it.
    [Test]
    public void F2_FirstJoinerLeavingDuringInitData_BlocksEveryLaterJoin()
    {
        var server = NewServer(initData: false);
        var first = Login(server, "first");
        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Requested));

        // The network layer reports the peer gone (MpServerNetListener.OnPeerDisconnected).
        server.playerManager.SetDisconnected(first.conn, MpDisconnectReason.NetFailed);

        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Waiting), "init data after its joiner left");

        var second = Login(server, "second");
        Assert.That(Received((FuzzConnection)second.conn, Packets.Server_InitDataRequest), Is.EqualTo(1),
            "the second joiner is asked for the init data instead of waiting for the first one's");
    }

    // ---- F-3 ----

    // Fixed: duplicate def names in Client_InitData left the init data requested for good.
    [Test]
    public void F3_DuplicateDefNames_LeaveInitDataRequested()
    {
        var server = NewServer(initData: false);
        var first = Login(server, "first");

        var init = FuzzHarness.ServerInitPacket();
        init.defInfos = [new KeyedDefInfo { name = "ThingDef" }, new KeyedDefInfo { name = "ThingDef" }];
        Send(first, init);

        Assert.That(first.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected));
        Assert.That(server.InitDataState, Is.Not.EqualTo(InitDataState.Requested),
            "init data is still requested after its joiner was dropped");
    }

    // ---- F-4 ----

    // Fixed: a NaN frame time stopped the server loop's clock for good. Runs the real loop for about two seconds.
    [Test]
    public void F4_NaNFrameTime_StopsTheGameClock_EvenAfterThePlayerLeaves()
    {
        var server = NewServer();
        var mallory = JoinPlaying(server, "mallory");
        Send(mallory, Packets.Client_WorldReady, []); // status Playing: its frame time now counts

        using var pump = new KeepAlivePump(server);
        pump.Players.Add(mallory);
        server.running = true;
        var thread = server.StartServer("fuzz finding F-4");

        Thread.Sleep(400);
        var t1 = server.gameTimer;

        server.Enqueue(() => Send(mallory, new ClientFrameTimePacket(float.NaN)));
        Thread.Sleep(200);
        var t2 = server.gameTimer;
        Thread.Sleep(400);
        var t3 = server.gameTimer;

        // The player leaves and an honest player takes over with a normal frame time.
        server.Enqueue(() =>
        {
            mallory.Disconnect(MpDisconnectReason.ClientLeft);
            pump.Players.Clear();
            var alice = AddHonest(server, "alice");
            alice.status = PlayerStatus.Playing;
            alice.frameTime = MultiplayerServer.StandardTimePerTick;
            pump.Players.Add(alice);
        });
        Thread.Sleep(200);
        var t4 = server.gameTimer;
        Thread.Sleep(400);
        var t5 = server.gameTimer;

        server.running = false;
        thread.Join();

        Assert.That(t1, Is.GreaterThan(150), "the loop advanced the clock before the NaN");
        TestContext.Progress.WriteLine($"F-4 game timer: {t1} {t2} {t3} {t4} {t5}");
        Assert.That(t3, Is.GreaterThan(t2), "the clock advances while the NaN frame time is reported");
        Assert.That(t5, Is.GreaterThan(t4), "the clock advances again after the player left");
    }

    // The second half of the F-4 fix: a time per tick that is not a finite number no longer stops the loop's clock. The
    // handler refuses such frame times, so this test sets one on the player directly.
    [Test]
    public void F4_NaNTimePerTick_DoesNotStopTheGameClock()
    {
        var server = NewServer();
        var alice = AddHonest(server, "alice");
        alice.frameTime = float.NaN;

        using var pump = new KeepAlivePump(server);
        pump.Players.Add(alice);
        server.running = true;
        var thread = server.StartServer("fuzz finding F-4, time per tick");

        Thread.Sleep(200);
        var t1 = server.gameTimer;
        Thread.Sleep(400);
        var t2 = server.gameTimer;

        server.running = false;
        thread.Join();

        Assert.That(t2, Is.GreaterThan(t1), "the clock advances while the time per tick is NaN");
    }

    // A hosted game ignores a non-finite frame time too (ruling A22): honest clients never send one.
    [Test]
    public void F4_NaNFrameTime_IsIgnored_InAHostedGame()
    {
        var server = TestServers.Hosted("host");
        var mallory = TestServers.AddPlayingPlayer(server, "mallory");
        Send(mallory, Packets.Client_WorldReady, []);
        Send(mallory, new ClientFrameTimePacket(16f));

        Send(mallory, new ClientFrameTimePacket(float.NaN));
        Assert.That(mallory.frameTime, Is.EqualTo(16f), "NaN frame time is ignored");
        Send(mallory, new ClientFrameTimePacket(float.PositiveInfinity));
        Assert.That(mallory.frameTime, Is.EqualTo(16f), "infinite frame time is ignored");
        Send(mallory, new ClientFrameTimePacket(float.NegativeInfinity));
        Assert.That(mallory.frameTime, Is.EqualTo(16f), "negative infinite frame time is ignored");
    }

    [Test]
    public void F4_NaNTimePerTick_DoesNotStopTheGameClock_InAHostedGame()
    {
        var server = TestServers.Hosted("host");
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        alice.frameTime = float.NaN;

        using var pump = new KeepAlivePump(server);
        pump.Players.Add(alice);
        server.running = true;
        var thread = server.StartServer("fuzz finding F-4, hosted time per tick");

        Thread.Sleep(200);
        var t1 = server.gameTimer;
        Thread.Sleep(400);
        var t2 = server.gameTimer;

        server.running = false;
        thread.Join();

        Assert.That(t2, Is.GreaterThan(t1), "the clock advances while the time per tick is NaN");
    }

    // ---- F-5 ----

    [Test]
    public void F5_ClientCommand_ForgesServerOnlyCommands()
    {
        var server = NewServer();
        LagFixtures.Attach(server);
        var alice = AddHonest(server, "alice");
        var mallory = JoinPlaying(server, "mallory");
        var before = server.worldData.mapCmds[ScheduledCommand.Global].Count;

        // InitPlayerData is what the server sends on a join; this one tells every client that alice may use dev mode.
        Send(mallory, new ClientCommandPacket(CommandType.InitPlayerData, ScheduledCommand.Global,
            [..BitConverter.GetBytes(alice.id), 1]));
        Send(mallory, new ClientCommandPacket(CommandType.PauseAll, ScheduledCommand.Global, []));
        // The vote reset the server sends as its pause under LowestWins time control.
        Send(mallory, new ClientCommandPacket(CommandType.TimeSpeedVote, ScheduledCommand.Global,
            [(byte)TimeVote.ResetGlobal, 0xFF, 0xFF, 0xFF, 0xFF]));
        Send(mallory, new ClientCommandPacket((CommandType)200, 12345, [1, 2, 3]));

        var forged = server.worldData.mapCmds.Values.SelectMany(l => l)
            .Select(b => ScheduledCommand.Deserialize(new ByteReader(b)))
            .Where(c => c.playerId == mallory.id &&
                        (c.type is CommandType.InitPlayerData or CommandType.PauseAll || (byte)c.type > 9 ||
                         c.type == CommandType.TimeSpeedVote && c.data[0] == (byte)TimeVote.ResetGlobal))
            .Select(c => $"{c.type} on map {c.mapId}").ToList();

        Assert.That(forged, Is.Empty, $"commands relayed to every player and stored in the log (before: {before})");
    }

    // ---- F-6 ----

    // Fixed (final sweep M-4): a second rejoin within PlayerTraffic.RejoinMinSeconds closes the connection, so ten
    // rejoins in a row send the world once after the join.
    [Test]
    public void F6_RequestRejoins_SendTheWorldOnceAfterTheJoin()
    {
        var server = NewServer(worldBytes: 8 << 20);
        AddHonest(server, "alice");
        var mallory = JoinPlaying(server, "mallory");
        var conn = (FuzzConnection)mallory.conn;
        var sentBefore = conn.BytesSent;

        long allocated = 0;
        for (var i = 0; i < 10 && mallory.conn.State != ConnectionStateEnum.Disconnected; i++) // 1-byte datagrams
            allocated += Allocated(() => Send(mallory, Packets.Client_RequestRejoin, []));

        var sent = conn.BytesSent - sentBefore;
        Assert.That(conn.WorldSends, Is.EqualTo(2), "the join and one rejoin");
        Assert.That(sent, Is.LessThanOrEqualTo(2L * (8 << 20)),
            $"bytes sent back for 10 bytes received; {allocated:N0} bytes allocated");
    }

    // ---- F-7 ----

    [Test]
    [Explicit("finding F-7: any playing player can replace the stored world with arbitrary bytes")]
    public void F7_PlayingPlayer_ReplacesTheStoredWorld()
    {
        var server = NewServer();
        AddHonest(server, "alice");
        var mallory = JoinPlaying(server, "mallory");
        var worldPath = Path.Combine(dir, "Saved", "world.dat");
        var original = File.ReadAllBytes(worldPath);

        // A join point issued to mallory, then an upload of two bytes and no maps.
        // next picks the issuer itself, so mallory is not the issuer and their upload is ignored.
        Send(mallory, new ClientAutosavingPacket(JoinPointRequestReason.Save));
        var w = new ByteWriter();
        w.WriteInt32(0);
        w.WritePrefixedBytes([0xDE, 0xAD]);
        w.WritePrefixedBytes([]);
        Send(mallory, Packets.Client_WorldDataUpload, w.ToArray());

        Assert.That(File.ReadAllBytes(worldPath), Is.EqualTo(original), "Saved/world.dat");
        Assert.That(Directory.GetFiles(Path.Combine(dir, "Saved", "maps")), Is.Not.Empty, "Saved/maps");
    }

    // ---- F-8 ----

    // Fixed by fix/modlist-limit: the first joiner's mod list is decoded when its init data is accepted, with a cap on
    // the inflated size, so the bomb is refused there and /mods never sees it. ModListLimitTest pins the same limits.
    [Test]
    public void F8_DeflateBombInTheModList_IsRefusedWhenTheInitDataIsAccepted()
    {
        var server = NewServer(initData: false);
        var first = Login(server, "first");
        var init = FuzzHarness.ServerInitPacket();
        init.rawMods = PacketFuzzer.DeflateBomb(28); // 28 MiB of zeros in under 32 KiB
        Assert.That(init.rawMods.Length, Is.LessThan(32 * 1024));

        var allocated = Allocated(() => Send(first, init));

        Assert.That(server.InitData, Is.Null, "init data holding the bomb");
        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Waiting), "init data after the bomb was refused");
        Assert.That(first.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected), "the joiner that sent the bomb");
        Assert.That(allocated, Is.LessThan(KnownFindings.ModListDecodeAllocationLimit), "bytes allocated refusing it");

        var second = Login(server, "second");
        Assert.That(Received((FuzzConnection)second.conn, Packets.Server_InitDataRequest), Is.EqualTo(1),
            "the next joiner is asked for the init data");
    }

    // ---- F-9 ----

    [Test]
    [Explicit("finding F-9: a sync opinion's list count is allocated before its items are read")]
    public void F9_SyncOpinionListCount_IsAllocatedBeforeItsItems()
    {
        var server = NewServer();
        AddHonest(server, "alice");
        var mallory = JoinPlaying(server, "mallory");

        // startTick, three empty lists, then trace hashes claiming 2^21 - 1 items with none behind them: 21 bytes.
        var w = new ByteWriter();
        w.WriteInt32(150);
        w.WriteInt32(0);
        w.WriteInt32(0);
        w.WriteInt32(0);
        w.WriteInt32((1 << 21) - 1);
        var payload = w.ToArray();

        var allocated = Allocated(() => Send(mallory, Packets.Client_SyncInfo, payload));

        Assert.That(allocated, Is.LessThan(FuzzHarness.AllocBase), $"bytes allocated for a {payload.Length + 1}-byte datagram");
    }

    // ---- F-10 ----

    [Test]
    [Explicit("finding F-10: a datagram without a handler on the unreliable channel is logged and the connection is kept")]
    public void F10_UnreliableDatagramWithoutHandler_IsLoggedEveryTimeAndTheConnectionKept()
    {
        var server = NewServer();
        var stranger = Connect(server); // never logs in
        logs.Clear();

        for (var i = 0; i < 1000; i++)
            stranger.HandleReceive(new ByteReader([(byte)Packets.Client_Chat]), false);

        Assert.That(stranger.conn.State == ConnectionStateEnum.Disconnected || logs.Count <= FuzzHarness.MaxLogLinesPerConnection,
            Is.True, $"{logs.Count} log lines from one unauthenticated connection, which is still {stranger.conn.State}");
    }

    // ---- F-11 ----

    [Test]
    [Explicit("finding F-11: a packet with bytes left after its handler is logged and the connection is kept")]
    public void F11_TrailingBytes_AreLoggedEveryTimeAndTheConnectionKept()
    {
        var server = NewServer();
        AddHonest(server, "alice");
        var mallory = JoinPlaying(server, "mallory");
        logs.Clear();

        // A frame time and one extra byte.
        for (var i = 0; i < 1000; i++)
            Send(mallory, Packets.Client_FrameTime, [0, 0, 0x80, 0x41, 0xFF]);

        Assert.That(mallory.conn.State == ConnectionStateEnum.Disconnected || logs.Count <= FuzzHarness.MaxLogLinesPerConnection,
            Is.True, $"{logs.Count} log lines from one connection, which is still {mallory.conn.State}");
    }

    // ---- F-12 ----

    [Test]
    [Explicit("finding F-12: a PlayerCount command with the wrong previous map is logged and the connection is kept")]
    public void F12_InconsistentPlayerCount_IsLoggedEveryTimeAndTheConnectionKept()
    {
        var server = NewServer();
        AddHonest(server, "alice");
        var mallory = JoinPlaying(server, "mallory");
        logs.Clear();

        // From map 7 to map 5, every time: after the first the server knows the player on map 5, so each one after it
        // names the wrong previous map.
        var command = new ClientCommandPacket(CommandType.PlayerCount, ScheduledCommand.Global,
            [..BitConverter.GetBytes(7), ..BitConverter.GetBytes(5)]);
        for (var i = 0; i < 1000; i++)
            Send(mallory, command);

        Assert.That(mallory.conn.State == ConnectionStateEnum.Disconnected || logs.Count <= FuzzHarness.MaxLogLinesPerConnection,
            Is.True, $"{logs.Count} log lines from one connection, which is still {mallory.conn.State}");
    }

    // ---- F-13 ----

    [Test]
    [Explicit("finding F-13: a refused bootstrap settings upload is logged and the connection is kept")]
    public void F13_RefusedBootstrapSettings_AreLoggedEveryTimeAndTheConnectionKept()
    {
        var settingsPath = Path.Combine(ServerDataDir.Value, "settings.toml");
        Assume.That(File.Exists(settingsPath), Is.False, "the test writes settings.toml in the server data directory");
        ResetBootstrapConfigurator();

        try
        {
            var server = NewServer(bootstrap: true);
            var configurator = Login(server, "config", password: null);
            Send(configurator, new ClientJoinDataPacket
            {
                modCtorRoundMode = RoundModeEnum.ToNearest, staticCtorRoundMode = RoundModeEnum.ToNearest,
                defInfos = FuzzHarness.ServerDefs
            });
            Assert.That(configurator.conn.State, Is.EqualTo(ConnectionStateEnum.ServerBootstrap));

            var upload = new ClientBootstrapSettingsPacket(new ServerSettings
            {
                gameName = "x", hasPassword = true, passwordVerifier = TestLogin.Verifier("made-up phrase 1").Format()
            });
            Send(configurator, upload); // written
            logs.Clear();

            for (var i = 0; i < 1000; i++)
                Send(configurator, upload); // refused, settings.toml exists

            Assert.That(configurator.conn.State == ConnectionStateEnum.Disconnected ||
                        logs.Count <= FuzzHarness.MaxLogLinesPerConnection,
                Is.True, $"{logs.Count} log lines from one connection, which is still {configurator.conn.State}");
        }
        finally
        {
            File.Delete(settingsPath);
            ResetBootstrapConfigurator();
        }
    }

    // ---- F-14 ----

    // Fixed: a join point its issuer never finished blocked every joiner and every autosave. Next made the server pick
    // the issuer, which this test checks; a join point whose issuer never uploads is now aborted after
    // MultiplayerServer.JoinPointTimeoutSeconds and its issuer disconnected, which JoinPointTimeoutTest and the test
    // below check.
    [Test]
    public void F14_UnfinishedJoinPoint_BlocksJoinersAndAutosaves()
    {
        var server = NewServer();
        AddHonest(server, "alice");
        var mallory = JoinPlaying(server, "mallory");

        Send(mallory, new ClientAutosavingPacket(JoinPointRequestReason.Save));

        // The server picks the issuer (an honest player), so mallory cannot hold a join point open by staying silent.
        Assert.That(server.worldData.JoinPointIssuerId, Is.Not.EqualTo(mallory.id));
    }

    [Test]
    public void F14_JoinPointItsIssuerNeverFinishes_IsAbortedAfterTheTimeout()
    {
        var server = NewServer();
        var alice = AddHonest(server, "alice");
        var bob = JoinPlaying(server, "bob");
        Send(bob, new ClientAutosavingPacket(JoinPointRequestReason.Save));
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id), "alice makes the join point");

        // Alice never uploads and stays. A player who joins now waits for their join point.
        var carol = Login(server, "carol");
        Send(carol, new ClientJoinDataPacket
        {
            modCtorRoundMode = RoundModeEnum.ToNearest, staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = FuzzHarness.ServerDefs
        });
        Send(carol, Packets.Client_WorldRequest, []);
        Assert.That(carol.conn.State, Is.EqualTo(ConnectionStateEnum.ServerLoading));

        // The server loop, one step per iteration, until the timeout.
        const int limit = MultiplayerServer.JoinPointTimeoutSeconds * MultiplayerServer.NetTicksPerSecond;
        for (var i = 0; i < limit + MultiplayerServer.NetTicksPerSecond && server.worldData.CreatingJoinPoint; i++)
            TickNetMethod.Invoke(server, null);

        Assert.Multiple(() =>
        {
            Assert.That(server.worldData.CreatingJoinPoint, Is.False, "the join point after the timeout");
            Assert.That(server.NetTimer, Is.GreaterThanOrEqualTo(limit), "loop iterations before the abort");
            Assert.That(carol.conn.State, Is.EqualTo(ConnectionStateEnum.ServerPlaying), "the joiner, with the stored world");
            Assert.That(alice.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected), "the issuer, as if it left");
            Assert.That(logs, Does.Contain($"Join point aborted: the issuer alice did not upload the world within " +
                                           $"{MultiplayerServer.JoinPointTimeoutSeconds / 60} minutes and is disconnected."));
        });

        // Autosaves make join points again.
        Send(bob, Packets.Client_WorldReady, []);
        Send(bob, new ClientAutosavingPacket(JoinPointRequestReason.Save));
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id), "the next autosave's join point");
    }

    private static readonly MethodInfo TickNetMethod =
        typeof(MultiplayerServer).GetMethod("TickNet", BindingFlags.NonPublic | BindingFlags.Instance)!;

    // ---- F-15 ----

    [Test]
    [Explicit("finding F-15: commands for map ids the server does not hold each add a command file that every start reads")]
    public void F15_CommandsForUnknownMapIds_EachAddACommandFile()
    {
        var server = NewServer();
        AddHonest(server, "alice");
        var mallory = JoinPlaying(server, "mallory");

        // One small command for each of 1,000 map ids the server never held, then the periodic save.
        for (var map = 1000; map < 2000; map++)
            Send(mallory, new ClientCommandPacket(CommandType.Designator, map, [1]));
        Assert.That(server.PersistCommandLog("periodic"), Is.True);

        var files = Directory.GetFiles(Path.Combine(dir, "Saved", "maps"), "*_cmds.dat").Length;
        var restarted = new MultiplayerServer(new ServerSettings { direct = false, lan = false }) { IsStandaloneServer = true };
        new StandalonePersistence(dir).LoadInto(restarted);

        Assert.Multiple(() =>
        {
            Assert.That(files, Is.LessThanOrEqualTo(server.worldData.mapData.Count + FuzzHarness.MaxNewMapIdsPerConnection),
                "command files in Saved/maps for a server that holds one map");
            Assert.That(restarted.worldData.mapCmds.Count, Is.LessThanOrEqualTo(2 + FuzzHarness.MaxNewMapIdsPerConnection),
                "command logs the next start loads");
        });
    }

    // ---- F-16 ----

    // Fixed (final sweep L-14): a part that goes past the declared total closes the connection.
    [Test]
    public void F16_FragmentStream_StopsAtItsDeclaredTotal()
    {
        var server = NewServer();
        var mallory = Login(server, "mallory"); // awaits Client_JoinData, which may come in fragments

        // A first fragment that declares 1,000 bytes in 65,535 parts, then 2,000 full parts: about 2 MiB.
        var w = new ByteWriter();
        w.WriteByte((byte)Packets.Client_JoinData | 0x40);
        w.WriteByte(3);
        w.WriteUShort(ushort.MaxValue);
        w.WriteUInt32(1000);
        w.WriteRaw(new byte[ConnectionBase.MaxFragmentPacketSize - 7]);
        mallory.HandleReceive(new ByteReader(w.ToArray()), true);
        for (var i = 0; i < 2000 && mallory.conn.State != ConnectionStateEnum.Disconnected; i++)
            mallory.HandleReceive(new ByteReader([(byte)Packets.Client_JoinData | 0x40, 3, ..new byte[ConnectionBase.MaxFragmentPacketSize - 1]]), true);

        var held = mallory.conn.State == ConnectionStateEnum.Disconnected ? 0 : FuzzHarness.PendingBytes(mallory.conn);
        Assert.That(held, Is.LessThanOrEqualTo(1000), $"bytes the server holds for a packet that declared 1,000 (connection {mallory.conn.State})");
    }

    // ---- F-17 ----

    // Fixed: a command too big to relay was stored in the log, reached no player and dropped its sender. The sender is
    // still dropped, and the command is no longer stored.
    [Test]
    public void F17_CommandTooBigToRelay_IsStoredButReachesNoPlayer()
    {
        var server = NewServer();
        var alice = AddHonest(server, "alice");
        var mallory = JoinPlaying(server, "mallory");
        var aliceConn = (FuzzConnection)alice.conn;
        aliceConn.Capture = new List<byte[]>();
        var logged = server.worldData.mapCmds[0].Count;

        // 65,525 bytes of data: the client packet fits the single packet limit, the relayed one (17 more bytes) does not.
        var payload = new ClientCommandPacket(CommandType.Designator, 0, new byte[65_525]).Serialize().data;
        Send(mallory, Packets.Client_Command, payload);

        // Mallory's Designator commands: in the log, and in the Server_Command packets alice received.
        var stored = server.worldData.mapCmds[0].Count - logged;
        var relayed = aliceConn.Capture
            .Where(raw => (Packets)(raw[0] & 0x3F) == Packets.Server_Command)
            .Select(raw =>
            {
                var cmd = new ServerCommandPacket();
                cmd.Bind(new PacketReader(new ByteReader(raw[1..])));
                return cmd;
            })
            .Count(cmd => cmd.type == CommandType.Designator && cmd.playerId == mallory.id);
        Assert.That(stored, Is.EqualTo(relayed),
            $"commands stored in the log against commands relayed to alice; mallory is {mallory.conn.State}");
    }

    [Test]
    public void F17_CommandAtTheRelayLimit_IsStoredAndRelayed_OneByteMoreIsRefused()
    {
        var server = NewServer();
        var alice = AddHonest(server, "alice");
        var bob = JoinPlaying(server, "bob");
        var aliceConn = (FuzzConnection)alice.conn;
        aliceConn.Capture = new List<byte[]>();
        var logged = server.worldData.mapCmds[0].Count;

        // Bob's Designator commands in the Server_Command packets alice received.
        int Relayed() => aliceConn.Capture
            .Where(raw => (Packets)(raw[0] & 0x3F) == Packets.Server_Command)
            .Select(raw =>
            {
                var cmd = new ServerCommandPacket();
                cmd.Bind(new PacketReader(new ByteReader(raw[1..])));
                return cmd;
            })
            .Count(cmd => cmd.type == CommandType.Designator && cmd.playerId == bob.id);

        // One datagram each, as a client sends a command.
        void Command(int bytes) => Send(bob, Packets.Client_Command,
            new ClientCommandPacket(CommandType.Designator, 0, new byte[bytes]).Serialize().data);

        Command(CommandHandler.MaxRelayedDataLength);
        Assert.Multiple(() =>
        {
            Assert.That(server.worldData.mapCmds[0].Count - logged, Is.EqualTo(1), "commands stored at the limit");
            Assert.That(Relayed(), Is.EqualTo(1), "commands relayed at the limit");
            Assert.That(bob.conn.State, Is.EqualTo(ConnectionStateEnum.ServerPlaying));
        });

        Command(CommandHandler.MaxRelayedDataLength + 1);
        Assert.Multiple(() =>
        {
            Assert.That(server.worldData.mapCmds[0].Count - logged, Is.EqualTo(1), "commands stored after one byte more");
            Assert.That(Relayed(), Is.EqualTo(1), "commands relayed after one byte more");
            Assert.That(bob.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected), "the sender of a command too big to relay");
        });
    }

    // ---- F-18 ----

    [Test]
    [Explicit("finding F-18: a trace transfer over 64 KiB cannot be relayed and drops the reference client")]
    public void F18_LargeTraceTransfer_DropsTheReference()
    {
        var server = NewServer(desyncCheck: StandaloneDesyncCheck.Report);
        var bob = AddHonest(server, "bob");
        bob.status = PlayerStatus.Desynced;
        var bobConn = (FuzzConnection)bob.conn;
        bobConn.Capture = new List<byte[]>();
        var reference = JoinPlaying(server, "carol");
        Send(reference, Packets.Client_WorldReady, []);
        Send(reference, new ClientSyncInfoPacket { SyncOpinion = SyncOpinions.Opinion(150) });
        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(reference.id), "carol is the reference");

        // 100 KiB of traces for the desynced player, sent in fragments as a client sends them.
        Send(reference, new ClientTracesPacket { playerId = bob.id, rawTraces = new byte[100 << 10], rawJittedMethods = [] });

        Assert.Multiple(() =>
        {
            Assert.That(reference.conn.State, Is.EqualTo(ConnectionStateEnum.ServerPlaying), "the reference after relaying traces");
            Assert.That(Received(bobConn, Packets.Server_Traces), Is.GreaterThan(0), "trace packets that reached bob");
        });
    }

    // ---- F-19 ----

    [Test]
    [Explicit("finding F-19: a bootstrap server joins every connection that sends Client_JoinData and keeps the commands of the join for good")]
    public void F19_BootstrapServer_KeepsTheCommandsOfEveryJoin()
    {
        ResetBootstrapConfigurator();
        try
        {
            var server = NewServer(bootstrap: true);

            // 200 connections, no password: each logs in, sends its join data and leaves.
            for (var i = 0; i < 200; i++)
            {
                var player = Login(server, $"guest{i}", password: null);
                Send(player, new ClientJoinDataPacket
                {
                    modCtorRoundMode = RoundModeEnum.ToNearest, staticCtorRoundMode = RoundModeEnum.ToNearest,
                    defInfos = FuzzHarness.ServerDefs
                });
                player.Disconnect(MpDisconnectReason.ClientLeft);
            }

            var commands = server.worldData.mapCmds.Values.Sum(l => l.Count);
            Assert.That(commands, Is.Zero, "commands in the log of a bootstrap server, which has no game");
        }
        finally
        {
            ResetBootstrapConfigurator();
        }
    }

    // ---- F-20 ----

    [Test]
    [Explicit("finding F-20: the server remembers a color for every username that ever joined")]
    public void F20_EveryUsernameThatJoined_IsRememberedForGood()
    {
        var server = NewServer();
        AddHonest(server, "alice");
        var before = PlayerManager.givenColors.Count;

        // 300 players with distinct names join and leave.
        for (var i = 0; i < 300; i++)
            JoinPlaying(server, $"visitor{i}").Disconnect(MpDisconnectReason.ClientLeft);

        Assert.That(PlayerManager.givenColors.Count - before, Is.LessThanOrEqualTo(FuzzHarness.MaxRememberedNames),
            "usernames remembered after their players left");
    }

    // ---- F-21 ----

    // Fixed: joiners waiting on one join point, all but one, loaded the world on thread pool threads.
    [Test]
    public void F21_JoinersOfOneJoinPoint_LoadTheWorldOffTheServerThread()
    {
        var server = NewServer();
        var alice = AddHonest(server, "alice");
        var worldSentOn = new System.Collections.Concurrent.ConcurrentQueue<int>();
        ServerLog.info = s =>
        {
            if (s.StartsWith("World response sent", StringComparison.Ordinal))
                worldSentOn.Enqueue(Environment.CurrentManagedThreadId);
        };

        // A join point by alice, and three joiners that wait in ServerLoading for it.
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);
        var joiners = new List<ServerPlayer>();
        for (var i = 0; i < 3; i++)
        {
            var joiner = Login(server, $"joiner{i}");
            Send(joiner, new ClientJoinDataPacket
            {
                modCtorRoundMode = RoundModeEnum.ToNearest, staticCtorRoundMode = RoundModeEnum.ToNearest,
                defInfos = FuzzHarness.ServerDefs
            });
            Send(joiner, Packets.Client_WorldRequest, []);
            joiners.Add(joiner);
        }
        Assert.That(joiners.Select(j => j.conn.State), Has.All.EqualTo(ConnectionStateEnum.ServerLoading));

        // Alice uploads the world on the server thread (this one).
        var w = new ByteWriter();
        w.WriteInt32(1);
        w.WriteInt32(0);
        w.WritePrefixedBytes([4, 5, 6]);
        w.WritePrefixedBytes(server.worldData.savedGame);
        w.WritePrefixedBytes([1, 2, 3]);
        Send(alice, Packets.Client_WorldDataUpload, w.ToArray());
        var statesRightAfter = joiners.Select(j => j.conn.State).ToList();
        Thread.Sleep(300); // let thread pool work finish before the assertions read the result

        Assert.Multiple(() =>
        {
            Assert.That(statesRightAfter, Has.All.EqualTo(ConnectionStateEnum.ServerPlaying),
                "joiners in ServerPlaying when the upload returns on the server thread");
            Assert.That(worldSentOn, Has.All.EqualTo(Environment.CurrentManagedThreadId),
                $"threads the world was sent on; the server thread is {Environment.CurrentManagedThreadId}");
        });
    }

    // The init data wait was built the same way as the join point wait: joiners who log in while the first joiner is
    // asked for the init data all resume on the server thread when it arrives.
    [Test]
    public void F21_JoinersWaitingForInitData_ResumeOnTheServerThread()
    {
        var server = NewServer(initData: false);
        var first = Login(server, "first"); // asked for the init data

        var waiters = new List<ThreadRecordingConnection>();
        for (var i = 0; i < 3; i++)
        {
            var conn = new ThreadRecordingConnection { Capture = new List<byte[]>() };
            conn.ChangeState(ConnectionStateEnum.ServerJoining);
            var waiter = server.playerManager.OnConnected(conn);
            Send(waiter, ClientProtocolPacket.Current());
            TestLogin.LogIn(waiter, conn.Capture, $"waiter{i}", Pw);
            waiters.Add(conn);
        }
        Assert.That(waiters.Select(c => c.UsernameOkThreads.Count), Has.All.Zero, "waiters accepted before the init data");

        // The first joiner sends the init data on the server thread (this one).
        Send(first, FuzzHarness.ServerInitPacket());
        var acceptedRightAfter = waiters.Select(c => c.UsernameOkThreads.Count).ToList();
        Thread.Sleep(300); // let thread pool work finish before the assertions read the result

        Assert.Multiple(() =>
        {
            Assert.That(acceptedRightAfter, Has.All.EqualTo(1), "waiters accepted when the init data returns on the server thread");
            Assert.That(waiters.SelectMany(c => c.UsernameOkThreads), Has.All.EqualTo(Environment.CurrentManagedThreadId),
                $"threads the waiters were accepted on; the server thread is {Environment.CurrentManagedThreadId}");
        });
    }

    /// Records the thread each Server_UsernameOk is sent on.
    private sealed class ThreadRecordingConnection() : FuzzConnection(null)
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<int> UsernameOkThreads = new();

        protected override void SendRaw(byte[] raw, bool reliable)
        {
            if (raw.Length > 0 && (Packets)(raw[0] & 0x3F) == Packets.Server_UsernameOk)
                UsernameOkThreads.Enqueue(Environment.CurrentManagedThreadId);
            base.SendRaw(raw, reliable);
        }
    }

    // ---- helpers ----

    private MultiplayerServer NewServer(bool initData = true, bool bootstrap = false, int worldBytes = 4096,
        StandaloneDesyncCheck desyncCheck = StandaloneDesyncCheck.Log)
    {
        var server = MultiplayerServer.instance = new MultiplayerServer(new ServerSettings
        {
            gameName = "Finding", direct = false, lan = false, hasPassword = !bootstrap, password = bootstrap ? "" : Pw,
            standaloneDesyncCheck = desyncCheck
        })
        {
            IsStandaloneServer = true,
            BootstrapMode = bootstrap
        };

        if (!bootstrap)
        {
            TestServers.SetServerPassword(server, Pw);
            var wd = server.worldData;
            server.persistence = new StandalonePersistence(dir);
            wd.savedGame = Enumerable.Range(0, worldBytes).Select(i => (byte)i).ToArray();
            wd.sessionData = [1, 2, 3];
            wd.mapData[0] = [4, 5, 6];
            wd.mapCmds[ScheduledCommand.Global] = [];
            wd.mapCmds[0] = [];
            server.persistence.WriteJoinPoint(wd, 100);
            server.gameTimer = 150;
        }

        if (initData)
            server.StartInitData().SetResult(ServerInitData.FromNet(FuzzHarness.ServerInitPacket()));
        return server;
    }

    private static ServerPlayer Connect(MultiplayerServer server)
    {
        var conn = new FuzzConnection(null) { Capture = new List<byte[]>() };
        conn.ChangeState(ConnectionStateEnum.ServerJoining);
        return server.playerManager.OnConnected(conn);
    }

    // Protocol and login (the start, then the proof for the captured challenge, or the name alone on a server without a
    // password); afterwards the player awaits Client_InitData or Client_JoinData.
    private static ServerPlayer Login(MultiplayerServer server, string name, string? password = Pw)
    {
        var player = Connect(server);
        Send(player, ClientProtocolPacket.Current());
        TestLogin.LogIn(player, ((FuzzConnection)player.conn).Capture!, name, password);
        return player;
    }

    private static ServerPlayer JoinPlaying(MultiplayerServer server, string name)
    {
        var player = Login(server, name);
        Send(player, new ClientJoinDataPacket
        {
            modCtorRoundMode = RoundModeEnum.ToNearest, staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = FuzzHarness.ServerDefs
        });
        Send(player, Packets.Client_WorldRequest, []);
        Assert.That(player.conn.State, Is.EqualTo(ConnectionStateEnum.ServerPlaying));
        return player;
    }

    private static ServerPlayer AddHonest(MultiplayerServer server, string name)
    {
        var conn = new FuzzConnection(name);
        var player = server.playerManager.OnConnected(conn);
        player.hasJoined = true;
        player.status = PlayerStatus.Playing;
        conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        return player;
    }

    private static void Send<T>(ServerPlayer player, T packet, bool reliable = true) where T : struct, IPacket
    {
        var s = packet.Serialize();
        if (s.data.Length + 1 <= ConnectionBase.MaxFragmentPacketSize)
        {
            player.HandleReceive(new ByteReader([(byte)s.id, ..s.data]), reliable);
            return;
        }

        foreach (var raw in new Fragmenter().Split(s.id, s.data))
            player.HandleReceive(new ByteReader(raw), true);
    }

    private static void Send(ServerPlayer player, Packets id, byte[] payload, bool reliable = true) =>
        player.HandleReceive(new ByteReader([(byte)id, ..payload]), reliable);

    private static long Allocated(Action action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static int Received(FuzzConnection conn, Packets id) =>
        conn.Capture?.Count(raw => (Packets)(raw[0] & 0x3F) == id) ?? -1;

    private static void ResetBootstrapConfigurator() =>
        typeof(ServerBootstrapState).GetField("configuratorUsername", BindingFlags.NonPublic | BindingFlags.Static)!
            .SetValue(null, null);

    /// Answers the server's keep-alives for the given players from the server thread, as their clients would, so the
    /// loop does not hold the clock for players that seem to fall behind.
    private sealed class KeepAlivePump : IDisposable
    {
        public readonly List<ServerPlayer> Players = new();
        private readonly Timer timer;

        public KeepAlivePump(MultiplayerServer server)
        {
            timer = new Timer(_ => server.Enqueue(() =>
            {
                foreach (var p in Players.ToList())
                    if (p.conn.State == ConnectionStateEnum.ServerPlaying)
                        Send(p, new ClientKeepAlivePacket(p.keepAliveId, 0, false, 0), false);
            }), null, 0, 20);
        }

        public void Dispose() => timer.Dispose();
    }
}

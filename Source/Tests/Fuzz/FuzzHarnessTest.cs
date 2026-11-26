using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests.Fuzz;

/// Checks of the fuzz harness itself: it reaches every state through real packets, it is deterministic, and its
/// invariants catch what they are meant to catch.
[TestFixture]
[NonParallelizable]
public class FuzzHarnessTest
{
    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        FuzzHarness.FailConnectAt = -1;
    }

    private static FuzzInput One(Packets id, byte[] payload, bool reliable = true) =>
        new("test", [new Datagram([(byte)id, ..payload], reliable)]);

    [Test]
    public void EveryState_IsReachedThroughRealPackets([Values] FuzzState state, [Values(1, 2)] int seed)
    {
        using var harness = new FuzzHarness(state, seed);

        var expected = state switch
        {
            FuzzState.Loading => ConnectionStateEnum.ServerLoading,
            FuzzState.Playing => ConnectionStateEnum.ServerPlaying,
            FuzzState.Bootstrap => ConnectionStateEnum.ServerBootstrap,
            _ => ConnectionStateEnum.ServerJoining
        };
        Assert.That(harness.Attacker.conn.State, Is.EqualTo(expected));
        Assert.That(harness.Attacker.Username, state is FuzzState.Fresh or FuzzState.AwaitUsername or FuzzState.BootstrapFresh
            ? Is.Null
            : Is.EqualTo(FuzzHarness.AttackerName));
        Assert.That(harness.Alice.conn.State, Is.EqualTo(ConnectionStateEnum.ServerPlaying));
        Assert.That(harness.Bob.conn.State, Is.EqualTo(ConnectionStateEnum.ServerPlaying));
        Assert.That(harness.Server.InitData, state == FuzzState.AwaitInitData ? Is.Null : Is.Not.Null);
        if (state == FuzzState.Playing && harness.Config.AttackerReference)
            Assert.That(harness.Server.syncMonitor.ReferenceId, Is.EqualTo(harness.Attacker.id), "the attacker is the reference");
        if (harness.IsBootstrap && harness.Config.OtherConfigurator)
            Assert.That(harness.Carol?.conn.State, Is.EqualTo(ConnectionStateEnum.ServerBootstrap), "carol configures");
    }

    [Test]
    public void DefaultSeeds_CoverBothStatusesModesAndDebug()
    {
        var configs = PacketFuzzTest.DefaultSeeds.Select(FuzzConfig.ForSeed).ToList();
        Assert.That(configs.Select(c => c.HonestStatus).Distinct().Count(), Is.EqualTo(2));
        Assert.That(configs.Select(c => c.DesyncCheck).Distinct().Count(), Is.EqualTo(2));
        Assert.That(configs.Select(c => c.DebugMode).Distinct().Count(), Is.EqualTo(2));
        Assert.That(configs.Select(c => c.AttackerReference).Distinct().Count(), Is.EqualTo(2));
        // Any four consecutive seeds cover the three time control modes.
        Assert.That(Enumerable.Range(11, 4).Select(s => FuzzConfig.ForSeed(s).TimeControl).Distinct().Count(), Is.EqualTo(3));
    }

    [Test]
    public void SameSeed_GivesTheSameInputs([Values] FuzzState state)
    {
        using var harness = new FuzzHarness(state, 3);
        var targets = harness.Targets();
        var a = new PacketFuzzer(42);
        var b = new PacketFuzzer(42);

        for (var i = 0; i < 150; i++)
        {
            var x = a.Next(targets);
            var y = b.Next(targets);
            Assert.That(y.Kind, Is.EqualTo(x.Kind), $"input {i}");
            Assert.That(y.Datagrams.Select(d => (d.Reliable, FuzzRunner.Hex(d.Raw, int.MaxValue))),
                Is.EqualTo(x.Datagrams.Select(d => (d.Reliable, FuzzRunner.Hex(d.Raw, int.MaxValue)))), $"input {i}");
        }
    }

    [Test]
    public void ValidPackets_BreakNoInvariant([Values(1, 2)] int seed)
    {
        // A playing client's ordinary traffic must pass every check, or the invariants are too tight.
        using var harness = new FuzzHarness(FuzzState.Playing, seed);
        var inputs = new (Packets id, byte[] payload)[]
        {
            (Packets.Client_KeepAlive, new ClientKeepAlivePacket(0, 0, false, 0).Serialize().data),
            (Packets.Client_Chat, new ClientChatPacket { msg = "hello" }.Serialize().data),
            (Packets.Client_Chat, new ClientChatPacket { msg = "/players" }.Serialize().data),
            (Packets.Client_Cursor, new ClientCursorPacket(1) { map = 0, x = 3, z = 4 }.Serialize().data),
            (Packets.Client_Command, new ClientCommandPacket(CommandType.Designator, 0, [1, 2, 3]).Serialize().data),
            (Packets.Client_Command, new ClientCommandPacket(CommandType.Designator, 7, [1, 2, 3]).Serialize().data),
            (Packets.Client_FrameTime, new ClientFrameTimePacket(20f).Serialize().data),
            (Packets.Client_WorldReady, []),
            (Packets.Client_SetFaction, new ClientSetFactionPacket(harness.Attacker.id, 2).Serialize().data),
            (Packets.Client_RequestRejoin, []),
        };

        foreach (var (id, payload) in inputs)
        {
            var violations = harness.Run(One(id, payload));
            Assert.That(violations, Is.Empty, $"{id}: {string.Join("; ", violations)}");
        }
    }

    [Test]
    public void LeavingAfterAClientCommand_IsNoForgedCommand()
    {
        // In Loading a Client_Command has no handler and drops the attacker; the vote reset the server sends for the
        // leaving player carries the attacker's id and must not count as a forged command.
        using var harness = new FuzzHarness(FuzzState.Loading, 1);
        var payload = new ClientCommandPacket(CommandType.Designator, 0, [1]).Serialize().data;

        var violations = harness.Run(One(Packets.Client_Command, payload));

        Assert.That(violations, Is.Empty, string.Join("; ", violations));
    }

    private static byte[] Claim(Packets id, uint total)
    {
        var w = new ByteWriter();
        w.WriteByte((byte)((byte)id | 0x40));
        w.WriteByte(9);
        w.WriteUShort(2);
        w.WriteUInt32(total);
        return w.ToArray();
    }

    // F-1 is fixed (final sweep L-14): a claimed total allocates nothing until its bytes arrive.
    [Test]
    public void ClaimedFragmentTotal_AllocatesNothingForTheClaim()
    {
        using var harness = new FuzzHarness(FuzzState.Playing, 1);

        var violations = harness.Run(new FuzzInput("claim", [new Datagram(Claim(Packets.Client_SyncInfo, 1 << 24), true)]));

        Assert.That(violations, Is.Empty, string.Join("; ", violations));
    }

    [Test]
    public void AKnownFinding_DoesNotEndTheChecksOfItsInput()
    {
        // A write to Saved/ during an input that also hits F-12: the file check still runs and reports the write.
        using var harness = new FuzzHarness(FuzzState.Playing, 1);
        harness.Server.worldData.savedGame = [9, 9, 9];
        harness.Server.persistence!.WriteJoinPoint(harness.Server.worldData, 100);

        // PlayerCount commands from a map the attacker is not on, each logged as inconsistent.
        var command = new ClientCommandPacket(CommandType.PlayerCount, ScheduledCommand.Global, ByteWriter.GetBytes(99, 0))
            .Serialize().data;
        var datagrams = Enumerable.Range(0, FuzzHarness.MaxLogLinesPerConnection + 4)
            .Select(_ => new Datagram([(byte)Packets.Client_Command, ..command], true)).ToList();
        var violations = harness.Run(new FuzzInput("inconsistent", datagrams));

        Assert.That(violations.Select(v => v.Kind), Is.SupersetOf(new[] { "log-flood", "stored-world-files" }),
            string.Join("; ", violations));
    }

    [Test]
    public void UnauthenticatedInput_ThatChangedSavedFiles_WouldBeCaught()
    {
        // Simulates a write to Saved/ during an unauthenticated input: the file check must report it.
        using var harness = new FuzzHarness(FuzzState.Fresh, 1);
        harness.Server.worldData.savedGame = [9, 9, 9];
        harness.Server.persistence!.WriteJoinPoint(harness.Server.worldData, 100);

        var violations = harness.Run(One(Packets.Client_Protocol, [], reliable: false));

        Assert.That(violations.Select(v => v.Kind), Does.Contain("stored-world-files"));
    }

    // F-6 is fixed (final sweep M-4): the second rejoin within PlayerTraffic.RejoinMinSeconds closes the connection.
    [Test]
    public void SecondRejoin_ClosesTheConnection()
    {
        using var harness = new FuzzHarness(FuzzState.Playing, 1);

        var first = harness.Run(One(Packets.Client_RequestRejoin, []));
        var reconnects = harness.Reconnects;
        var second = harness.Run(One(Packets.Client_RequestRejoin, []));

        Assert.That(first, Is.Empty, "the join and one rejoin are legitimate: " + string.Join("; ", first));
        Assert.That(second, Is.Empty, string.Join("; ", second));
        Assert.That(harness.Reconnects, Is.EqualTo(reconnects + 1), "the harness reconnects the closed attacker");
    }

    [Test]
    public void AutosaveRequest_DoesNotMakeTheAttackerTheJoinPointIssuer()
    {
        using var harness = new FuzzHarness(FuzzState.Playing, 1);

        var start = harness.Run(One(Packets.Client_Autosaving, [(byte)JoinPointRequestReason.Save]));

        Assert.That(start, Is.Empty, string.Join("; ", start));
        Assert.That(harness.Server.worldData.JoinPointIssuerId, Is.Not.EqualTo(harness.Attacker.id));
    }

    [Test]
    public void CommandsForManyNewMapIds_AreRefusedPastTheServerBound()
    {
        using var harness = new FuzzHarness(FuzzState.Playing, 1);
        var datagrams = Enumerable.Range(100, 40)
            .Select(map => new Datagram([(byte)Packets.Client_Command,
                ..new ClientCommandPacket(CommandType.Designator, map, [1]).Serialize().data], true))
            .ToList();

        var violations = harness.Run(new FuzzInput("maps", datagrams));

        Assert.That(violations, Is.Empty, string.Join("; ", violations));
    }

    // F-16 is fixed (final sweep L-14): the first part past the declared total closes the connection.
    [Test]
    public void FragmentsPastTheDeclaredTotal_CloseTheConnection()
    {
        using var harness = new FuzzHarness(FuzzState.Playing, 1);
        var w = new ByteWriter();
        w.WriteByte((byte)Packets.Client_SyncInfo | 0x40);
        w.WriteByte(5);
        w.WriteUShort(65535);
        w.WriteUInt32(1000);
        w.WriteRaw(new byte[1017]);
        var datagrams = new List<Datagram> { new(w.ToArray(), true) };
        for (var i = 0; i < 3; i++)
            datagrams.Add(new Datagram([(byte)Packets.Client_SyncInfo | 0x40, 5, ..new byte[1023]], true));

        var reconnects = harness.Reconnects;
        var violations = harness.Run(new FuzzInput("overlong", datagrams));

        Assert.That(violations, Is.Empty, string.Join("; ", violations));
        Assert.That(harness.Reconnects, Is.EqualTo(reconnects + 1), "the harness reconnects the closed attacker");
    }

    [Test]
    public void BootstrapConfiguratorLeaving_IsCaughtAsKnownFindingF19()
    {
        // The configurator joined like a player when it sent Client_JoinData; its leave adds commands to the log.
        using var harness = new FuzzHarness(FuzzState.Bootstrap, 1);

        var violations = harness.Run(One(Packets.Client_Chat, []));

        Assert.That(violations.Select(v => v.Kind), Does.Contain("bootstrap-command"));
        Assert.That(violations.Select(KnownFindings.Match), Has.All.EqualTo("F-19"), string.Join("; ", violations));
    }

    [Test]
    public void CommandTooBigToRelay_IsRefusedBeforeItIsStored()
    {
        // Finding F-17, fixed: the command is refused before it is stored and its sender is dropped as for a malformed
        // packet, so the log and the relays agree and no handler exception is logged.
        using var harness = new FuzzHarness(FuzzState.Playing, 1);
        var payload = new ClientCommandPacket(CommandType.Designator, 0, new byte[65_525]).Serialize().data;

        var violations = harness.Run(One(Packets.Client_Command, payload));

        Assert.That(violations, Is.Empty, string.Join("; ", violations));
    }

    [Test]
    public void BootstrapFilesOfAnotherRun_InTheSharedDataDirectory_AreNeitherReportedNorTouched([Values] FuzzState state)
    {
        // Every test process started from one build directory has the same ServerDataDir.Value (the build output). A
        // settings.toml or save.zip there belongs to another test run or to a real configuration: this harness must not
        // report it, refuse to start over it or delete it.
        var mine = $"written by another test run, process {Environment.ProcessId}";
        var written = new List<string>();
        foreach (var name in new[] { "settings.toml", "save.zip" })
        {
            var path = Path.Combine(ServerDataDir.Value, name);
            try
            {
                using var file = new FileStream(path, FileMode.CreateNew);
                file.Write(System.Text.Encoding.UTF8.GetBytes(mine));
                written.Add(path);
            }
            catch (IOException) when (File.Exists(path))
            {
                // Already there: another run's file or a real configuration. It stays as it is.
            }
        }

        try
        {
            using var harness = new FuzzHarness(state, 1);
            var violations = harness.Run(One(Packets.Client_Protocol, [], reliable: false));

            Assert.That(violations.Select(v => v.Kind), Does.Not.Contain("bootstrap-files"), string.Join("; ", violations));
            foreach (var path in written)
                Assert.That(File.Exists(path) ? File.ReadAllText(path) : "(deleted)", Is.EqualTo(mine), path);
        }
        finally
        {
            foreach (var path in written)
                if (File.Exists(path) && File.ReadAllText(path) == mine)
                    File.Delete(path);
        }
    }

    [Test]
    public void HarnessException_IsReportedWithItsSeedAndInput()
    {
        // The harness fails to bring a new attacker in phase: the runner reports it like a violation.
        FuzzHarness.FailConnectAt = 3;
        var result = FuzzRunner.Run(FuzzState.Fresh, [1], 20, collect: true, strict: false);

        var failure = result.Failures.Where(f => f.Key.StartsWith("harness-exception")).Select(f => f.Value).FirstOrDefault();
        Assert.That(failure, Is.Not.Null, result.Summary);
        Assert.That(failure, Does.Contain("seed=1").And.Contain("iteration=").And.Contain("hex:").And.Contain("MP_FUZZ_COLLECT=1"));
    }

    [Test]
    public void InnermostExceptionType_IsTheLastInnerException()
    {
        const string line = "Error handling packet by FuzzConnection (mallory): Multiplayer.Common.PacketReadException: " +
                            "Exception handling packet Client_Chat in state ServerPlaying (first 1/1 bytes: 00)\n" +
                            " ---> System.NullReferenceException: Object reference not set to an instance of an object.\n" +
                            "   at X.Y()";
        Assert.That(FuzzHarness.InnermostExceptionType(line), Is.EqualTo("System.NullReferenceException"));
        Assert.That(FuzzHarness.InnermostExceptionType("Error handling packet by c: Multiplayer.Common.ReaderException: x"),
            Is.EqualTo("Multiplayer.Common.ReaderException"));
    }

    private static string CursorLine(string type, string frame, string shown, string hex) =>
        "Error handling packet by FuzzConnection (mallory): Multiplayer.Common.PacketReadException: " +
        $"Exception handling packet Client_Cursor in state ServerPlaying (first {shown} bytes: {hex})\n" +
        $" ---> {type}: Index was outside the bounds of the array.\n" +
        $"   at {frame}\n" +
        "   at Multiplayer.Common.ConnectionBase.ExecuteMessageHandler(PacketHandlerInfo handler, Packets packet, " +
        "ByteReader data)";

    private const string InvokerFrame = "TypedPacketHandlerInvoker_Client_Cursor_HandleCursor(Object, ByteReader)";

    private static bool ReadByInvoker(string type, string shown, string hex) =>
        FuzzHarness.ThrownByReader(CursorLine(type, InvokerFrame, shown, hex));

    [Test]
    public void ThrownByReader_AnInlinedBindInTheInvoker_IsATruncatedRead()
    {
        // The JIT may inline ClientCursorPacket.Bind and ByteReader.ReadByte into the typed invoker, so the throw
        // site reads as the invoker. The payload "33" is a cursor packet cut after its first byte.
        var line = CursorLine("System.IndexOutOfRangeException", InvokerFrame, "1/1", "33");
        Assert.That(FuzzHarness.ThrownByReader(line), Is.True);
        // The map byte is set, so the packet ends inside it, whichever scalar the payload stops at.
        Assert.That(ReadByInvoker("System.IndexOutOfRangeException", "2/2", "3300"), Is.True);
        Assert.That(ReadByInvoker("System.IndexOutOfRangeException", "3/3", "330000"), Is.True);
    }

    [Test]
    public void ThrownByReader_AnInlinedBindInTheInvoker_ThrowingArgumentException_IsATruncatedRead()
    {
        var line = CursorLine("System.ArgumentException", InvokerFrame, "4/4", "33000000");
        Assert.That(FuzzHarness.ThrownByReader(line), Is.True);
    }

    [Test]
    public void ThrownByReader_AHandlerBodyExceptionInTheInvoker_IsNotATruncatedRead()
    {
        // The payload binds without error, so an index error with the invoker on top came from the handler body
        // inlined into it. It stays a handler-exception.
        Assert.That(ReadByInvoker("System.IndexOutOfRangeException", "2/2", "01ff"), Is.False);
        Assert.That(FuzzHarness.ThrownByReader(CursorLine("System.ArgumentException", InvokerFrame, "2/2", "01ff")),
            Is.False);
        // A cursor payload of seven bytes (seq, map, icon, x, z) also binds.
        Assert.That(FuzzHarness.ThrownByReader(
                CursorLine("System.IndexOutOfRangeException", InvokerFrame, "7/7", "01000000000000")), Is.False);
    }

    [Test]
    public void ThrownByReader_TheInvokerFrame_NeedsTheMatchingPacketAndAnIndexOrArgumentError()
    {
        // Only the exact invoker of the packet in the message counts, and only for these two exception types.
        Assert.That(FuzzHarness.ThrownByReader(CursorLine("System.NullReferenceException", InvokerFrame, "1/1", "33")),
            Is.False);
        Assert.That(FuzzHarness.ThrownByReader(CursorLine("System.IndexOutOfRangeException",
            "TypedPacketHandlerInvoker_Client_Chat_HandleChat(Object, ByteReader)", "1/1", "33")), Is.False);
        Assert.That(FuzzHarness.ThrownByReader(CursorLine("System.IndexOutOfRangeException",
            "TypedPacketHandlerInvokerX_Client_Cursor_HandleCursor(Object, ByteReader)", "1/1", "33")), Is.False);
        // A payload the log shortened to its first bytes cannot be decoded offline.
        Assert.That(ReadByInvoker("System.IndexOutOfRangeException", "1/200", "33"), Is.False);
    }

    [Test]
    [Explicit("control for finding F-4: runs the real server loop on wall-clock sleeps")]
    public void GameClock_AdvancesWithAPlayingPlayer()
    {
        // The control for finding F-4: with an ordinary frame time the loop moves the clock, so F-4's stall is the NaN.
        var server = MultiplayerServer.instance = new MultiplayerServer(new ServerSettings { direct = false, lan = false })
            { IsStandaloneServer = true, running = true };
        server.worldData.savedGame = [1];
        var conn = new FuzzConnection("alice");
        var alice = server.playerManager.OnConnected(conn);
        alice.hasJoined = true;
        alice.status = PlayerStatus.Playing;
        conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        var start = server.gameTimer;

        var thread = server.StartServer("fuzz clock control");
        server.Enqueue(() => alice.HandleReceive(new ByteReader(
            [(byte)Packets.Client_FrameTime, ..new ClientFrameTimePacket(20f).Serialize().data]), true));
        for (var i = 0; i < 10; i++)
        {
            server.Enqueue(() => alice.HandleReceive(new ByteReader(
                [(byte)Packets.Client_KeepAlive, ..new ClientKeepAlivePacket(alice.keepAliveId, 0, false, 0).Serialize().data]), false));
            Thread.Sleep(30);
        }

        server.running = false;
        thread.Join();

        Assert.That(server.gameTimer, Is.GreaterThan(start));
    }
}

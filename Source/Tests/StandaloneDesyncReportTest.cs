using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using static Tests.SyncOpinions;

namespace Tests;

[TestFixture]
public class StandaloneDesyncReportTest
{
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!, carol = null!;

    [SetUp]
    public void SetUp()
    {
        logs = new List<string>();
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        server = TestServers.Standalone();
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Report;
        alice = TestServers.AddPlayingPlayer(server, "alice");
        bob = TestServers.AddPlayingPlayer(server, "bob");
        carol = TestServers.AddPlayingPlayer(server, "carol");
    }

    [TearDown]
    public void TearDown() { ServerLog.info = null; ServerLog.error = null; MultiplayerServer.instance = null; }

    private static List<Packets> Sent(ServerPlayer p) => ((RecordingConnection)p.conn).SentPackets;
    private static ServerPlayingState State(ServerPlayer p) => (ServerPlayingState)p.conn.StateObj!;
    private List<CommandType> WorldCmdTypes() =>
        server.worldData.mapCmds.TryGetValue(ScheduledCommand.Global, out var cmds)
            ? cmds.Select(b => ScheduledCommand.Deserialize(new ByteReader(b)).type).ToList()
            : new List<CommandType>();
    private int CountCmds(CommandType type) => WorldCmdTypes().Count(t => t == type);
    private static int CountSent(ServerPlayer p, Packets id) => Sent(p).Count(x => x == id);
    private static ClientTracesPacket TracesFor(ServerPlayer target) =>
        new() { playerId = target.id, rawTraces = [1], rawJittedMethods = [2] };
    private int ReportLines(string name) => logs.Count(l => l.StartsWith($"Desync reported by {name} at tick "));

    [Test]
    public void ReferenceOpinion_IsRelayedToOthersAndStored()
    {
        Send(alice, Opinion(30));

        Assert.That(Sent(bob), Does.Contain(Packets.Server_SyncInfo));
        Assert.That(Sent(carol), Does.Contain(Packets.Server_SyncInfo));
        Assert.That(Sent(alice), Does.Not.Contain(Packets.Server_SyncInfo));
        Assert.That(server.worldData.syncInfos, Has.Count.EqualTo(1));
    }

    [Test]
    public void OtherOpinions_AreNotRelayed()
    {
        Send(alice, Opinion(30));
        Sent(alice).Clear();
        Sent(carol).Clear();

        Send(bob, Opinion(30));

        Assert.That(Sent(alice), Does.Not.Contain(Packets.Server_SyncInfo));
        Assert.That(Sent(carol), Does.Not.Contain(Packets.Server_SyncInfo));
        Assert.That(server.worldData.syncInfos, Has.Count.EqualTo(1));
    }

    [Test]
    public void ReferenceLeaving_ClearsStoredOpinions()
    {
        Send(alice, Opinion(30));

        alice.Disconnect(MpDisconnectReason.ClientLeft);

        Assert.That(server.worldData.syncInfos, Is.Empty);
    }

    [Test]
    public void DesyncReport_AsksReferenceForTracesPausesAndMakesJoinPoint()
    {
        Send(alice, Opinion(30));
        Sent(alice).Clear();

        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));

        Assert.That(bob.status, Is.EqualTo(PlayerStatus.Desynced));
        Assert.That(Sent(alice), Does.Contain(Packets.Server_Traces));
        Assert.That(logs, Does.Contain("Desync reported by bob at tick 30."));
        Assert.That(WorldCmdTypes(), Does.Contain(CommandType.PauseAll));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
    }

    [Test]
    public void DesyncReport_WithoutReference_DoesNotThrow()
    {
        Assert.DoesNotThrow(() => State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4)));

        Assert.That(bob.status, Is.EqualTo(PlayerStatus.Desynced));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void RepeatedDesyncReport_IsIgnored()
    {
        Send(alice, Opinion(30));
        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));
        server.worldData.AbortJoinPointCreation();
        Sent(alice).Clear();
        var count = logs.Count;
        var pauses = CountCmds(CommandType.PauseAll);

        State(bob).HandleDesynced(new ClientDesyncedPacket(60, 4));

        Assert.That(logs, Has.Count.EqualTo(count));
        Assert.That(Sent(alice), Does.Not.Contain(Packets.Server_Traces));
        Assert.That(CountCmds(CommandType.PauseAll), Is.EqualTo(pauses));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void Traces_FromReference_AreForwardedToADesyncedPlayer()
    {
        Send(alice, Opinion(30));
        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));
        Sent(bob).Clear();

        State(alice).HandleTraces(TracesFor(bob));

        Assert.That(Sent(bob), Does.Contain(Packets.Server_Traces));
    }

    [Test]
    public void Traces_FromOtherPlayer_AreIgnored()
    {
        Send(alice, Opinion(30));
        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));
        Sent(bob).Clear();

        State(carol).HandleTraces(TracesFor(bob));

        Assert.That(Sent(bob), Does.Not.Contain(Packets.Server_Traces));
    }

    [Test]
    public void UnsolicitedTraces_FromReference_ToANonDesyncedPlayer_AreNotForwarded()
    {
        Send(alice, Opinion(30));
        Sent(bob).Clear();

        State(alice).HandleTraces(TracesFor(bob));

        Assert.That(Sent(bob), Does.Not.Contain(Packets.Server_Traces));
    }

    [TestCase(StandaloneDesyncCheck.Log)]
    [TestCase(StandaloneDesyncCheck.Off)]
    public void OutsideReportMode_TracesFromReference_AreNotForwardedEvenToADesyncedPlayer(StandaloneDesyncCheck mode)
    {
        Send(alice, Opinion(30));
        server.settings.standaloneDesyncCheck = mode;
        bob.status = PlayerStatus.Desynced;
        Sent(bob).Clear();

        State(alice).HandleTraces(TracesFor(bob));

        Assert.That(Sent(bob), Does.Not.Contain(Packets.Server_Traces));
    }

    [Test]
    public void Autosave_FromDesyncedPlayer_DoesNotStartJoinPoint()
    {
        bob.status = PlayerStatus.Desynced;

        State(bob).HandleAutosaving(new ClientAutosavingPacket(JoinPointRequestReason.Save));

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void JoinPointWithoutSource_IsIssuedByReference()
    {
        Send(bob, Opinion(30));

        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);

        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
    }

    [Test]
    public void ReferenceReportingItself_DoesNotIssueTheJoinPointToItself()
    {
        Send(alice, Opinion(30));

        State(alice).HandleDesynced(new ClientDesyncedPacket(30, 4));

        Assert.That(alice.status, Is.EqualTo(PlayerStatus.Desynced));
        Assert.That(Sent(alice), Does.Not.Contain(Packets.Server_Traces));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
    }

    [Test]
    public void DesyncReport_WhenReferenceIsAlreadyDesynced_DoesNotAskItAndAnotherPlayerIssues()
    {
        Send(alice, Opinion(30));
        alice.status = PlayerStatus.Desynced;
        Sent(alice).Clear();

        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));

        Assert.That(Sent(alice), Does.Not.Contain(Packets.Server_Traces));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(carol.id));
    }

    [Test]
    public void ReportFromTheIssuerOfTheRunningJoinPoint_AbortsItAndAnotherPlayerIssues()
    {
        Send(bob, Opinion(30)); // bob is the reference
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
        server.worldData.savedGame = [1];

        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));

        Assert.That(logs, Does.Contain("Join point aborted: the issuer bob reported a desync."));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));

        var writer = new ByteWriter();
        writer.WriteInt32(0);
        writer.WritePrefixedBytes([66]);
        writer.WritePrefixedBytes([]);
        State(bob).HandleWorldDataUpload(new ByteReader(writer.ToArray()));
        Assert.That(server.worldData.savedGame, Is.EqualTo(new byte[] { 1 }));
    }

    [Test]
    public void SecondReport_WhileAJoinPointRuns_AsksForTracesButStartsNoSecondJoinPoint()
    {
        Send(alice, Opinion(30));
        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));

        Assert.DoesNotThrow(() => State(carol).HandleDesynced(new ClientDesyncedPacket(30, 4)));

        Assert.That(carol.status, Is.EqualTo(PlayerStatus.Desynced));
        Assert.That(CountSent(alice, Packets.Server_Traces), Is.EqualTo(2));
        Assert.That(CountCmds(CommandType.CreateJoinPoint), Is.EqualTo(1));
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
    }

    [Test]
    public void DesyncReport_WithPauseOnDesyncOff_DoesNotPauseButMakesJoinPoint()
    {
        server.settings.pauseOnDesync = false;
        Send(alice, Opinion(30));

        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));

        Assert.That(WorldCmdTypes(), Does.Not.Contain(CommandType.PauseAll));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void DesyncReport_WithoutTheDesyncJoinPointFlag_PausesButMakesNoJoinPoint()
    {
        server.settings.autoJoinPoint = AutoJoinPointFlags.Join | AutoJoinPointFlags.Autosave;
        Send(alice, Opinion(30));

        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));

        Assert.That(WorldCmdTypes(), Does.Contain(CommandType.PauseAll));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void WorldReadyBetweenReports_DoesNotRepeatTraceRequestsPausesOrJoinPoints()
    {
        Send(alice, Opinion(30));
        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));
        server.worldData.AbortJoinPointCreation();
        Sent(alice).Clear();
        var pauses = CountCmds(CommandType.PauseAll);

        for (var i = 0; i < 3; i++)
        {
            State(bob).HandleWorldReady(new ByteReader(Array.Empty<byte>()));
            Assert.That(bob.status, Is.EqualTo(PlayerStatus.Desynced)); // a standing report keeps the status
            State(bob).HandleDesynced(new ClientDesyncedPacket(60 + i * 30, 4));
        }

        Assert.That(Sent(alice), Does.Not.Contain(Packets.Server_Traces));
        Assert.That(CountCmds(CommandType.PauseAll), Is.EqualTo(pauses));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(ReportLines("bob"), Is.EqualTo(1));
    }

    [Test]
    public void ReportAfterTheMonitorForgetsThePlayer_IsHandledAgain()
    {
        Send(alice, Opinion(30));
        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));
        server.worldData.AbortJoinPointCreation();
        Sent(alice).Clear();

        // What a rejoin does to the monitor (HandleRejoin), followed by the reload that ends in Playing.
        server.syncMonitor.Forget(bob);
        bob.status = PlayerStatus.Playing;
        State(bob).HandleDesynced(new ClientDesyncedPacket(90, 4));

        Assert.That(ReportLines("bob"), Is.EqualTo(2));
        Assert.That(Sent(alice), Does.Contain(Packets.Server_Traces));
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void JoinPointWithoutSource_SkipsDesyncedPlayersWhenThereIsNoReference()
    {
        alice.status = PlayerStatus.Desynced;

        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);

        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
    }

    [Test]
    public void JoinPointWithoutSource_SkipsSimulatingPlayersAndArbiters()
    {
        alice.status = PlayerStatus.Simulating;
        bob.type = PlayerType.Arbiter;

        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);

        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(carol.id));
    }

    [Test]
    public void RelayedOpinions_KeepTheNewestTen()
    {
        for (var tick = 30; tick <= 30 * 12; tick += 30)
            Send(alice, Opinion(tick));

        var newestTen = Enumerable.Range(3, 10).Select(i => Raw(Opinion(30 * i))).ToList();
        Assert.That(server.worldData.syncInfos, Is.EqualTo(newestTen));
    }

    [Test]
    public void Relay_ExcludesArbiters()
    {
        var arbiter = TestServers.AddPlayingPlayer(server, "arbiter");
        arbiter.type = PlayerType.Arbiter;

        Send(alice, Opinion(30));

        Assert.That(Sent(arbiter), Does.Not.Contain(Packets.Server_SyncInfo));
        Assert.That(Sent(bob), Does.Contain(Packets.Server_SyncInfo));
    }

    [TestCase(StandaloneDesyncCheck.Log)]
    [TestCase(StandaloneDesyncCheck.Off)]
    public void OutsideReportMode_DesyncReport_IsOnlyLoggedOnce(StandaloneDesyncCheck mode)
    {
        server.settings.standaloneDesyncCheck = mode;
        Send(alice, Opinion(30));
        Sent(alice).Clear();

        Assert.DoesNotThrow(() => State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4)));
        State(bob).HandleDesynced(new ClientDesyncedPacket(60, 4));

        Assert.That(logs, Does.Contain("Desync reported by bob at tick 30."));
        Assert.That(ReportLines("bob"), Is.EqualTo(1));
        Assert.That(bob.status, Is.EqualTo(PlayerStatus.Playing));
        Assert.That(Sent(alice), Does.Not.Contain(Packets.Server_Traces));
        Assert.That(WorldCmdTypes(), Does.Not.Contain(CommandType.PauseAll));
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
    }

    [Test]
    public void HostedDesync_StillAsksTheHost()
    {
        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        var guest = TestServers.AddPlayingPlayer(hosted, "guest");

        State(guest).HandleDesynced(new ClientDesyncedPacket(30, 4));

        Assert.That(Sent(host), Does.Contain(Packets.Server_Traces));
        Assert.That(guest.status, Is.EqualTo(PlayerStatus.Desynced));
    }

    [Test]
    public void HostedTraces_FromTheHost_AreForwardedAndFromOthersIgnored()
    {
        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        var guest = TestServers.AddPlayingPlayer(hosted, "guest");
        var other = TestServers.AddPlayingPlayer(hosted, "other");

        State(host).HandleTraces(TracesFor(guest));
        State(other).HandleTraces(TracesFor(guest));
        State(guest).HandleTraces(TracesFor(other));

        Assert.That(CountSent(guest, Packets.Server_Traces), Is.EqualTo(1));
        Assert.That(Sent(other), Does.Not.Contain(Packets.Server_Traces));
    }

    [Test]
    public void HostedAutosave_FromADesyncedHost_StillStartsAJoinPoint()
    {
        var hosted = TestServers.Hosted("host");
        hosted.settings.autoJoinPoint |= AutoJoinPointFlags.Autosave;
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        host.status = PlayerStatus.Desynced;

        State(host).HandleAutosaving(new ClientAutosavingPacket(JoinPointRequestReason.Save));

        Assert.That(hosted.worldData.CreatingJoinPoint, Is.True);
    }
}

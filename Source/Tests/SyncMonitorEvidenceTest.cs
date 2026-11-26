using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using static Tests.SyncOpinions;

namespace Tests;

// Evidence in the desync monitor and the traces handler (Task 17): alice is the reference, bob and carol compare.
[TestFixture]
public class SyncMonitorEvidenceTest
{
    private TempDataDir dir = null!;
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!, carol = null!;
    private EventRecorder recorder = null!;

    [SetUp]
    public void SetUp()
    {
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        dir = new TempDataDir();
        server = Worlds.WithHistory(dir.Path);
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Report;
        server.evidence = new EvidencePolicy(server);
        alice = TestServers.AddPlayingPlayer(server, "alice");
        bob = TestServers.AddPlayingPlayer(server, "bob");
        carol = TestServers.AddPlayingPlayer(server, "carol");
        recorder = new EventRecorder(server);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private IEnumerable<ServerEvent> Of(string kind) => recorder.Events.Where(e => e.Kind == kind);

    private static ServerPlayingState State(ServerPlayer p) => (ServerPlayingState)p.conn.StateObj!;
    private static List<Packets> Sent(ServerPlayer p) => ((RecordingConnection)p.conn).SentPackets;

    private static ClientTracesPacket TracesFor(ServerPlayer target) =>
        new() { playerId = target.id, rawTraces = [1], rawJittedMethods = [2] };

    private void Mismatch(ServerPlayer player)
    {
        Send(alice, Opinion(30));
        Send(player, Opinion(30, world: 2));
    }

    [Test]
    public void Mismatch_RaisesDesyncDetected_WithTheAttachment()
    {
        Mismatch(bob);

        var e = Of("desync.detected").Single();
        Assert.That(e.Data["incident"], Does.Match(@"^000001-\d{8}T\d{6}Z$"));
        Assert.That(e.Data["evidence"], Is.EqualTo("queued"));
        var evidence = (DesyncEvidence)e.Attachment!;
        Assert.That(evidence.Incident, Is.EqualTo(e.Data["incident"]));
        Assert.That(evidence.Player, Is.EqualTo("bob"));
        Assert.That(evidence.Reference, Is.EqualTo("alice"));
        Assert.That(evidence.Mismatch, Is.EqualTo("Wrong random state for the world"));
        Assert.That(evidence.ReferenceOpinion.worldRandomStates, Is.EqualTo(new List<uint> { 1 }));
        Assert.That(evidence.PlayerOpinion.worldRandomStates, Is.EqualTo(new List<uint> { 2 }));
        Assert.That(e.Data["reference"], Is.EqualTo("alice"));
    }

    [Test]
    public void RateLimitedMismatch_RaisesWithoutTheAttachment()
    {
        HistoryTestSettings.Change(server, s => s with { Evidence = s.Evidence with { MaxPerHour = 1 } });
        Mismatch(bob);
        Send(carol, Opinion(30, world: 2));

        var events = Of("desync.detected").ToList();
        Assert.That(events, Has.Count.EqualTo(2));
        Assert.That(events[0].Attachment, Is.Not.Null);
        Assert.That(events[1].Attachment, Is.Null);
        Assert.That(events[1].Data["evidence"], Does.StartWith("skipped: "));
        Assert.That(events[1].Data["incident"], Is.EqualTo(""));
    }

    [Test]
    public void TracesFromTheReference_RaiseEvidenceTraces()
    {
        Mismatch(bob);
        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));
        Sent(bob).Clear();

        State(alice).HandleTraces(TracesFor(bob));

        Assert.That(Sent(bob), Does.Contain(Packets.Server_Traces));
        var incident = (string)Of("desync.detected").Single().Data["incident"];
        var e = Of("evidence.traces").Single();
        Assert.That(e.Data["incident"], Is.EqualTo(incident));
        var traces = (TraceEvidence)e.Attachment!;
        Assert.That(traces.Incident, Is.EqualTo(incident));
        Assert.That(traces.Reference, Is.EqualTo("alice"));
        Assert.That(traces.Traces, Is.EqualTo(new byte[] { 1 }));
        Assert.That(traces.Jitted, Is.EqualTo(new byte[] { 2 }));
        Assert.That(e.Text, Is.EqualTo($"Evidence: traces from alice for incident {incident} are queued."));
    }

    [Test]
    public void TracesFromAnotherPlayer_DoNot()
    {
        Mismatch(bob);
        State(bob).HandleDesynced(new ClientDesyncedPacket(30, 4));

        State(carol).HandleTraces(TracesFor(bob));

        Assert.That(Of("evidence.traces"), Is.Empty);
    }

    [Test]
    public void Generation_IsTheBaseAfterAKeptJoinPoint_AndNoneAfterAStagedOne()
    {
        Send(alice, Opinion(30));
        Worlds.JoinPoint(server, alice, [20, 21, 22], (0, [30]));
        var kept = server.history!.BaseGeneration;
        Assert.That(kept, Is.Not.Null);

        Send(bob, Opinion(30, world: 2));
        var first = (DesyncEvidence)Of("desync.detected").Single().Attachment!;
        Assert.That(first.Generation, Is.EqualTo(kept));
        Assert.That(first.WorldSha256, Is.EqualTo(server.history.WorldSha256));
        Assert.That(first.WorldSha256, Is.Not.Empty);

        Worlds.JoinPoint(server, alice, new byte[65 * HistoryLimits.MiB - 1024], (0, [30]));
        Assert.That(server.history.BaseGeneration, Is.Null);
        Send(alice, Opinion(60));
        Send(carol, Opinion(60, world: 2));
        var second = (DesyncEvidence)Of("desync.detected").Last().Attachment!;
        Assert.That(second.Generation, Is.EqualTo("none"));
    }

    [Test]
    public void WithoutAPolicy_TheRaiseSaysEvidenceIsOff()
    {
        server.evidence = null;

        Mismatch(bob);

        var e = Of("desync.detected").Single();
        Assert.That(e.Data["evidence"], Is.EqualTo("skipped: evidence is turned off"));
        Assert.That(e.Data["incident"], Is.EqualTo(""));
        Assert.That(e.Attachment, Is.Null);
    }

    [Test]
    public void HostedServer_RelaysTracesAsToday()
    {
        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        var other = TestServers.AddPlayingPlayer(hosted, "other");
        Assert.That(hosted.evidence, Is.Null);
        var events = new EventRecorder(hosted);

        State(host).HandleTraces(TracesFor(other));

        Assert.That(Sent(other), Does.Contain(Packets.Server_Traces));
        Assert.That(events.Events, Is.Empty);
    }
}

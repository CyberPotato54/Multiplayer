using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using static Tests.SyncOpinions;

namespace Tests;

[TestFixture]
public class DesyncEventsTest
{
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
        server = TestServers.Standalone();
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Report;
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
    }

    private IEnumerable<ServerEvent> Of(string kind) => recorder.Events.Where(e => e.Kind == kind);

    [Test]
    public void Reported_IsRaisedWithTheLogLine()
    {
        server.playerManager.OnDesync(bob, 30, 0);

        var e = Of("desync.reported").Single();
        Assert.That(e.Player, Is.EqualTo("bob"));
        Assert.That(e.Text, Is.EqualTo("Desync reported by bob at tick 30."));
        Assert.That(e.Data["tick"], Is.EqualTo("30"));
        Assert.That(logs, Does.Contain("Desync reported by bob at tick 30."));
    }

    [Test]
    public void Reported_IsRaisedOutsideReportMode()
    {
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Log;

        server.playerManager.OnDesync(bob, 30, 0);

        Assert.That(Of("desync.reported").Count(), Is.EqualTo(1));
    }

    [Test]
    public void SecondReportByTheSamePlayer_RaisesNothingNew()
    {
        server.playerManager.OnDesync(bob, 30, 0);
        server.playerManager.OnDesync(bob, 60, 0);

        Assert.That(Of("desync.reported").Count(), Is.EqualTo(1));
    }

    [Test]
    public void Aborted_ByTheIssuersReport()
    {
        server.worldData.savedGame = [1];
        Send(alice, Opinion(30));
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob), Is.True);

        server.playerManager.OnDesync(bob, 30, 0);

        var kinds = recorder.Kinds.ToList();
        Assert.That(kinds, Does.Contain("desync.reported"));
        Assert.That(kinds.IndexOf("desync.reported"), Is.LessThan(kinds.IndexOf("joinpoint.aborted")));
        var aborted = Of("joinpoint.aborted").Single();
        Assert.That(aborted.Data["reason"], Is.EqualTo("issuer_desynced"));
        Assert.That(aborted.Player, Is.EqualTo("bob"));
        Assert.That(aborted.Text, Is.EqualTo("Join point aborted: the issuer bob reported a desync."));
    }

    [Test]
    public void Detected_IsRaisedForAMismatch()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));

        var e = Of("desync.detected").Single();
        Assert.That(e.Player, Is.EqualTo("bob"));
        Assert.That(e.Text, Is.EqualTo("bob differs from reference alice in the window starting at tick 30."));
        Assert.That(e.Data, Is.EquivalentTo(new Dictionary<string, string>
        {
            ["reference"] = "alice", ["tick"] = "30", ["incident"] = "", ["evidence"] = "skipped: evidence is turned off"
        }));
    }

    [Test]
    public void Detected_SecondWindowOfTheSamePlayer_RaisesNothingAndLogsNothingMore()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Send(alice, Opinion(60));
        Send(bob, Opinion(60, world: 2));

        Assert.That(Of("desync.detected").Count(), Is.EqualTo(1));
        Assert.That(logs.Count(l => l.Contains(" differs from reference ")), Is.EqualTo(1));
    }

    [Test]
    public void Matching_RaisesNothing()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30));

        Assert.That(Of("desync.detected"), Is.Empty);
    }

    [Test]
    public void ANewReference_RestartsTheEvent()
    {
        Send(alice, Opinion(30));
        Send(bob, Opinion(30, world: 2));
        Assert.That(Of("desync.detected").Count(), Is.EqualTo(1));

        alice.Disconnect(MpDisconnectReason.ClientLeft);
        Send(carol, Opinion(90));
        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(carol.id));
        Send(bob, Opinion(90, world: 2));

        var detected = Of("desync.detected").ToList();
        Assert.That(detected, Has.Count.EqualTo(2));
        Assert.That(detected[1].Player, Is.EqualTo("bob"));
        Assert.That(detected[1].Data["reference"], Is.EqualTo("carol"));
    }
}

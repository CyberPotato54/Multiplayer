using Multiplayer.Common;
using static Tests.SyncOpinions;

namespace Tests;

// Plan 4 Task 4: a skipped player issues no join point (J1) and a skipped issuer's overdue join point is aborted with
// its own text and reason, without excluding the account (J2).
[TestFixture]
public class LagJoinPointTest
{
    private const int Limit = MultiplayerServer.JoinPointTimeoutSeconds * MultiplayerServer.NetTicksPerSecond;

    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!;

    [SetUp]
    public void SetUp()
    {
        logs = new List<string>();
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        server = TestServers.Standalone();
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Log;
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [2];
        server.joinPointLimiter = new JoinPointRequestLimiter(server);
        LagFixtures.Attach(server);
        alice = TestServers.AddPlayingPlayer(server, "alice");
        bob = TestServers.AddPlayingPlayer(server, "bob");
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    [Test]
    public void J1_SkippedReference_IsNotChosen()
    {
        Send(alice, Opinion(30));
        Assert.That(server.syncMonitor.ReferenceId, Is.EqualTo(alice.id));
        server.lagPolicy!.Skip(alice, "anna", true);

        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);

        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
    }

    [Test]
    public void J1_SkippedFirstPlayer_IsPassedOver()
    {
        server.lagPolicy!.Skip(alice, "anna", true);

        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);

        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
    }

    [Test]
    public void J1_NobodyWaitedFor_ReturnsFalse()
    {
        server.lagPolicy!.Skip(alice, "anna", true);
        server.lagPolicy.Skip(bob, "anna", true);
        using var detail = new DetailCapture();

        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.False);

        Assert.That(detail.Lines,
            Does.Contain("Join point skipped: no playing player available for standalone creation"));
    }

    [Test]
    public void J1_SkippedSourcePlayer_FallsBackToTheElection()
    {
        var anna = TestServers.AddPlayingPlayer(server, "anna", true, true);
        server.lagPolicy!.Skip(anna, "anna", true);

        server.HandleChatCommand(anna, "joinpoint");

        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
        Assert.That(logs.Any(l => l.StartsWith("Join point started at tick ") && l.EndsWith(" by alice.")), Is.True);
    }

    [Test]
    public void J1_WaitedSourcePlayer_StaysTheIssuer()
    {
        var anna = TestServers.AddPlayingPlayer(server, "anna", true, true);

        server.HandleChatCommand(anna, "joinpoint");

        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(anna.id));
    }

    [Test]
    public void J1_Hosted_ChoosesAsToday()
    {
        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");

        Assert.That(hosted.worldData.TryStartJoinPointCreation(true, sourcePlayer: host), Is.True);

        Assert.That(hosted.worldData.JoinPointIssuerId, Is.Null);
    }

    [Test]
    public void J2_SkippedIssuer_L406_IssuerBehind_Excluded_Disconnected()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
        server.lagPolicy!.Skip(alice, "the wait rule", false);
        var raised = new List<ServerEvent>();
        server.events.Raised += raised.Add;

        server.worldData.AbortOverdueJoinPoint(Limit);

        Assert.Multiple(() =>
        {
            Assert.That(logs, Does.Contain(
                "Join point aborted: the issuer alice is far behind and did not upload within 900 s. It is disconnected."));
            var aborted = raised.Single(e => e.Kind == "joinpoint.aborted");
            Assert.That(aborted.Data!["reason"], Is.EqualTo("issuer_behind"));
            Assert.That(server.joinPointLimiter!.IsExcludedIssuer(alice), Is.True);
            Assert.That(alice.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected));
        });
    }

    [Test]
    public void J2_WaitedIssuer_KeepsPlan2Handling()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        var raised = new List<ServerEvent>();
        server.events.Raised += raised.Add;

        server.worldData.AbortOverdueJoinPoint(Limit);

        Assert.Multiple(() =>
        {
            Assert.That(logs, Does.Contain(
                "Join point aborted: the issuer alice did not upload the world within 15 minutes and is disconnected."));
            Assert.That(raised.Single(e => e.Kind == "joinpoint.aborted").Data!["reason"], Is.EqualTo("issuer_timeout"));
            Assert.That(server.joinPointLimiter!.IsExcludedIssuer(alice), Is.True);
        });
    }
}

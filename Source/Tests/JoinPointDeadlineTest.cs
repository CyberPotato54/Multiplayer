using System.Reflection;
using Multiplayer.Common;

namespace Tests;

// Task 20: the join point deadline is a setting, and an issuer that timed out is not chosen again for 30 minutes.
[TestFixture]
public class JoinPointDeadlineTest
{
    private static readonly MethodInfo TickNet =
        typeof(MultiplayerServer).GetMethod("TickNet", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!;
    private JoinPointRequestLimiter limiter = null!;

    [SetUp]
    public void SetUp()
    {
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        server = TestServers.Standalone();
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [2];
        limiter = new JoinPointRequestLimiter(server);
        server.joinPointLimiter = limiter;
        server.EverySecond += limiter.OnSecond;
        alice = AccountTestPlayers.AddPlaying(server, "alice");
        bob = AccountTestPlayers.AddPlaying(server, "bob");
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private void Tick(int times)
    {
        for (var i = 0; i < times; i++) TickNet.Invoke(server, null);
    }

    private int AbortLines => logs.Count(l => l.StartsWith("Join point aborted"));

    private void SetTimeout(int seconds) =>
        HistoryTestSettings.Change(server, s => s with { History = s.History with { JoinPointTimeoutSeconds = seconds } });

    [Test]
    public void TimeoutSetting_IsReadAtUse()
    {
        SetTimeout(60);
        var raised = new List<ServerEvent>();
        server.events.Raised += raised.Add;
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Tick(60 * MultiplayerServer.NetTicksPerSecond - 1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Tick(1);
        Assert.Multiple(() =>
        {
            Assert.That(server.worldData.CreatingJoinPoint, Is.False);
            Assert.That(AbortLines, Is.EqualTo(1));
            Assert.That(raised.Single(e => e.Kind == "joinpoint.aborted").Data!["reason"], Is.EqualTo("issuer_timeout"));
        });
    }

    [Test]
    public void DefaultTimeout_Is900Seconds()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Tick(MultiplayerServer.JoinPointTimeoutSeconds * MultiplayerServer.NetTicksPerSecond - 1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Tick(1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(AbortLines, Is.EqualTo(1));
    }

    [Test]
    public void NoAbort_AfterAnUpload()
    {
        SetTimeout(60);
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        server.worldData.EndJoinPointCreation();
        Tick(120 * MultiplayerServer.NetTicksPerSecond);
        Assert.That(AbortLines, Is.EqualTo(0));
        Assert.That(limiter.ExcludedIssuers, Is.Empty);
    }

    [Test]
    public void LateUpload_IsIgnoredAsToday()
    {
        SetTimeout(60);
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Tick(60 * MultiplayerServer.NetTicksPerSecond);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        // The issuer is disconnected, so nothing it uploads later reaches the world data.
        Assert.That(alice.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected));
    }

    [Test]
    public void TheAccount_IsNotChosenAsIssuerFor30Minutes_ThenAgain()
    {
        SetTimeout(60);
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
        Tick(60 * MultiplayerServer.NetTicksPerSecond);
        Assert.That(limiter.ExcludedIssuers, Has.Count.EqualTo(1));

        // Alice reconnects as the same account.
        var again = AccountTestPlayers.AddPlaying(server, "alice");
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
        server.worldData.EndJoinPointCreation();

        for (var i = 0; i < HistoryLimits.ExcludedIssuerSeconds; i++) server.RaiseEverySecond();
        Assert.That(limiter.ExcludedIssuers, Is.Empty);
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.AnyOf(again.id, bob.id));
        Assert.That(limiter.IsExcludedIssuer(again), Is.False);
    }

    [Test]
    public void ExplicitIssuers_AreNotAffected()
    {
        limiter.ExcludeIssuer(JoinPointRequestLimiter.IssuerKey(alice));
        Assert.That(server.worldData.TryStartJoinPointCreation(true, alice), Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
    }

    [Test]
    public void ExcludedAccount_IsSkippedByTheServerChoice()
    {
        limiter.ExcludeIssuer(JoinPointRequestLimiter.IssuerKey(alice));
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
    }

    [Test]
    public void HostedServer_HasNoExclusion()
    {
        var hosted = TestServers.Hosted("host");
        TestServers.AddPlayingPlayer(hosted, "host");
        Assert.That(hosted.joinPointLimiter, Is.Null);
        Assert.That(hosted.worldData.TryStartJoinPointCreation(true), Is.True);
        hosted.worldData.AbortOverdueJoinPoint(10 * MultiplayerServer.JoinPointTimeoutSeconds * MultiplayerServer.NetTicksPerSecond);
        Assert.That(hosted.worldData.CreatingJoinPoint, Is.True);
        Assert.That(AbortLines, Is.EqualTo(0));
    }
}

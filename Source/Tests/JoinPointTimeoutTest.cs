using System.Reflection;
using Multiplayer.Common;

namespace Tests;

// On a standalone server a join point whose issuer never uploads the world is aborted after
// MultiplayerServer.JoinPointTimeoutSeconds and its issuer disconnected, as if it had left, so it cannot block joiners
// and autosaves for good (packet fuzzer finding F-14).
[TestFixture]
public class JoinPointTimeoutTest
{
    private const int Limit = MultiplayerServer.JoinPointTimeoutSeconds * MultiplayerServer.NetTicksPerSecond;

    private static readonly MethodInfo TickNet =
        typeof(MultiplayerServer).GetMethod("TickNet", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!;

    [SetUp]
    public void SetUp()
    {
        logs = new List<string>();
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        server = TestServers.Standalone();
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [2];
        alice = TestServers.AddPlayingPlayer(server, "alice");
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private static string AbortLine(string issuer) =>
        $"Join point aborted: the issuer {issuer} did not upload the world within 15 minutes and is disconnected.";

    // A player who joined and waits in ServerLoading for the running join point.
    private ServerPlayer AddWaitingJoiner(string name)
    {
        var joiner = server.playerManager.OnConnected(new RecordingConnection(name));
        joiner.hasJoined = true;
        joiner.conn.ChangeState(ConnectionStateEnum.ServerLoading);
        return joiner;
    }

    private void Tick(int times)
    {
        for (var i = 0; i < times; i++)
            TickNet.Invoke(server, null);
    }

    [Test]
    public void OverdueJoinPoint_IsAborted_AndItsWaitersLoadTheStoredWorld()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
        var bob = AddWaitingJoiner("bob");
        var carol = AddWaitingJoiner("carol");

        server.worldData.AbortOverdueJoinPoint(Limit - 1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True, "one loop iteration before the timeout");
        Assert.That(bob.conn.State, Is.EqualTo(ConnectionStateEnum.ServerLoading));

        server.worldData.AbortOverdueJoinPoint(Limit);
        Assert.Multiple(() =>
        {
            Assert.That(server.worldData.CreatingJoinPoint, Is.False, "the join point at the timeout");
            Assert.That(logs, Does.Contain(AbortLine("alice")));
            Assert.That(logs.Count(l => l.StartsWith("Join point aborted")), Is.EqualTo(1), "abort lines");
            Assert.That(new[] { bob.conn.State, carol.conn.State }, Has.All.EqualTo(ConnectionStateEnum.ServerPlaying),
                "the waiting joiners, right after the abort");
            Assert.That(((RecordingConnection)bob.conn).SentPackets, Does.Contain(Packets.Server_WorldData));
            // Disconnected, so a late upload of this join point's world cannot become the next join point's.
            Assert.That(alice.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected), "the issuer");
            Assert.That(server.playerManager.Players, Does.Not.Contain(alice));
        });

        // The next autosave starts a new join point, made by a player who loaded the stored world.
        bob.status = PlayerStatus.Playing;
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
    }

    [Test]
    public void ServerLoop_AbortsTheJoinPoint_TheTimeoutAfterItStarted()
    {
        var bob = TestServers.AddPlayingPlayer(server, "bob");
        Tick(MultiplayerServer.NetTicksPerSecond); // the join point starts one second into the run
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));

        Tick(Limit - 1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True, $"at NetTimer {server.NetTimer}");
        Assert.That(alice.conn.State, Is.EqualTo(ConnectionStateEnum.ServerPlaying));

        Tick(1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False, $"at NetTimer {server.NetTimer}");
        Assert.That(logs.Count(l => l == AbortLine("alice")), Is.EqualTo(1));
        Assert.That(alice.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected));

        // A new join point gets the whole timeout again.
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(bob.id));
        Tick(Limit - 1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.True, $"the second join point at NetTimer {server.NetTimer}");
        Tick(1);
        Assert.That(server.worldData.CreatingJoinPoint, Is.False, $"the second join point at NetTimer {server.NetTimer}");
        Assert.That(logs.Count(l => l == AbortLine("bob")), Is.EqualTo(1));
    }

    // F0 plan T7: RaiseEverySecond is the last statement of the once-a-second block, so an EverySecond handler sees the
    // join point as the same second's abort left it.
    [Test]
    public void EverySecondHandlers_SeeTheJoinPointAfterTheTimeoutAbort()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        Tick(Limit - 1);
        bool? creating = null;
        server.EverySecond += () => creating = server.worldData.CreatingJoinPoint;

        Tick(1);

        Assert.That(creating, Is.False, "the join point as the handler of the timeout second sees it");
    }

    // Nit 3 of the round 1 final review: the line printed timeoutSeconds / 60, so a joinPointTimeoutSeconds of 90
    // logged "1 minutes". Whole minutes are given in minutes, any other value in seconds.
    [TestCase(60, "1 minute")]
    [TestCase(90, "90 seconds")]
    [TestCase(900, "15 minutes")]
    [TestCase(3599, "3599 seconds")]
    public void AbortLine_GivesTheTimeout_InMinutesOrSeconds(int seconds, string text)
    {
        HistoryTestSettings.Change(server, s => s with { History = s.History with { JoinPointTimeoutSeconds = seconds } });
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);

        server.worldData.AbortOverdueJoinPoint(seconds * MultiplayerServer.NetTicksPerSecond);

        Assert.That(logs, Does.Contain(
            $"Join point aborted: the issuer alice did not upload the world within {text} and is disconnected."));
    }

    [Test]
    public void FinishedJoinPoint_IsNotAffected()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        server.worldData.EndJoinPointCreation();

        server.worldData.AbortOverdueJoinPoint(10 * Limit);

        Assert.That(logs.Any(l => l.StartsWith("Join point aborted")), Is.False);
        Assert.That(alice.conn.State, Is.EqualTo(ConnectionStateEnum.ServerPlaying));
    }

    [Test]
    public void HostedServer_KeepsItsJoinPoint()
    {
        var hosted = TestServers.Hosted("host");
        TestServers.AddPlayingPlayer(hosted, "host");
        Assert.That(hosted.worldData.TryStartJoinPointCreation(true), Is.True);

        hosted.worldData.AbortOverdueJoinPoint(10 * Limit);

        Assert.That(hosted.worldData.CreatingJoinPoint, Is.True);
        Assert.That(logs.Any(l => l.StartsWith("Join point aborted")), Is.False);
    }
}

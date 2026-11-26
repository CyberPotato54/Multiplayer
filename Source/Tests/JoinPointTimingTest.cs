using System.Text.RegularExpressions;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class JoinPointTimingTest
{
    private TempDataDir dir = null!;
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ServerPlayer alice = null!, bob = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        server = TestServers.Standalone(dir.Path);
        server.worldData.savedGame = [1, 2, 3];
        server.worldData.sessionData = [];
        server.persistence!.WriteJoinPoint(server.worldData, 100);
        server.gameTimer = 150;
        server.timings = new ServerTimings();
        alice = TestServers.AddPlayingPlayer(server, "alice");
        bob = TestServers.AddPlayingPlayer(server, "bob");
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private string SavedPath(string name) => Path.Combine(dir.Path, "Saved", name);
    private List<string> Matching(string pattern) => logs.Where(l => Regex.IsMatch(l, pattern)).ToList();
    private int IndexOfMatch(string pattern) => logs.FindIndex(l => Regex.IsMatch(l, pattern));
    private int IndexOfStart(string prefix) => logs.FindIndex(l => l.StartsWith(prefix));

    private void FailTheWrite()
    {
        File.Delete(SavedPath("session.dat"));
        Directory.CreateDirectory(SavedPath("session.dat"));
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);
        TestServerHelpers.CompleteJoinPoint(server, alice);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        logs.Clear();
    }

    [Test]
    public void CompletedJoinPoint_LogsCauseIssuerWorldBytesAndWrite()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice, cause: JoinPointCauses.Command);
        TestServerHelpers.CompleteJoinPoint(server, alice);

        const string pattern = @"^Timing: join point at tick 150 \(command, issuer alice\): upload after \d+ ms, world bytes 1, write \d+ ms \(written\)\.$";
        Assert.That(Matching(pattern), Has.Count.EqualTo(1));
        Assert.That(IndexOfMatch(pattern), Is.GreaterThan(logs.IndexOf("Join point completed at tick 150.")));
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(""));
    }

    [Test]
    public void FailedWrite_SaysFailed()
    {
        File.Delete(SavedPath("session.dat"));
        Directory.CreateDirectory(SavedPath("session.dat"));
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);
        TestServerHelpers.CompleteJoinPoint(server, alice);

        Assert.That(logs.Single(l => l.StartsWith("Timing: join point at")), Does.EndWith("(failed)."));
    }

    [Test]
    public void NoPersistence_SaysNotStored()
    {
        server = TestServers.Standalone();
        server.timings = new ServerTimings();
        server.gameTimer = 150;
        var player = TestServers.AddPlayingPlayer(server, "alice");
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: player);
        TestServerHelpers.CompleteJoinPoint(server, player);

        Assert.That(logs.Single(l => l.StartsWith("Timing: join point at")), Does.EndWith("(not stored)."));
    }

    [Test]
    public void WithoutTimings_LogsNoTimingLine()
    {
        server.timings = null;
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);
        TestServerHelpers.CompleteJoinPoint(server, alice);
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);
        server.worldData.AbortJoinPointCreation();

        Assert.That(logs.Any(l => l.StartsWith("Timing:")), Is.False);
    }

    [Test]
    public void Hosted_LogsNoTimingLine()
    {
        var hosted = TestServers.Hosted("host");
        hosted.timings = new ServerTimings();
        var host = TestServers.AddPlayingPlayer(hosted, "host2");
        hosted.worldData.TryStartJoinPointCreation(true, sourcePlayer: host);
        TestServerHelpers.CompleteJoinPoint(hosted, host);
        hosted.worldData.TryStartJoinPointCreation(true, sourcePlayer: host);
        hosted.worldData.AbortJoinPointCreation();

        Assert.That(logs.Any(l => l.StartsWith("Timing:")), Is.False);
    }

    [Test]
    public void SaveRequestThroughTheLimiter_IsCauseSaveRequest()
    {
        server.joinPointLimiter = new JoinPointRequestLimiter(server);
        server.joinPointLimiter.Handle(bob, JoinPointRequestReason.Save);

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo("save request"));
    }

    [Test]
    public void WorldTravelThroughTheLimiter_IsCauseWorldView()
    {
        server.joinPointLimiter = new JoinPointRequestLimiter(server) { MapStreamingOn = _ => true };
        server.joinPointLimiter.Handle(bob, JoinPointRequestReason.WorldTravel);

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo("world view"));
    }

    [Test]
    public void JoinPointCommand_IsCauseCommand()
    {
        server.chatCmdManager.Handle(new RecordingChatSource(), "joinpoint");

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
        Assert.That(server.worldData.JoinPointIssuerId, Is.EqualTo(alice.id));
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo("command"));
    }

    [Test]
    public void DirectCallWithoutCause_IsOther()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);

        Assert.That(server.worldData.JoinPointCause, Is.EqualTo("other"));
    }

    [Test]
    public void Abort_ClearsTheCause_AndTheNextJoinPointCarriesItsOwn()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice, cause: JoinPointCauses.Command);
        server.worldData.AbortJoinPointCreation();

        Assert.That(Matching(@"^Timing: join point started at tick 150 \(command, issuer alice\) aborted after \d+ ms without an upload\.$"),
            Has.Count.EqualTo(1));
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(""));

        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice, cause: JoinPointCauses.Shutdown);
        TestServerHelpers.CompleteJoinPoint(server, alice);

        Assert.That(logs.Single(l => l.StartsWith("Timing: join point at")), Does.Contain("(shutdown, issuer alice)"));
        Assert.That(server.worldData.JoinPointCause, Is.EqualTo(""));
    }

    [Test]
    public void IssuerLeaves_TheAbortLineKeepsItsName()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice, cause: JoinPointCauses.Command);
        server.playerManager.SetDisconnected(alice.conn, MpDisconnectReason.NetFailed);

        const string pattern = @"^Timing: join point started at tick 150 \(command, issuer alice\) aborted after \d+ ms without an upload\.$";
        Assert.That(Matching(pattern), Has.Count.EqualTo(1));
        Assert.That(IndexOfMatch(pattern), Is.LessThan(logs.IndexOf("Join point aborted: the issuer alice left.")));
    }

    [Test]
    public void OverdueJoinPoint_LogsTheAbortTiming()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice, cause: JoinPointCauses.Command);
        server.worldData.AbortOverdueJoinPoint(1_000_000);

        var timing = IndexOfMatch(@"^Timing: join point started at tick 150 \(command, issuer alice\) aborted after \d+ ms without an upload\.$");
        Assert.That(timing, Is.GreaterThanOrEqualTo(0));
        Assert.That(timing, Is.LessThan(IndexOfStart("Join point aborted: the issuer alice did not upload")));
    }

    [Test]
    public void AbortWithoutAJoinPoint_LogsNothing()
    {
        server.worldData.AbortJoinPointCreation();

        Assert.That(logs.Any(l => l.StartsWith("Timing:")), Is.False);
    }

    [Test]
    public void RetryAfterAFailedWrite_LogsItsTiming()
    {
        FailTheWrite();
        Directory.Delete(SavedPath("session.dat"));
        server.commands.PauseAll();

        Assert.That(server.PersistCommandLog("stop"), Is.True);

        const string pattern = @"^Timing: join point written again \(stop\) in \d+ ms \(written\)\.$";
        Assert.That(Matching(pattern), Has.Count.EqualTo(1));
        Assert.That(IndexOfMatch(pattern),
            Is.GreaterThan(logs.IndexOf("Wrote the last join point to Saved/ again (stop).")));
    }

    [Test]
    public void RetryStillFailing_LogsFailed()
    {
        FailTheWrite();
        server.commands.PauseAll();

        Assert.That(server.PersistCommandLog("stop"), Is.False);

        Assert.That(Matching(@"^Timing: join point written again \(stop\) in \d+ ms \(failed\)\.$"),
            Has.Count.EqualTo(1));
    }

    [Test]
    public void QuietPeriodicRetry_LogsOneFailedLine()
    {
        FailTheWrite();
        server.commands.PauseAll();

        Assert.That(server.PersistCommandLog("periodic"), Is.False);
        Assert.That(server.PersistCommandLog("periodic"), Is.False);

        Assert.That(Matching(@"^Timing: join point written again \(periodic\) in \d+ ms \(failed\)\.$"),
            Has.Count.EqualTo(1));
    }
}

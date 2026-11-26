using System.Text.RegularExpressions;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ServerTimingLinesTest
{
    private TempDataDir? dir;
    private List<string> logs = null!;

    [SetUp]
    public void SetUp()
    {
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir?.Dispose();
        dir = null;
    }

    private MultiplayerServer StandaloneWithPersistence()
    {
        dir = new TempDataDir();
        var server = TestServers.Standalone(dir.Path);
        server.timings = new ServerTimings();
        return server;
    }

    private List<string> Matching(string pattern) => logs.Where(l => Regex.IsMatch(l, pattern)).ToList();

    [Test]
    public void CommandLogWrite_LogsItsTiming()
    {
        var server = StandaloneWithPersistence();
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [];
        server.persistence!.WriteJoinPoint(server.worldData, 100);
        server.gameTimer = 150;
        server.commands.PauseAll();

        Assert.That(server.PersistCommandLog("periodic"), Is.True);
        var saved = logs.IndexOf("Saved the command log (periodic) at tick 150.");
        Assert.That(saved, Is.GreaterThanOrEqualTo(0));
        Assert.That(logs[saved + 1],
            Does.Match(@"^Timing: command log \(periodic\) written in \d+ ms, command count 1\.$"));
    }

    [Test]
    public void WorldForAJoiner_LogsItsBuildTimeAndSize()
    {
        var server = TestServers.Standalone();
        server.timings = new ServerTimings();
        server.worldData.savedGame = [1, 2, 3];
        server.worldData.sessionData = [4];
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        logs.Clear();

        alice.conn.ChangeState(ConnectionStateEnum.ServerLoading);

        var lines = Matching(@"^Timing: world for alice built in \d+ ms, bytes (\d+)\.$");
        Assert.That(lines, Has.Count.EqualTo(1));
        var bytes = Regex.Match(lines[0], @"bytes (\d+)\.$").Groups[1].Value;
        Assert.That(logs, Does.Contain("World response sent: " + bytes));
    }

    [Test]
    public void WorldForAJoiner_Hosted_LogsNoTiming()
    {
        var server = TestServers.Hosted("host");
        server.timings = new ServerTimings();
        server.worldData.savedGame = [1, 2, 3];
        server.worldData.sessionData = [4];
        var bob = TestServers.AddPlayingPlayer(server, "bob");
        logs.Clear();

        bob.conn.ChangeState(ConnectionStateEnum.ServerLoading);

        Assert.That(logs.Count(l => l.StartsWith("World response sent: ")), Is.EqualTo(1));
        Assert.That(logs.Any(l => l.StartsWith("Timing:")), Is.False);
    }

    [TestCase(StandaloneDesyncCheck.Off)]
    [TestCase(StandaloneDesyncCheck.Log)]
    public void Opinions_AreCountedInEveryMode(StandaloneDesyncCheck mode)
    {
        var server = TestServers.Standalone();
        server.timings = new ServerTimings();
        server.settings.standaloneDesyncCheck = mode;
        var alice = TestServers.AddPlayingPlayer(server, "alice");

        SyncOpinions.Send(alice, SyncOpinions.Opinion(30));
        SyncOpinions.Send(alice, SyncOpinions.Opinion(30));

        Assert.That(server.timings.Opinions.Count, Is.EqualTo(2));
    }

    [Test]
    public void OpinionSummary_IsLoggedWhenTheMinuteTurns()
    {
        var server = TestServers.Standalone();
        server.timings = new ServerTimings();
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        SyncOpinions.Send(alice, SyncOpinions.Opinion(30));
        logs.Clear();

        for (var i = 0; i < 1799; i++) server.TickNet();
        Assert.That(logs.Any(l => l.Contains("sync opinions")), Is.False);

        server.TickNet();
        Assert.That(Matching(@"^Timing: sync opinions in the last \d+ s: 1, \d+ ms in all, longest \d+ ms, bytes \d+\.$"),
            Has.Count.EqualTo(1));
    }

    [Test]
    public void Hosted_DesyncCheck_RecordsNothing()
    {
        var server = TestServers.Hosted("host");
        server.timings = new ServerTimings();
        var host = TestServers.AddPlayingPlayer(server, "host");

        SyncOpinions.Send(host, SyncOpinions.Opinion(30));

        Assert.That(server.timings.Opinions.Count, Is.EqualTo(0));
    }

    [Test]
    public void Hosted_OpinionSummary_IsNotLogged()
    {
        var server = TestServers.Hosted("host");
        server.timings = new ServerTimings();
        server.timings.Opinions.Add(1.0, 10);
        logs.Clear();

        for (var i = 0; i < 1800; i++) server.TickNet();

        Assert.That(server.timings.Opinions.Count, Is.EqualTo(1));
        Assert.That(logs.Any(l => l.StartsWith("Timing:")), Is.False);
    }

    [Test]
    public void Hosted_CommandLog_StaysRefused()
    {
        var server = TestServers.Hosted("host");
        server.timings = new ServerTimings();
        server.worldData.savedGame = [1];

        Assert.That(server.PersistCommandLog("stop"), Is.False);
        Assert.That(logs.Any(l => l.StartsWith("Timing:")), Is.False);
    }
}

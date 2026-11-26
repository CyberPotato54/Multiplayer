using Multiplayer.Common;

namespace Tests;

// On a standalone server no map command comes before CreateJoinPoint in its tick. A client that replays the command
// from the log (a joiner after the join point aborted, which still finds it there) runs the world queue before the map
// queues on each tick, so a map command stamped earlier in the same tick would run after the replayed reload on that
// client and before it on the players who executed the join point live. A world command stamped earlier in the same
// tick sits in the world queue with CreateJoinPoint and keeps its place, so it moves nothing.
[TestFixture]
public class JoinPointTickOrderTest
{
    private List<string> logs = null!;

    [SetUp]
    public void SetUp()
    {
        logs = new List<string>();
        ServerLog.info = logs.Add;
        ServerLog.error = _ => { };
    }

    [TearDown]
    public void TearDown() { ServerLog.info = null; ServerLog.error = null; MultiplayerServer.instance = null; }

    private static List<ScheduledCommand> Log(MultiplayerServer server) =>
        server.worldData.mapCmds.Values.SelectMany(l => l)
            .Select(b => ScheduledCommand.Deserialize(new ByteReader(b)))
            .ToList();

    private static ScheduledCommand JoinPointCmd(MultiplayerServer server) =>
        Log(server).Single(c => c.type == CommandType.CreateJoinPoint);

    private static void SendMapCommand(MultiplayerServer server, int mapId) =>
        server.commands.Send(CommandType.MapTimeSpeed, ScheduledCommand.NoFaction, mapId, [2]);

    private static MultiplayerServer StandaloneWithPlayers(out ServerPlayer bob)
    {
        var server = TestServers.Standalone();
        server.worldData.savedGame = [1];
        server.worldData.mapData[0] = [0];
        TestServers.AddPlayingPlayer(server, "alice");
        bob = TestServers.AddPlayingPlayer(server, "bob");
        return server;
    }

    [Test]
    public void JoinPointAfterAMapCommandOfTheSameTick_TakesTheNextTick_OnStandalone()
    {
        var server = StandaloneWithPlayers(out var bob);
        server.gameTimer = 50;
        SendMapCommand(server, 0);

        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob), Is.True);

        var mapCmd = Log(server).Single(c => c.type == CommandType.MapTimeSpeed);
        Assert.That(mapCmd.ticks, Is.EqualTo(50));
        Assert.That(JoinPointCmd(server).ticks, Is.EqualTo(51));
        Assert.That(server.gameTimer, Is.EqualTo(51));
        // A client may simulate tick 50 once it holds every command sent before tick 51, the map command included.
        Assert.That(server.sentCmdsSnapshot, Is.EqualTo(1));
        Assert.That(logs, Does.Contain("Join point moved to tick 51: the log holds a map command of tick 50."));
        Assert.That(logs, Does.Contain("Join point started at tick 51 by bob."));
    }

    // OnStandaloneDesync sends PauseAll right before its forced join point (pauseOnDesync). Both are world commands, so
    // a joiner runs them in their sending order, as the live players do.
    [Test]
    public void JoinPointAfterAWorldCommandOfTheSameTick_KeepsItsTick_OnStandalone()
    {
        var server = StandaloneWithPlayers(out var bob);
        server.gameTimer = 50;
        server.commands.PauseAll();
        var snapshot = server.sentCmdsSnapshot;

        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob), Is.True);

        Assert.That(JoinPointCmd(server).ticks, Is.EqualTo(50));
        Assert.That(server.gameTimer, Is.EqualTo(50));
        Assert.That(server.sentCmdsSnapshot, Is.EqualTo(snapshot));
        Assert.That(logs, Has.None.StartsWith("Join point moved"));
        Assert.That(logs, Does.Contain("Join point started at tick 50 by bob."));
    }

    [Test]
    public void JoinPointInATickWithoutCommands_KeepsItsTick_OnStandalone()
    {
        var server = StandaloneWithPlayers(out var bob);
        server.gameTimer = 49;
        SendMapCommand(server, 0);
        server.gameTimer = 50;
        var snapshot = server.sentCmdsSnapshot;

        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob), Is.True);

        Assert.That(JoinPointCmd(server).ticks, Is.EqualTo(50));
        Assert.That(server.gameTimer, Is.EqualTo(50));
        Assert.That(server.sentCmdsSnapshot, Is.EqualTo(snapshot));
        Assert.That(logs, Has.None.StartsWith("Join point moved"));
        Assert.That(logs, Does.Contain("Join point started at tick 50 by bob."));
    }

    // After a restart the log can hold commands stamped with the tick the server resumes at.
    [Test]
    public void JoinPointAfterAStoredCommandOfTheSameTick_TakesTheNextTick_OnStandalone()
    {
        var server = StandaloneWithPlayers(out var bob);
        server.worldData.mapCmds[3] =
            [ScheduledCommand.Serialize(new ScheduledCommand(CommandType.Designator, 70, 0, 3, 1, [1]))];
        server.gameTimer = 70;

        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);

        Assert.That(JoinPointCmd(server).ticks, Is.EqualTo(71));
        Assert.That(logs, Does.Contain("Join point moved to tick 71: the log holds a map command of tick 70."));
    }

    // Hosted games keep their join point timing: the host executes the join point live and joiners load its save.
    [Test]
    public void HostedJoinPointAfterACommandOfTheSameTick_KeepsItsTick()
    {
        var server = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(server, "host");
        TestServers.AddPlayingPlayer(server, "guest");
        server.gameTimer = 50;
        SendMapCommand(server, 0);

        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: host), Is.True);

        Assert.That(JoinPointCmd(server).ticks, Is.EqualTo(50));
        Assert.That(server.gameTimer, Is.EqualTo(50));
        Assert.That(logs, Has.None.StartsWith("Join point moved"));
    }
}

using System.Linq;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class StopPersistenceTest
{
    private string tempDir = null!;
    private List<string> logs = null!;

    [SetUp]
    public void SetUp()
    {
        tempDir = Path.Combine(Path.GetTempPath(), $"mp-stop-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        logs = new List<string>();
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        Directory.Delete(tempDir, true);
    }

    private static byte[] Cmd(CommandType type, int tick) =>
        ScheduledCommand.Serialize(new ScheduledCommand(type, tick, 0, ScheduledCommand.Global, 1, []));

    // Saved/ holds a join point at tick 100 with one world command; the server's clock is at 150.
    private MultiplayerServer ServerWithJoinPoint()
    {
        var server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1, 2, 3];
        server.worldData.sessionData = [];
        server.worldData.mapCmds[ScheduledCommand.Global] = [Cmd(CommandType.Sync, 100)];
        server.persistence!.WriteJoinPoint(server.worldData, 100);
        server.gameTimer = 150;
        return server;
    }

    // What Saved/world_cmds.dat holds, read as the file (a load keeps the PlayerCount commands in it).
    private List<CommandType> StoredWorldCmdTypes() =>
        ScheduledCommand.DeserializeCmds(File.ReadAllBytes(Path.Combine(tempDir, "Saved", "world_cmds.dat")))
            .Select(c => c.type).ToList();

    private int SavedTick() => BitConverter.ToInt32(File.ReadAllBytes(Path.Combine(tempDir, "Saved", "state.bin")), 0);

    // Call last in a test: it replaces MultiplayerServer.instance.
    private List<CommandType> ReloadedWorldCmdTypes(out int tick)
    {
        var reloaded = TestServers.Standalone(tempDir);
        reloaded.persistence!.LoadInto(reloaded);
        tick = reloaded.gameTimer;
        return reloaded.worldData.mapCmds[ScheduledCommand.Global]
            .Select(b => ScheduledCommand.Deserialize(new ByteReader(b)).type).ToList();
    }

    [Test]
    public void Stop_SavesCommandsSinceLastJoinPoint()
    {
        var server = ServerWithJoinPoint();
        server.commands.PauseAll();

        server.TryStop();

        Assert.That(logs, Does.Contain("Saved the command log (stop) at tick 150."));
        Assert.That(ReloadedWorldCmdTypes(out var tick), Is.EqualTo(new[] { CommandType.Sync, CommandType.PauseAll }));
        Assert.That(tick, Is.EqualTo(150));
    }

    [Test]
    public void Stop_WithPlayers_LogsTheirLeaveCommandsFirst()
    {
        var server = ServerWithJoinPoint();
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        alice.currentMapId = 3;

        server.TryStop();

        Assert.That(server.playerManager.Players, Is.Empty);
        Assert.That(logs.Count(l => l.StartsWith("Saved the command log")), Is.EqualTo(1));
        Assert.That(StoredWorldCmdTypes(),
            Is.EqualTo(new[] { CommandType.Sync, CommandType.PlayerCount, CommandType.TimeSpeedVote }));
        // The log is balanced (the leave is the last word on the map), so the load keeps every command and adds none:
        // a client that replays it plays the history that was played, with its viewer counts.
        Assert.That(ReloadedWorldCmdTypes(out _),
            Is.EqualTo(new[] { CommandType.Sync, CommandType.PlayerCount, CommandType.TimeSpeedVote }));
        Assert.That(logs.Any(l => l.Contains("open views")), Is.False);
    }

    [Test]
    public void StopDuringJoinPoint_SavesFullLogAgainstPreviousBase()
    {
        var server = ServerWithJoinPoint();
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        server.commands.PauseAll();

        server.TryStop();

        Assert.That(File.ReadAllBytes(Path.Combine(tempDir, "Saved", "world.dat")), Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(ReloadedWorldCmdTypes(out var tick), Is.EqualTo(new[]
        {
            CommandType.Sync, CommandType.CreateJoinPoint, CommandType.PauseAll, CommandType.TimeSpeedVote
        }));
        Assert.That(tick, Is.EqualTo(150));
    }

    [Test]
    public void LastPlayerLeaving_SavesTheLog()
    {
        var server = ServerWithJoinPoint();
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        var bob = TestServers.AddPlayingPlayer(server, "bob");

        alice.Disconnect(MpDisconnectReason.ClientLeft);
        Assert.That(SavedTick(), Is.EqualTo(100));

        bob.Disconnect(MpDisconnectReason.ClientLeft);
        Assert.That(SavedTick(), Is.EqualTo(150));
        Assert.That(logs, Does.Contain("Saved the command log (last player left) at tick 150."));
        Assert.That(ReloadedWorldCmdTypes(out _),
            Is.EqualTo(new[] { CommandType.Sync, CommandType.TimeSpeedVote, CommandType.TimeSpeedVote }));
    }

    [Test]
    public void Stop_InBootstrapMode_WritesNothing()
    {
        var server = TestServers.Standalone(tempDir);
        server.BootstrapMode = true;

        server.TryStop();

        Assert.That(Directory.Exists(Path.Combine(tempDir, "Saved")), Is.False);
    }

    [Test]
    public void Stop_OnHostedServer_WritesNothing()
    {
        var server = TestServers.Standalone(tempDir);
        server.IsStandaloneServer = false;
        server.worldData.savedGame = [1];

        server.TryStop();

        Assert.That(Directory.Exists(Path.Combine(tempDir, "Saved")), Is.False);
    }

    [Test]
    public void PersistCommandLog_WithoutAStoredBaseSave_WritesNothing()
    {
        // A world in memory (for example from a bootstrap upload) that never completed a join point.
        var server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1, 2, 3];
        server.worldData.mapCmds[ScheduledCommand.Global] = [Cmd(CommandType.Sync, 10)];
        server.gameTimer = 20;

        Assert.That(server.PersistCommandLog("stop"), Is.False);
        server.TryStop();

        Assert.That(Directory.Exists(Path.Combine(tempDir, "Saved")), Is.False);
        Assert.That(logs.Any(l => l.StartsWith("Saved the command log")), Is.False);
    }

    [Test]
    public void PersistCommandLog_WithoutAnyWorld_WritesNothing()
    {
        var server = TestServers.Standalone(tempDir);

        Assert.That(server.PersistCommandLog("stop"), Is.False);

        Assert.That(Directory.Exists(Path.Combine(tempDir, "Saved")), Is.False);
    }

    [Test]
    public void Stop_WithPlayers_ReloadsWithNoCutLinesAndKeepsTheViewerCounts()
    {
        var server = ServerWithJoinPoint();
        foreach (var name in new[] { "alice", "bob", "carol" })
            TestServers.AddPlayingPlayer(server, name).currentMapId = 3;
        server.commands.PauseAll();
        logs.Clear();

        server.TryStop();

        Assert.That(StoredWorldCmdTypes().Count(t => t == CommandType.PlayerCount), Is.EqualTo(3));
        var types = ReloadedWorldCmdTypes(out var tick);
        Assert.That(tick, Is.EqualTo(150));
        Assert.That(types.Count(t => t == CommandType.PlayerCount), Is.EqualTo(3));
        Assert.That(types.Count(t => t == CommandType.TimeSpeedVote), Is.EqualTo(3));
        Assert.That(types, Has.Count.EqualTo(StoredWorldCmdTypes().Count), "a clean stop adds nothing on load");
        Assert.That(logs.Any(l => l.Contains("interrupted save") || l.Contains("cut every") || l.Contains("truncated")), Is.False);
    }

    [Test]
    public void StopDuringJoinPoint_DoesNotCompleteItAfterwards()
    {
        var server = ServerWithJoinPoint();
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);

        server.TryStop();

        Assert.That(server.worldData.CreatingJoinPoint, Is.False);
        Assert.That(File.ReadAllBytes(Path.Combine(tempDir, "Saved", "world.dat")), Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(server.worldData.WaitJoinPoint().IsCompleted, Is.True); // waiters are released
    }

    [Test]
    public void IssuerLeavingMidJoinPoint_AsLastPlayer_SavesFullLogAgainstPreviousBase()
    {
        var server = ServerWithJoinPoint();
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);

        alice.Disconnect(MpDisconnectReason.ClientLeft);

        Assert.That(logs, Does.Contain("Saved the command log (last player left) at tick 150."));
        Assert.That(File.ReadAllBytes(Path.Combine(tempDir, "Saved", "world.dat")), Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(ReloadedWorldCmdTypes(out _), Is.EqualTo(new[]
        {
            CommandType.Sync, CommandType.CreateJoinPoint, CommandType.TimeSpeedVote
        }));
    }

    [Test]
    public void FailedJoinPointWrite_StopsTheCommandLogFromBeingPairedWithAnUnknownBase()
    {
        var server = ServerWithJoinPoint();
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        // Make the join point's write fail halfway: session.dat cannot be replaced.
        var session = Path.Combine(tempDir, "Saved", "session.dat");
        File.Delete(session);
        Directory.CreateDirectory(session);
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);

        TestServerHelpers.CompleteJoinPoint(server, alice);

        Assert.That(logs.Any(l => l.StartsWith("Failed to persist standalone join point")), Is.True);
        Assert.That(server.PersistCommandLog("stop"), Is.False);
        Assert.That(logs.Any(l => l.StartsWith("Saved the command log")), Is.False);
    }

    private string SavedPath(string name) => Path.Combine(tempDir, "Saved", name);

    // A join point at tick 150 issued by alice, whose write fails at session.dat; session.dat stays a directory.
    private MultiplayerServer ServerWithAFailedJoinPointWrite(out ServerPlayer alice)
    {
        var server = ServerWithJoinPoint();
        alice = TestServers.AddPlayingPlayer(server, "alice");
        File.Delete(SavedPath("session.dat"));
        Directory.CreateDirectory(SavedPath("session.dat"));
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);
        TestServerHelpers.CompleteJoinPoint(server, alice);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        return server;
    }

    [Test]
    public void AConnectionThatNeverJoined_Disconnecting_WritesNothing()
    {
        var server = ServerWithJoinPoint();
        server.commands.PauseAll(); // the log changed, so a save would write
        var stranger = TestServers.AddUnauthenticated(server);

        stranger.Disconnect(MpDisconnectReason.Generic);

        Assert.That(SavedTick(), Is.EqualTo(100));
        Assert.That(logs.Any(l => l.StartsWith("Saved the command log")), Is.False);
    }

    [Test]
    public void LastPlayingPlayerLeaving_WhileAJoinedPlayerIsStillLoading_SavesTheLog()
    {
        var server = ServerWithJoinPoint();
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        var bob = server.playerManager.OnConnected(new RecordingConnection("bob"));
        bob.hasJoined = true; // joined, but not in the playing state yet: the clock does not run for bob

        alice.Disconnect(MpDisconnectReason.ClientLeft);

        Assert.That(server.playerManager.Players, Does.Contain(bob));
        Assert.That(logs, Does.Contain("Saved the command log (last player left) at tick 150."));
        Assert.That(SavedTick(), Is.EqualTo(150));
    }

    [Test]
    public void SecondTryStop_SavesNothingMore()
    {
        var server = ServerWithJoinPoint();
        server.commands.PauseAll();

        server.TryStop();
        server.TryStop();

        Assert.That(logs.Count(l => l.StartsWith("Saved the command log")), Is.EqualTo(1));
    }

    [Test]
    public void PersistCommandLog_WhenTheWriteThrows_LogsItAndThePeriodicSaveRetries()
    {
        var server = ServerWithJoinPoint();
        server.commands.PauseAll();
        Directory.CreateDirectory(SavedPath("world_cmds.dat.tmp"));

        Assert.That(server.PersistCommandLog("stop"), Is.False);

        Assert.That(logs.Any(l => l.StartsWith("Failed to save the command log (stop): ")), Is.True);
        Assert.That(logs.Any(l => l.StartsWith("Saved the command log")), Is.False);
        Assert.That(SavedTick(), Is.EqualTo(100));

        Directory.Delete(SavedPath("world_cmds.dat.tmp"));
        Assert.That(server.PersistCommandLogIfChanged(), Is.True);
        Assert.That(SavedTick(), Is.EqualTo(150));
    }

    [Test]
    public void FailedJoinPointWrite_IsClearedByTheNextJoinPoint()
    {
        var server = ServerWithAFailedJoinPointWrite(out var alice);
        Directory.Delete(SavedPath("session.dat"));

        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);
        TestServerHelpers.CompleteJoinPoint(server, alice);

        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
        server.commands.PauseAll();
        Assert.That(server.PersistCommandLog("stop"), Is.True);
    }

    [Test]
    public void FailedJoinPointWrite_IsWrittenAgainAtTheNextSave_ThenTheLogIsSaved()
    {
        var server = ServerWithAFailedJoinPointWrite(out _);
        Directory.Delete(SavedPath("session.dat")); // the disk error has passed
        server.commands.PauseAll();

        Assert.That(server.PersistCommandLog("stop"), Is.True);

        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
        Assert.That(logs, Does.Contain("Wrote the last join point to Saved/ again (stop)."));
        Assert.That(logs, Does.Contain("Saved the command log (stop) at tick 150."));
        Assert.That(File.Exists(SavedPath("session.dat")), Is.True);
        Assert.That(File.ReadAllBytes(SavedPath("world.dat")), Is.EqualTo(new byte[] { 9 }));
        Assert.That(ReloadedWorldCmdTypes(out var tick), Is.EqualTo(new[] { CommandType.PauseAll }));
        Assert.That(tick, Is.EqualTo(150));
    }

    [Test]
    public void FailedJoinPointWrite_StillFailingAtTheNextSave_RefusesTheLog()
    {
        var server = ServerWithAFailedJoinPointWrite(out _);
        server.commands.PauseAll();

        Assert.That(server.PersistCommandLog("stop"), Is.False);

        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        Assert.That(logs.Any(l => l.StartsWith("Failed to write the last join point to Saved/ again (stop): ")), Is.True);
        Assert.That(logs, Does.Contain(
            "Did not save the command log (stop): the last join point could not be written, so the base save in Saved/ is of unknown age."));
        Assert.That(logs.Any(l => l.StartsWith("Saved the command log")), Is.False);
        Assert.That(SavedTick(), Is.EqualTo(100));
    }

    [Test]
    public void FailedJoinPointWrite_LeavesAMarker_AndALoadRefusesTheMixedSavedDirectory()
    {
        ServerWithAFailedJoinPointWrite(out _);

        Assert.That(File.Exists(SavedPath("joinpoint.incomplete")), Is.True);
        var reloaded = TestServers.Standalone(tempDir);
        Assert.Throws<InconsistentSavedException>(() => reloaded.persistence!.LoadInto(reloaded));
        Assert.That(reloaded.worldData.savedGame, Is.Null);
        Assert.That(reloaded.worldData.mapCmds, Is.Empty);
    }

    [Test]
    public void FailedJoinPointWrite_StillFailingAtTheNextSave_KeepsTheMarker()
    {
        var server = ServerWithAFailedJoinPointWrite(out _);

        Assert.That(server.PersistCommandLog("stop"), Is.False);

        Assert.That(File.Exists(SavedPath("joinpoint.incomplete")), Is.True);
    }

    [Test]
    public void FailedJoinPointWrite_WrittenAgain_RemovesTheMarker_AndSavedLoadsCleanly()
    {
        var server = ServerWithAFailedJoinPointWrite(out _);
        Directory.Delete(SavedPath("session.dat"));

        Assert.That(server.PersistCommandLog("stop"), Is.True);

        Assert.That(File.Exists(SavedPath("joinpoint.incomplete")), Is.False);
        var reloaded = TestServers.Standalone(tempDir);
        reloaded.persistence!.LoadInto(reloaded);
        Assert.That(reloaded.worldData.savedGame, Is.EqualTo(new byte[] { 9 }));
        Assert.That(reloaded.gameTimer, Is.EqualTo(150));
    }

    [Test]
    public void FailedJoinPointWrite_IsRetriedByThePeriodicSave_EvenWithoutNewCommands()
    {
        var server = ServerWithJoinPoint();
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);
        Assert.That(server.PersistCommandLogIfChanged(), Is.True); // the log, CreateJoinPoint included, is saved
        File.Delete(SavedPath("session.dat"));
        Directory.CreateDirectory(SavedPath("session.dat"));
        TestServerHelpers.CompleteJoinPoint(server, alice);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        Directory.Delete(SavedPath("session.dat")); // the disk error has passed; no command is sent

        Assert.That(server.PersistCommandLogIfChanged(), Is.True);

        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
        Assert.That(File.Exists(SavedPath("joinpoint.incomplete")), Is.False);
        Assert.That(logs, Does.Contain("Wrote the last join point to Saved/ again (periodic)."));
    }

    [Test]
    public void FailedJoinPointWrite_StillFailing_IsLoggedOnceByThePeriodicSave()
    {
        var server = ServerWithAFailedJoinPointWrite(out _);

        for (var i = 0; i < 3; i++)
            Assert.That(server.PersistCommandLogIfChanged(), Is.False);

        Assert.That(logs.Count(l => l.StartsWith("Failed to write the last join point to Saved/ again (periodic)")), Is.EqualTo(1));
        Assert.That(logs.Count(l => l.StartsWith("Did not save the command log (periodic)")), Is.EqualTo(1));

        Assert.That(server.PersistCommandLog("stop"), Is.False); // a stop always says so
        Assert.That(logs.Count(l => l.StartsWith("Did not save the command log (stop)")), Is.EqualTo(1));
    }

    // The periodic save.

    [Test]
    public void PeriodicSave_SkipsWhenNoCommandWasSent()
    {
        var server = ServerWithJoinPoint();

        Assert.That(server.PersistCommandLogIfChanged(), Is.False);
        Assert.That(SavedTick(), Is.EqualTo(100));
    }

    [Test]
    public void PeriodicSave_WritesOnceAfterNewCommands()
    {
        var server = ServerWithJoinPoint();
        server.commands.PauseAll();

        Assert.That(server.PersistCommandLogIfChanged(), Is.True);
        Assert.That(SavedTick(), Is.EqualTo(150));
        Assert.That(server.PersistCommandLogIfChanged(), Is.False);
        Assert.That(logs.Count(l => l == "Saved the command log (periodic) at tick 150."), Is.EqualTo(1));
    }

    [Test]
    public void PeriodicSave_DuringAJoinPoint_SavesTheFullLogAgainstThePreviousBase()
    {
        var server = ServerWithJoinPoint();
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);
        server.commands.PauseAll();

        Assert.That(server.PersistCommandLogIfChanged(), Is.True);

        Assert.That(SavedTick(), Is.EqualTo(150));
        Assert.That(logs, Does.Contain("Saved the command log (periodic) at tick 150."));
        Assert.That(File.ReadAllBytes(Path.Combine(tempDir, "Saved", "world.dat")), Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(ReloadedWorldCmdTypes(out _), Is.EqualTo(new[]
        {
            CommandType.Sync, CommandType.CreateJoinPoint, CommandType.PauseAll
        }));
    }

    [Test]
    public void DebugReset_MarksTheLogChanged_SoThePeriodicSaveWritesTheClearedLog()
    {
        var server = ServerWithJoinPoint();
        server.settings.debugMode = true;
        server.settings.devModeScope = DevModeScope.Everyone;
        server.startingTimer = 100;
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        server.commands.PauseAll();
        Assert.That(server.PersistCommandLogIfChanged(), Is.True);

        ((ServerPlayingState)alice.conn.StateObj!).HandleDebug(new Multiplayer.Common.Networking.Packet.ClientDebugPacket());

        Assert.That(server.PersistCommandLogIfChanged(), Is.True);
        Assert.That(SavedTick(), Is.EqualTo(100));
        Assert.That(server.PersistCommandLogIfChanged(), Is.False);
        Assert.That(ReloadedWorldCmdTypes(out var tick), Is.Empty);
        Assert.That(tick, Is.EqualTo(100));
    }

    [Test]
    public void TickNet_OnAHostedServer_NeverRunsThePeriodicSave()
    {
        var server = ServerWithJoinPoint();
        server.commands.PauseAll();
        server.IsStandaloneServer = false;
        var tickNet = typeof(MultiplayerServer).GetMethod("TickNet",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        for (var i = 0; i < MultiplayerServer.NetTicksPerSecond * MultiplayerServer.PeriodicSaveSeconds * 2; i++)
            tickNet.Invoke(server, null);

        Assert.That(SavedTick(), Is.EqualTo(100));
        Assert.That(logs.Any(l => l.StartsWith("Saved the command log")), Is.False);
    }

    [Test]
    public void PeriodicSave_WithoutABaseSave_WritesNothingAndKeepsRetrying()
    {
        var server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1];
        server.commands.PauseAll();

        Assert.That(server.PersistCommandLogIfChanged(), Is.False);
        Assert.That(Directory.Exists(Path.Combine(tempDir, "Saved")), Is.False);

        server.worldData.sessionData = [];
        server.persistence!.WriteJoinPoint(server.worldData, 5);
        Assert.That(server.PersistCommandLogIfChanged(), Is.True);
    }

    [Test]
    public void PeriodicSave_OnHostedAndBootstrapServers_WritesNothing()
    {
        var server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [];
        server.persistence!.WriteJoinPoint(server.worldData, 5);
        server.commands.PauseAll();
        server.BootstrapMode = true;
        Assert.That(server.PersistCommandLogIfChanged(), Is.False);
        server.BootstrapMode = false;
        server.IsStandaloneServer = false;
        Assert.That(server.PersistCommandLogIfChanged(), Is.False);
        Assert.That(logs.Any(l => l.StartsWith("Saved the command log")), Is.False);
    }

    [Test]
    public void TickNet_SavesEveryMinuteAndStillDropsUnauthenticatedConnections()
    {
        var server = ServerWithJoinPoint();
        server.commands.PauseAll();
        var silent = TestServers.AddUnauthenticated(server);
        var tickNet = typeof(MultiplayerServer).GetMethod("TickNet",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var perMinute = MultiplayerServer.NetTicksPerSecond * MultiplayerServer.PeriodicSaveSeconds;

        for (var i = 1; i < perMinute; i++)
            tickNet.Invoke(server, null);
        Assert.That(SavedTick(), Is.EqualTo(100));

        tickNet.Invoke(server, null);
        Assert.That(SavedTick(), Is.EqualTo(150));
        Assert.That(logs, Does.Contain("Saved the command log (periodic) at tick 150."));

        for (var i = 0; i < perMinute * 2; i++)
            tickNet.Invoke(server, null);
        Assert.That(silent.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected)); // the per-second branch still runs
    }
}

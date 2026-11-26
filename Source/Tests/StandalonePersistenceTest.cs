using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class StandalonePersistenceTest
{
    private string tempDir = null!;
    private List<string> logs = null!;

    [SetUp]
    public void SetUp()
    {
        logs = new List<string>();
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        tempDir = Path.Combine(Path.GetTempPath(), $"mp-standalone-persistence-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;

        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, true);
    }

    [Test]
    public void WriteJoinPoint_PersistsCommandsAndTickForReload()
    {
        var server = MultiplayerServer.instance = new MultiplayerServer(new ServerSettings())
        {
            IsStandaloneServer = true,
            persistence = new StandalonePersistence(tempDir),
        };

        server.worldData.savedGame = [1, 2, 3];
        server.worldData.sessionData = [4, 5, 6];
        server.worldData.mapData[7] = [7, 8, 9];

        var worldCmd = ScheduledCommand.Serialize(new ScheduledCommand(CommandType.Sync, 1234, 1, ScheduledCommand.Global, 5, [10]));
        var mapCmd = ScheduledCommand.Serialize(new ScheduledCommand(CommandType.Designator, 1234, 1, 7, 5, [11]));
        server.worldData.mapCmds[ScheduledCommand.Global] = [worldCmd];
        server.worldData.mapCmds[7] = [mapCmd];

        server.persistence.WriteJoinPoint(server.worldData, 1234);

        var reloadedServer = MultiplayerServer.instance = new MultiplayerServer(new ServerSettings())
        {
            IsStandaloneServer = true,
            persistence = new StandalonePersistence(tempDir),
        };

        var info = reloadedServer.persistence.LoadInto(reloadedServer);

        Assert.That(info, Is.Null);
        Assert.That(reloadedServer.gameTimer, Is.EqualTo(1234));
        Assert.That(reloadedServer.startingTimer, Is.EqualTo(1234));
        Assert.That(reloadedServer.worldData.savedGame, Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(reloadedServer.worldData.sessionData, Is.EqualTo(new byte[] { 4, 5, 6 }));
        Assert.That(reloadedServer.worldData.mapData[7], Is.EqualTo(new byte[] { 7, 8, 9 }));
        Assert.That(reloadedServer.worldData.mapCmds[ScheduledCommand.Global], Has.Count.EqualTo(1));
        Assert.That(reloadedServer.worldData.mapCmds[7], Has.Count.EqualTo(1));

        var reloadedWorldCmd = ScheduledCommand.Deserialize(new ByteReader(reloadedServer.worldData.mapCmds[ScheduledCommand.Global][0]));
        var reloadedMapCmd = ScheduledCommand.Deserialize(new ByteReader(reloadedServer.worldData.mapCmds[7][0]));

        Assert.That(reloadedWorldCmd.ticks, Is.EqualTo(1234));
        Assert.That(reloadedMapCmd.ticks, Is.EqualTo(1234));
        Assert.That(reloadedServer.worldData.standaloneWorldSnapshot.tick, Is.EqualTo(1234));
        Assert.That(reloadedServer.worldData.standaloneMapSnapshots[7].tick, Is.EqualTo(1234));
    }

    [Test]
    public void LoadInto_FallsBackToLatestReplaySectionTick()
    {
        var persistence = new StandalonePersistence(tempDir);
        persistence.EnsureDirectories();

        File.WriteAllBytes(Path.Combine(tempDir, "Saved", "world.dat"), [1]);
        File.WriteAllBytes(Path.Combine(tempDir, "Saved", "session.dat"), []);
        File.WriteAllBytes(Path.Combine(tempDir, "Saved", "world_cmds.dat"), ScheduledCommand.SerializeCmds(new List<ScheduledCommand>()));
        File.WriteAllBytes(Path.Combine(tempDir, "Saved", "info.xml"), ReplayInfo.Write(new ReplayInfo
        {
            sections = new List<ReplaySection>
            {
                new(100, 100),
                new(999, 999),
            }
        }));

        var server = MultiplayerServer.instance = new MultiplayerServer(new ServerSettings())
        {
            IsStandaloneServer = true,
            persistence = persistence,
        };

        persistence.LoadInto(server);

        Assert.That(server.gameTimer, Is.EqualTo(999));
        Assert.That(server.startingTimer, Is.EqualTo(999));
    }

    private static byte[] Cmd(CommandType type, int tick, int mapId) =>
        ScheduledCommand.Serialize(new ScheduledCommand(type, tick, 0, mapId, 1, []));

    [Test]
    public void WriteCommandLog_RoundTripsLogAndTickWithoutTouchingSaves()
    {
        var server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1, 2, 3];
        server.worldData.sessionData = [4];
        server.worldData.mapData[7] = [7];
        server.worldData.mapCmds[ScheduledCommand.Global] = [Cmd(CommandType.Sync, 100, ScheduledCommand.Global)];
        server.worldData.mapCmds[7] = [];
        server.persistence!.WriteJoinPoint(server.worldData, 100);

        server.worldData.savedGame = [9, 9, 9];
        server.worldData.mapCmds[ScheduledCommand.Global].Add(Cmd(CommandType.Sync, 150, ScheduledCommand.Global));
        server.worldData.mapCmds[7].Add(Cmd(CommandType.Designator, 160, 7));
        server.worldData.mapCmds[9] = [Cmd(CommandType.Designator, 170, 9)];
        server.persistence.WriteCommandLog(server.worldData, 200);

        var reloaded = TestServers.Standalone(tempDir);
        reloaded.persistence!.LoadInto(reloaded);

        Assert.That(reloaded.gameTimer, Is.EqualTo(200));
        Assert.That(reloaded.worldData.savedGame, Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(reloaded.worldData.mapData.Keys, Is.EquivalentTo(new[] { 7 }));
        Assert.That(reloaded.worldData.mapCmds[ScheduledCommand.Global], Has.Count.EqualTo(2));
        Assert.That(reloaded.worldData.mapCmds[7], Has.Count.EqualTo(1));
        Assert.That(reloaded.worldData.mapCmds[9], Has.Count.EqualTo(1));
        Assert.That(logs, Does.Contain("Loaded the command log from Saved/: 2 world and 2 map commands."));
    }

    // An empty log still loads, and writing it leaves no temporary files behind.
    [Test]
    public void WriteCommandLog_WithEmptyLog_RoundTripsAndLeavesNoTempFiles()
    {
        var server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1];
        server.persistence!.WriteJoinPoint(server.worldData, 50);

        server.persistence.WriteCommandLog(server.worldData, 60);

        var reloaded = TestServers.Standalone(tempDir);
        reloaded.persistence!.LoadInto(reloaded);
        Assert.That(reloaded.gameTimer, Is.EqualTo(60));
        Assert.That(reloaded.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(Directory.GetFiles(Path.Combine(tempDir, "Saved"), "*.tmp", SearchOption.AllDirectories), Is.Empty);
    }

    // A second command log write replaces the first, and a later join point drops the orphan files
    // of maps it does not hold.
    [Test]
    public void WriteCommandLog_Twice_ReplacesFirst_AndJoinPointDropsOrphanCmds()
    {
        var server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1];
        server.persistence!.WriteJoinPoint(server.worldData, 5);
        server.worldData.mapCmds[9] = [Cmd(CommandType.Designator, 10, 9)];
        server.persistence.WriteCommandLog(server.worldData, 10);
        server.worldData.mapCmds[9].Add(Cmd(CommandType.Designator, 20, 9));
        server.persistence.WriteCommandLog(server.worldData, 20);

        var reloaded = TestServers.Standalone(tempDir);
        reloaded.persistence!.LoadInto(reloaded);
        Assert.That(reloaded.worldData.mapCmds[9], Has.Count.EqualTo(2));

        reloaded.worldData.mapCmds = new Dictionary<int, List<byte[]>>();
        reloaded.persistence.WriteJoinPoint(reloaded.worldData, 30);
        Assert.That(File.Exists(Path.Combine(tempDir, "Saved", "maps", "9_cmds.dat")), Is.False);
    }

    private string Saved(string name) => Path.Combine(tempDir, "Saved", name);

    private void WriteSaved(byte[] worldCmds, int tick)
    {
        new StandalonePersistence(tempDir).EnsureDirectories();
        File.WriteAllBytes(Saved("world.dat"), [1]);
        File.WriteAllBytes(Saved("world_cmds.dat"), worldCmds);
        File.WriteAllBytes(Saved("state.bin"), BitConverter.GetBytes(tick));
    }

    private static byte[] Cmds(params int[] ticks) => ScheduledCommand.SerializeCmds(
        ticks.Select(t => new ScheduledCommand(CommandType.Sync, t, 0, ScheduledCommand.Global, 1, [1])).ToList());

    [Test]
    public void LoadInto_TruncatedWorldCmds_CutsToBeforeTheLastKeptCommand_AndKeepsTheOriginal()
    {
        var truncated = Cmds(100, 200)[..^3];
        WriteSaved(truncated, 300);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(server.gameTimer, Is.EqualTo(300)); // nothing is kept, so the saved tick stands
        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(File.ReadAllBytes(Saved("world_cmds.dat.bad")), Is.EqualTo(truncated));
        Assert.That(ScheduledCommand.DeserializeCmds(File.ReadAllBytes(Saved("world_cmds.dat"))), Is.Empty);
        Assert.That(logs, Does.Contain(
            "Saved/world_cmds.dat is truncated: kept 1 of 2 commands. The original is kept as world_cmds.dat.bad."));
        Assert.That(logs, Does.Contain(
            "Saved/: cut every command file to before tick 100 because world_cmds.dat is damaged. Dropped 1 more commands."));
    }

    [Test]
    public void LoadInto_HugeStoredCount_DoesNotPreallocate()
    {
        WriteSaved(BitConverter.GetBytes(50_000_000), 300);

        var server = TestServers.Standalone(tempDir);
        var before = GC.GetAllocatedBytesForCurrentThread();
        server.persistence!.LoadInto(server);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(allocated, Is.LessThan(5_000_000));
        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(logs, Does.Contain(
            "Saved/world_cmds.dat is truncated: kept 0 of 50000000 commands. The original is kept as world_cmds.dat.bad."));
    }

    [Test]
    public void LoadInto_CommandPastSavedTick_IsAnInterruptedSave_DropsItAndKeepsTheClock()
    {
        var original = Cmds(100, 350);
        WriteSaved(original, 300);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(server.gameTimer, Is.EqualTo(300));
        Assert.That(server.startingTimer, Is.EqualTo(300));
        Assert.That(server.worldData.standaloneWorldSnapshot.tick, Is.EqualTo(300));
        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Has.Count.EqualTo(1));
        Assert.That(File.ReadAllBytes(Saved("world_cmds.dat.bad")), Is.EqualTo(original));
        Assert.That(File.ReadAllBytes(Saved("world_cmds.dat")), Is.EqualTo(Cmds(100)));
        Assert.That(logs, Does.Contain(
            "Saved/ holds commands after the saved tick 300, up to tick 350: an interrupted save. Dropped 1 commands at or after tick 300."));
    }

    private static byte[] Concat(params byte[][] parts)
    {
        return parts.SelectMany(part => part).ToArray();
    }

    [Test]
    public void LoadInto_HugeCommandLength_DoesNotAllocateByIt()
    {
        // One command declared, whose length prefix claims 1 GB.
        WriteSaved(Concat(BitConverter.GetBytes(1), BitConverter.GetBytes(0x40000000), [1, 2, 3]), 300);

        var server = TestServers.Standalone(tempDir);
        var before = GC.GetAllocatedBytesForCurrentThread();
        server.persistence!.LoadInto(server);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(allocated, Is.LessThan(5_000_000));
        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(logs, Does.Contain(
            "Saved/world_cmds.dat is truncated: kept 0 of 1 commands. The original is kept as world_cmds.dat.bad."));
    }

    [Test]
    public void LoadInto_CommandThatDoesNotParse_KeepsTheOnesBeforeIt()
    {
        // Second command is a well-framed blob of 2 bytes, too short to be a command.
        var good = Cmds(100);
        var file = Concat(BitConverter.GetBytes(2), good[4..], BitConverter.GetBytes(2), [1, 2]);
        WriteSaved(file, 300);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(logs, Does.Contain(
            "Saved/world_cmds.dat is truncated: kept 1 of 2 commands. The original is kept as world_cmds.dat.bad."));
    }

    [Test]
    public void LoadInto_NegativeCountAndEmptyFile_AreSetAside()
    {
        WriteSaved(BitConverter.GetBytes(-5), 300);
        new StandalonePersistence(tempDir).EnsureDirectories();
        File.WriteAllBytes(Saved("maps/4_cmds.dat"), []);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(server.worldData.mapCmds[4], Is.Empty);
        Assert.That(File.Exists(Saved("world_cmds.dat.bad")), Is.True);
        Assert.That(File.Exists(Saved("maps/4_cmds.dat.bad")), Is.True);
        Assert.That(logs, Does.Contain("Saved/world_cmds.dat is truncated: kept 0 of -5 commands. The original is kept as world_cmds.dat.bad."));
        Assert.That(logs, Does.Contain("Saved/world_cmds.dat: the command count is unreadable."));
        Assert.That(logs, Does.Contain("Saved/maps/4_cmds.dat is truncated: kept 0 of 0 commands. The original is kept as 4_cmds.dat.bad."));
        Assert.That(logs, Does.Contain("Saved/maps/4_cmds.dat: the command count is unreadable."));
    }

    [Test]
    public void LoadInto_TruncatedMapAndOrphanCmds_AreSetAsideWithTheirPaths()
    {
        WriteSaved(Cmds(10), 300);
        File.WriteAllBytes(Saved("maps/3.dat"), [3]);
        var map = new ScheduledCommand(CommandType.Designator, 20, 0, 3, 1, [1]);
        var orphan = new ScheduledCommand(CommandType.Designator, 30, 0, 8, 1, [1]);
        File.WriteAllBytes(Saved("maps/3_cmds.dat"),
            ScheduledCommand.SerializeCmds([map, map])[..^1]);
        File.WriteAllBytes(Saved("maps/8_cmds.dat"),
            ScheduledCommand.SerializeCmds([orphan, orphan, orphan])[..^1]);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        // The map file kept its commands up to tick 20, so everything from tick 20 on is cut in every file.
        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Has.Count.EqualTo(1));
        Assert.That(server.worldData.mapCmds[3], Is.Empty);
        Assert.That(server.worldData.mapCmds[8], Is.Empty);
        Assert.That(server.gameTimer, Is.EqualTo(10));
        Assert.That(logs, Does.Contain("Saved/maps/3_cmds.dat is truncated: kept 1 of 2 commands. The original is kept as 3_cmds.dat.bad."));
        Assert.That(logs, Does.Contain("Saved/maps/8_cmds.dat is truncated: kept 2 of 3 commands. The original is kept as 8_cmds.dat.bad."));
        Assert.That(File.Exists(Saved("maps/3_cmds.dat.bad")), Is.True);
        Assert.That(File.Exists(Saved("maps/8_cmds.dat.bad")), Is.True);
    }

    [Test]
    public void LoadInto_IntactFiles_LeaveNoBadFileAndNoError_AndRepairedFileLoadsCleanly()
    {
        WriteSaved(Cmds(100, 200), 300);
        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);
        Assert.That(File.Exists(Saved("world_cmds.dat.bad")), Is.False);
        Assert.That(logs.Any(l => l.Contains("truncated")), Is.False);
        Assert.That(server.gameTimer, Is.EqualTo(300));
        Assert.That(logs.Any(l => l.Contains("Resuming")), Is.False);

        File.WriteAllBytes(Saved("world_cmds.dat"), Cmds(100, 200)[..^3]);
        var repairing = TestServers.Standalone(tempDir);
        repairing.persistence!.LoadInto(repairing);
        logs.Clear();
        var again = TestServers.Standalone(tempDir);
        again.persistence!.LoadInto(again);
        Assert.That(logs.Any(l => l.Contains("truncated")), Is.False);
        Assert.That(again.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(logs.Any(l => l.Contains("cut every")), Is.False);
    }

    [Test]
    public void LoadInto_ExistingBadFile_IsKeptAsTheFirstEvidence()
    {
        var truncated = Cmds(100, 200)[..^3];
        WriteSaved(truncated, 300);
        File.WriteAllBytes(Saved("world_cmds.dat.bad"), [0xAA]);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(File.ReadAllBytes(Saved("world_cmds.dat.bad")), Is.EqualTo(new byte[] { 0xAA }));
        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(ScheduledCommand.DeserializeCmds(File.ReadAllBytes(Saved("world_cmds.dat"))), Is.Empty);
        Assert.That(logs, Does.Contain(
            "Saved/world_cmds.dat.bad already holds a copy from an earlier repair and is not replaced."));
    }

    [Test]
    public void LoadInto_TornCutWithAnExistingBadFile_KeepsIt()
    {
        WriteSaved(Cmds(100, 400), 300);
        File.WriteAllBytes(Saved("world_cmds.dat.bad"), [0xAA]);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(File.ReadAllBytes(Saved("world_cmds.dat.bad")), Is.EqualTo(new byte[] { 0xAA }));
        Assert.That(Ticks(server.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
    }

    [Test]
    public void LoadInto_MapCommandPastSavedTick_IsCutAndKeepsTheClock()
    {
        WriteSaved(Cmds(100), 300);
        File.WriteAllBytes(Saved("maps/3.dat"), [3]);
        File.WriteAllBytes(Saved("maps/3_cmds.dat"), ScheduledCommand.SerializeCmds(
            [new ScheduledCommand(CommandType.Designator, 450, 0, 3, 1, [1])]));

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(server.gameTimer, Is.EqualTo(300));
        Assert.That(server.worldData.mapCmds[3], Is.Empty);
        Assert.That(server.worldData.standaloneMapSnapshots[3].tick, Is.EqualTo(300));
    }

    // Group 2: damage the reader must detect.

    private static byte[] CmdsFor(int mapId, CommandType type, params int[] ticks) => ScheduledCommand.SerializeCmds(
        ticks.Select(t => new ScheduledCommand(type, t, 0, mapId, 1, [1])).ToList());

    [Test]
    public void LoadInto_CommandWithTickBeforeThePreviousOne_StopsThere()
    {
        WriteSaved(Cmds(100, 300, 200, 400), 500);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Has.Count.EqualTo(1));
        Assert.That(logs, Does.Contain(
            "Saved/world_cmds.dat is truncated: kept 2 of 4 commands. The original is kept as world_cmds.dat.bad."));
    }

    [Test]
    public void LoadInto_CommandOfAnotherMap_StopsThereAndEmptiesEveryFile()
    {
        var worldFile = ScheduledCommand.SerializeCmds([
            new ScheduledCommand(CommandType.Sync, 100, 0, ScheduledCommand.Global, 1, [1]),
            new ScheduledCommand(CommandType.Designator, 110, 0, 3, 1, [1])]);
        WriteSaved(worldFile, 500);
        File.WriteAllBytes(Saved("maps/3.dat"), [3]);
        File.WriteAllBytes(Saved("maps/3_cmds.dat"), CmdsFor(5, CommandType.Designator, 120));

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(server.worldData.mapCmds[3], Is.Empty);
        Assert.That(logs, Does.Contain(
            "Saved/world_cmds.dat is truncated: kept 1 of 2 commands. The original is kept as world_cmds.dat.bad."));
        Assert.That(logs, Does.Contain(
            "Saved/maps/3_cmds.dat is truncated: kept 0 of 1 commands. The original is kept as 3_cmds.dat.bad."));
    }

    [Test]
    public void LoadInto_BytesAfterTheLastCommand_AreSetAside()
    {
        WriteSaved(Concat(Cmds(100, 200), [9, 9]), 300);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Has.Count.EqualTo(1));
        Assert.That(File.Exists(Saved("world_cmds.dat.bad")), Is.True);
        Assert.That(File.ReadAllBytes(Saved("world_cmds.dat")), Is.EqualTo(Cmds(100)));
    }

    [Test]
    public void LoadInto_CommandDataLengthBeyondItsFrame_DoesNotAllocateByIt()
    {
        var good = ScheduledCommand.Serialize(new ScheduledCommand(CommandType.Sync, 100, 0, ScheduledCommand.Global, 1, [1]));
        var forged = (byte[])good.Clone();
        BitConverter.GetBytes(0x40000000).CopyTo(forged, forged.Length - 5); // the data length, just before the one data byte
        WriteSaved(Concat(BitConverter.GetBytes(1), BitConverter.GetBytes(forged.Length), forged), 300);

        var server = TestServers.Standalone(tempDir);
        var before = GC.GetAllocatedBytesForCurrentThread();
        server.persistence!.LoadInto(server);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(allocated, Is.LessThan(5_000_000));
        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
    }

    [Test]
    public void LoadInto_BadBadFileCopyFails_LeavesTheOriginalUntouched()
    {
        var truncated = Cmds(100, 200)[..^3];
        WriteSaved(truncated, 300);
        Directory.CreateDirectory(Saved("world_cmds.dat.bad")); // a directory in the way, so the copy cannot be written

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(File.ReadAllBytes(Saved("world_cmds.dat")), Is.EqualTo(truncated));
        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(logs.Any(l => l.Contains("is truncated")), Is.False);
        Assert.That(logs.Any(l => l.Contains("could not be kept as world_cmds.dat.bad")), Is.True);
    }

    [Test]
    public void WriteCommandLog_DeletesCommandFilesOfMapsNoLongerInTheLog()
    {
        var server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1];
        server.worldData.mapData[7] = [7];
        server.worldData.mapCmds[7] = [Cmd(CommandType.Designator, 10, 7)];
        server.worldData.mapCmds[9] = [Cmd(CommandType.Designator, 11, 9)];
        server.persistence!.WriteJoinPoint(server.worldData, 20);
        server.persistence.WriteCommandLog(server.worldData, 20);
        Assert.That(File.Exists(Path.Combine(tempDir, "Saved", "maps", "9_cmds.dat")), Is.True);

        server.worldData.mapCmds.Remove(9);
        server.worldData.mapCmds[7] = [];
        server.persistence.WriteCommandLog(server.worldData, 30);

        Assert.That(File.Exists(Path.Combine(tempDir, "Saved", "maps", "9_cmds.dat")), Is.False);
        var reloaded = TestServers.Standalone(tempDir);
        reloaded.persistence!.LoadInto(reloaded);
        Assert.That(reloaded.worldData.mapCmds.ContainsKey(9), Is.False);
        Assert.That(reloaded.worldData.mapCmds[7], Is.Empty);
    }

    [Test]
    public void WriteCommandLog_BeforeAnyJoinPoint_LeavesNoValidState()
    {
        var server = TestServers.Standalone(tempDir);
        server.worldData.mapCmds[ScheduledCommand.Global] = [Cmd(CommandType.Sync, 10, ScheduledCommand.Global)];
        server.persistence!.WriteCommandLog(server.worldData, 10);

        Assert.That(server.persistence.HasValidState(), Is.False);
        var reloaded = TestServers.Standalone(tempDir);
        Assert.That(reloaded.persistence!.LoadInto(reloaded), Is.Null);
        Assert.That(reloaded.worldData.savedGame, Is.Null);
        Assert.That(reloaded.worldData.mapCmds, Is.Empty);
        Assert.That(reloaded.gameTimer, Is.EqualTo(0));
    }

    // Group 1: the cut rule.

    private static List<int> Ticks(List<byte[]> cmds) =>
        cmds.Select(c => ScheduledCommand.Deserialize(new ByteReader(c)).ticks).ToList();

    private void WriteMap(int mapId, byte[] cmdsFile)
    {
        File.WriteAllBytes(Saved($"maps/{mapId}.dat"), [(byte)mapId]);
        File.WriteAllBytes(Saved($"maps/{mapId}_cmds.dat"), cmdsFile);
    }

    private static byte[] MapCmds(int mapId, params int[] ticks) => CmdsFor(mapId, CommandType.Designator, ticks);

    [Test]
    public void LoadInto_DamagedWorldFile_CutsIntactMapFileAndKeepsOriginals()
    {
        var worldOriginal = Cmds(100, 200, 300)[..^3];
        WriteSaved(worldOriginal, 400);
        var mapOriginal = MapCmds(3, 50, 150, 250, 350);
        WriteMap(3, mapOriginal);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(Ticks(server.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
        Assert.That(Ticks(server.worldData.mapCmds[3]), Is.EqualTo(new[] { 50, 150 }));
        Assert.That(server.gameTimer, Is.EqualTo(150));
        Assert.That(BitConverter.ToInt32(File.ReadAllBytes(Saved("state.bin"))), Is.EqualTo(150));
        Assert.That(File.ReadAllBytes(Saved("world_cmds.dat.bad")), Is.EqualTo(worldOriginal));
        Assert.That(File.ReadAllBytes(Saved("maps/3_cmds.dat.bad")), Is.EqualTo(mapOriginal));
        Assert.That(Ticks(ScheduledCommand.DeserializeCmds(File.ReadAllBytes(Saved("maps/3_cmds.dat")))
            .Select(ScheduledCommand.Serialize).ToList()), Is.EqualTo(new[] { 50, 150 }));
        Assert.That(logs, Does.Contain(
            "Saved/: cut every command file to before tick 200 because world_cmds.dat is damaged. Dropped 3 more commands."));
    }

    [Test]
    public void LoadInto_DamagedMapFile_CutsIntactWorldFile()
    {
        WriteSaved(Cmds(100, 200, 300), 400);
        WriteMap(3, MapCmds(3, 120, 220)[..^2]);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(Ticks(server.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
        Assert.That(server.worldData.mapCmds[3], Is.Empty);
        Assert.That(server.gameTimer, Is.EqualTo(100));
        Assert.That(File.ReadAllBytes(Saved("world_cmds.dat.bad")), Is.EqualTo(Cmds(100, 200, 300)));
        Assert.That(logs, Does.Contain(
            "Saved/: cut every command file to before tick 120 because maps/3_cmds.dat is damaged. Dropped 3 more commands."));
    }

    [Test]
    public void LoadInto_DamagedFileThatKeptNothing_EmptiesEveryFile()
    {
        WriteSaved(Cmds(100, 200), 400);
        WriteMap(3, MapCmds(3, 120));
        File.WriteAllBytes(Saved("maps/8_cmds.dat"), BitConverter.GetBytes(2)); // an orphan whose commands are gone

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(server.worldData.mapCmds[3], Is.Empty);
        Assert.That(server.worldData.mapCmds[8], Is.Empty);
        Assert.That(server.gameTimer, Is.EqualTo(400));
        Assert.That(logs, Does.Contain(
            "Saved/: cut every command file to empty because maps/8_cmds.dat is damaged. Dropped 3 more commands."));
    }

    [Test]
    public void LoadInto_CommandAtTheCutTickInAnotherFile_IsDropped()
    {
        WriteSaved(Cmds(200, 300)[..^3], 400); // keeps the command at tick 200
        WriteMap(3, MapCmds(3, 150, 200, 250));

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Is.Empty);
        Assert.That(Ticks(server.worldData.mapCmds[3]), Is.EqualTo(new[] { 150 }));
    }

    [Test]
    public void LoadInto_TornSave_DropsEverythingAfterTheSavedTickAndDoesNotRaiseTheClock()
    {
        WriteSaved(Cmds(100, 200, 350), 250); // the world file is newer than state.bin
        WriteMap(3, MapCmds(3, 100, 240)); // the map file is older

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(Ticks(server.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100, 200 }));
        Assert.That(Ticks(server.worldData.mapCmds[3]), Is.EqualTo(new[] { 100, 240 }));
        Assert.That(server.gameTimer, Is.EqualTo(250));
        Assert.That(logs, Does.Contain(
            "Saved/ holds commands after the saved tick 250, up to tick 350: an interrupted save. Dropped 1 commands at or after tick 250."));
        Assert.That(logs.Any(l => l.Contains("cut every")), Is.False);
        Assert.That(File.Exists(Saved("maps/3_cmds.dat.bad")), Is.False); // unchanged files are not rewritten
        Assert.That(File.Exists(Saved("world_cmds.dat.bad")), Is.True);
    }

    [Test]
    public void LoadInto_CompleteSave_DropsNothingAndLogsNeitherLine()
    {
        WriteSaved(Cmds(100, 300), 300);
        WriteMap(3, MapCmds(3, 100, 250));

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Has.Count.EqualTo(2));
        Assert.That(server.worldData.mapCmds[3], Has.Count.EqualTo(2));
        Assert.That(server.gameTimer, Is.EqualTo(300));
        Assert.That(logs.Any(l => l.Contains("cut every") || l.Contains("interrupted save") || l.Contains("truncated")), Is.False);
        Assert.That(Directory.GetFiles(Path.Combine(tempDir, "Saved"), "*.bad", SearchOption.AllDirectories), Is.Empty);
    }

    [Test]
    public void LoadInto_SecondLoadAfterACut_IsCleanAndLogsNothing()
    {
        WriteSaved(Cmds(100, 200, 300)[..^3], 400);
        WriteMap(3, MapCmds(3, 50, 150, 250, 350));
        var first = TestServers.Standalone(tempDir);
        first.persistence!.LoadInto(first);
        logs.Clear();

        var second = TestServers.Standalone(tempDir);
        second.persistence!.LoadInto(second);

        Assert.That(logs.Any(l => l.Contains("cut every") || l.Contains("interrupted save") || l.Contains("truncated")), Is.False);
        Assert.That(second.gameTimer, Is.EqualTo(first.gameTimer));
        Assert.That(Ticks(second.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(Ticks(first.worldData.mapCmds[ScheduledCommand.Global])));
        Assert.That(Ticks(second.worldData.mapCmds[3]), Is.EqualTo(Ticks(first.worldData.mapCmds[3])));
    }

    [Test]
    public void LoadInto_OnDiskShapeOfTheJoinPointOnlyVersion_LoadsUnchanged()
    {
        // Join point files only: state.bin at the join point's tick, commands at or before it, no .bad files.
        var server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1];
        server.worldData.mapData[7] = [7];
        server.worldData.mapCmds[ScheduledCommand.Global] = [Cmd(CommandType.Sync, 90, ScheduledCommand.Global), Cmd(CommandType.Sync, 100, ScheduledCommand.Global)];
        server.worldData.mapCmds[7] = [Cmd(CommandType.Designator, 100, 7)];
        server.persistence!.WriteJoinPoint(server.worldData, 100);

        var reloaded = TestServers.Standalone(tempDir);
        reloaded.persistence!.LoadInto(reloaded);

        Assert.That(Ticks(reloaded.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 90, 100 }));
        Assert.That(Ticks(reloaded.worldData.mapCmds[7]), Is.EqualTo(new[] { 100 }));
        Assert.That(reloaded.gameTimer, Is.EqualTo(100));
        Assert.That(logs.Any(l => l.Contains("cut every") || l.Contains("interrupted save")), Is.False);
    }

    private string ZipWith(Action<ZipArchive> fill)
    {
        var zipPath = Path.Combine(tempDir, $"seed-{Guid.NewGuid():N}.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            fill(zip);
        return zipPath;
    }

    private static void AddEntry(ZipArchive zip, string name, byte[] data)
    {
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(data, 0, data.Length);
    }

    [Test]
    public void SeedFromSaveZip_CommandsAfterTheLastSectionTick_SeedsStateAtTheNewestCommand()
    {
        var zipPath = ZipWith(zip =>
        {
            AddEntry(zip, "info", ReplayInfo.Write(new ReplayInfo { sections = [new(100, 100)] }));
            AddEntry(zip, "world/000_save", [1, 2]);
            AddEntry(zip, "world/000_cmds", ScheduledCommand.SerializeCmds(
                [new ScheduledCommand(CommandType.Sync, 150, 0, ScheduledCommand.Global, 1, [1])]));
            AddEntry(zip, "maps/000_3_save", [3]);
            AddEntry(zip, "maps/000_3_cmds", ScheduledCommand.SerializeCmds(
                [new ScheduledCommand(CommandType.Designator, 160, 0, 3, 1, [1])]));
        });
        var seeding = new StandalonePersistence(tempDir);
        seeding.SeedFromSaveZip(zipPath);
        Assert.That(BitConverter.ToInt32(File.ReadAllBytes(Saved("state.bin"))), Is.EqualTo(160));
        logs.Clear();

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(server.gameTimer, Is.EqualTo(160));
        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Has.Count.EqualTo(1));
        Assert.That(server.worldData.mapCmds[3], Has.Count.EqualTo(1));
        Assert.That(logs.Any(l => l.Contains("cut every") || l.Contains("interrupted save") || l.Contains("truncated")), Is.False);
    }

    [Test]
    public void SeedFromSaveZip_WithoutInfo_SeedsStateAtTheNewestCommand()
    {
        var zipPath = ZipWith(zip =>
        {
            AddEntry(zip, "world/000_save", [1, 2]);
            AddEntry(zip, "world/000_cmds", ScheduledCommand.SerializeCmds(
                [new ScheduledCommand(CommandType.Sync, 150, 0, ScheduledCommand.Global, 1, [1])]));
        });
        new StandalonePersistence(tempDir).SeedFromSaveZip(zipPath);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(server.gameTimer, Is.EqualTo(150));
        Assert.That(server.worldData.mapCmds[ScheduledCommand.Global], Has.Count.EqualTo(1));
    }

    [Test]
    public void LoadInto_RepairInterruptedBeforeTheDamagedFileWasRewritten_IsRecomputedByTheNextLoad()
    {
        var worldOriginal = Cmds(100, 200, 300)[..^3];
        WriteSaved(worldOriginal, 400);
        WriteMap(3, MapCmds(3, 50, 150, 250, 350));
        Directory.CreateDirectory(Saved("world_cmds.dat.tmp")); // the damaged file's rewrite cannot happen

        var first = TestServers.Standalone(tempDir);
        first.persistence!.LoadInto(first);

        // The load goes on with the cut log in memory ...
        Assert.That(Ticks(first.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
        Assert.That(Ticks(first.worldData.mapCmds[3]), Is.EqualTo(new[] { 50, 150 }));
        Assert.That(first.gameTimer, Is.EqualTo(150));
        Assert.That(logs.Any(l => l.StartsWith("Failed to rewrite Saved/ after the cut")), Is.True);
        // ... the undamaged file was rewritten, the damaged one and state.bin were not.
        Assert.That(File.ReadAllBytes(Saved("world_cmds.dat")), Is.EqualTo(worldOriginal));
        Assert.That(BitConverter.ToInt32(File.ReadAllBytes(Saved("state.bin"))), Is.EqualTo(400));
        Assert.That(Ticks(ScheduledCommand.DeserializeCmds(File.ReadAllBytes(Saved("maps/3_cmds.dat")))
            .Select(ScheduledCommand.Serialize).ToList()), Is.EqualTo(new[] { 50, 150 }));

        Directory.Delete(Saved("world_cmds.dat.tmp"));
        logs.Clear();
        var second = TestServers.Standalone(tempDir);
        second.persistence!.LoadInto(second);

        Assert.That(Ticks(second.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
        Assert.That(Ticks(second.worldData.mapCmds[3]), Is.EqualTo(new[] { 50, 150 }));
        Assert.That(second.gameTimer, Is.EqualTo(150));
        Assert.That(logs, Does.Contain(
            "Saved/: cut every command file to before tick 200 because world_cmds.dat is damaged. Dropped 1 more commands."));
        Assert.That(ScheduledCommand.DeserializeCmds(File.ReadAllBytes(Saved("world_cmds.dat"))), Has.Count.EqualTo(1));
        Assert.That(BitConverter.ToInt32(File.ReadAllBytes(Saved("state.bin"))), Is.EqualTo(150));

        logs.Clear();
        var third = TestServers.Standalone(tempDir);
        third.persistence!.LoadInto(third);
        Assert.That(logs.Any(l => l.Contains("cut every") || l.Contains("truncated") || l.Contains("interrupted")), Is.False);
        Assert.That(third.gameTimer, Is.EqualTo(150));
    }

    [Test]
    public void LoadInto_WhenAFileCannotBeRewritten_StillReturnsTheCutLog()
    {
        WriteSaved(Cmds(100, 350), 300);
        Directory.CreateDirectory(Saved("world_cmds.dat.tmp"));

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(Ticks(server.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
        Assert.That(server.gameTimer, Is.EqualTo(300));
        Assert.That(logs.Any(l => l.StartsWith("Failed to rewrite Saved/ after the cut")), Is.True);
    }

    [Test]
    public void LoadInto_MissingStateBin_KeepsEveryCommandAndResumesAtTheNewestOne()
    {
        var server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1];
        server.worldData.mapData[7] = [7];
        server.worldData.mapCmds[ScheduledCommand.Global] = [Cmd(CommandType.Sync, 100, ScheduledCommand.Global)];
        server.worldData.mapCmds[7] = [];
        server.persistence!.WriteJoinPoint(server.worldData, 100);
        server.worldData.mapCmds[ScheduledCommand.Global].Add(Cmd(CommandType.Sync, 150, ScheduledCommand.Global));
        server.worldData.mapCmds[7].Add(Cmd(CommandType.Designator, 170, 7));
        server.persistence.WriteCommandLog(server.worldData, 200);
        File.Delete(Saved("state.bin"));

        var reloaded = TestServers.Standalone(tempDir);
        reloaded.persistence!.LoadInto(reloaded);

        Assert.That(Ticks(reloaded.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100, 150 }));
        Assert.That(Ticks(reloaded.worldData.mapCmds[7]), Is.EqualTo(new[] { 170 }));
        Assert.That(reloaded.gameTimer, Is.EqualTo(170));
        Assert.That(BitConverter.ToInt32(File.ReadAllBytes(Saved("state.bin"))), Is.EqualTo(170));
        Assert.That(logs, Does.Contain("Saved/state.bin is missing or unreadable. Skipped the interrupted-save check and resuming at tick 170."));
        Assert.That(logs.Any(l => l.Contains("interrupted save") || l.Contains("cut every")), Is.False);
    }

    [Test]
    public void LoadInto_ShortStateBin_BehavesLikeAMissingOne()
    {
        WriteSaved(Cmds(100, 350), 300);
        File.WriteAllBytes(Saved("state.bin"), [1, 2]);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(Ticks(server.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100, 350 }));
        Assert.That(server.gameTimer, Is.EqualTo(350));
        Assert.That(BitConverter.ToInt32(File.ReadAllBytes(Saved("state.bin"))), Is.EqualTo(350));
        Assert.That(logs, Does.Contain("Saved/state.bin is missing or unreadable. Skipped the interrupted-save check and resuming at tick 350."));
    }

    [Test]
    public void LoadInto_MissingStateBin_StillAppliesTheDamageCut()
    {
        WriteSaved(Cmds(100, 200, 300)[..^3], 400);
        WriteMap(3, MapCmds(3, 50, 150, 250));
        File.Delete(Saved("state.bin"));

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(Ticks(server.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
        Assert.That(Ticks(server.worldData.mapCmds[3]), Is.EqualTo(new[] { 50, 150 }));
        Assert.That(server.gameTimer, Is.EqualTo(150));
        Assert.That(logs.Any(l => l.Contains("interrupted save")), Is.False);
        Assert.That(logs.Any(l => l.Contains("cut every command file")), Is.True);
    }

    [Test]
    public void LoadInto_TornSave_AlsoDropsCommandsStampedAtTheSavedTick()
    {
        WriteSaved(Cmds(100, 250, 300), 250);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(Ticks(server.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
        Assert.That(server.gameTimer, Is.EqualTo(250));
        Assert.That(logs, Does.Contain(
            "Saved/ holds commands after the saved tick 250, up to tick 300: an interrupted save. Dropped 2 commands at or after tick 250."));
    }

    [Test]
    public void LoadInto_CommandsStampedAtTheSavedTickOnly_AreKept()
    {
        WriteSaved(Cmds(100, 250), 250);
        WriteMap(3, MapCmds(3, 250));

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(Ticks(server.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100, 250 }));
        Assert.That(Ticks(server.worldData.mapCmds[3]), Is.EqualTo(new[] { 250 }));
        Assert.That(logs.Any(l => l.Contains("interrupted save")), Is.False);
    }

    [Test]
    public void LoadInto_BothCutsInOneLoad()
    {
        WriteSaved(Cmds(100, 300, 400)[..^3], 250); // keeps 100 and 300
        WriteMap(3, MapCmds(3, 50, 270, 320));

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(Ticks(server.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
        Assert.That(Ticks(server.worldData.mapCmds[3]), Is.EqualTo(new[] { 50 }));
        Assert.That(server.gameTimer, Is.EqualTo(100));
        Assert.That(BitConverter.ToInt32(File.ReadAllBytes(Saved("state.bin"))), Is.EqualTo(100));
        Assert.That(logs, Does.Contain(
            "Saved/: cut every command file to before tick 300 because world_cmds.dat is damaged. Dropped 2 more commands."));
        Assert.That(logs, Does.Contain(
            "Saved/ holds commands after the saved tick 250, up to tick 270: an interrupted save. Dropped 1 commands at or after tick 250."));

        logs.Clear();
        var again = TestServers.Standalone(tempDir);
        again.persistence!.LoadInto(again);
        Assert.That(logs.Any(l => l.Contains("cut every") || l.Contains("interrupted") || l.Contains("truncated")), Is.False);
        Assert.That(again.gameTimer, Is.EqualTo(100));
    }

    [Test]
    public void SeedFromSaveZip_IgnoresCommandsTheLoaderWouldNotAccept()
    {
        var zipPath = ZipWith(zip =>
        {
            AddEntry(zip, "info", ReplayInfo.Write(new ReplayInfo { sections = [new(100, 100)] }));
            AddEntry(zip, "world/000_save", [1, 2]);
            AddEntry(zip, "world/000_cmds", ScheduledCommand.SerializeCmds([
                new ScheduledCommand(CommandType.Sync, 150, 0, ScheduledCommand.Global, 1, [1]),
                new ScheduledCommand(CommandType.Designator, 2_000_000_000, 0, 3, 1, [1]), // wrong map for the world file
                new ScheduledCommand(CommandType.Sync, 140, 0, ScheduledCommand.Global, 1, [1])]));
        });
        new StandalonePersistence(tempDir).SeedFromSaveZip(zipPath);

        Assert.That(BitConverter.ToInt32(File.ReadAllBytes(Saved("state.bin"))), Is.EqualTo(150));
    }

    [TestCase(0, "a command's tick is lower than the previous one's")]
    [TestCase(1, "a command belongs to map 3 in the file of map -1")]
    [TestCase(2, "2 bytes follow the last command")]
    [TestCase(3, "a command's data length is beyond its frame")]
    [TestCase(4, "a command does not parse")]
    [TestCase(5, "the file ends inside a command")]
    public void LoadInto_DamagedFile_LogsItsReason(int scenario, string reason)
    {
        byte[] file;
        switch (scenario)
        {
            case 0: file = Cmds(200, 100); break;
            case 1:
                file = ScheduledCommand.SerializeCmds([new ScheduledCommand(CommandType.Designator, 100, 0, 3, 1, [1])]);
                break;
            case 2: file = Concat(Cmds(100), [9, 9]); break;
            case 3:
                var good = ScheduledCommand.Serialize(new ScheduledCommand(CommandType.Sync, 100, 0, ScheduledCommand.Global, 1, [1]));
                BitConverter.GetBytes(0x40000000).CopyTo(good, good.Length - 5);
                file = Concat(BitConverter.GetBytes(1), BitConverter.GetBytes(good.Length), good);
                break;
            case 4: file = Concat(BitConverter.GetBytes(1), BitConverter.GetBytes(2), [1, 2]); break;
            default: file = Cmds(100, 200)[..^3]; break;
        }

        WriteSaved(file, 300);
        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(logs, Does.Contain($"Saved/world_cmds.dat: {reason}."));
        Assert.That(logs.Any(l => l.StartsWith("Saved/world_cmds.dat is truncated")), Is.True);
    }

    // The pending cut in Saved/cut.bin.

    private List<int> DiskTicks(string name) =>
        ScheduledCommand.DeserializeCmds(File.ReadAllBytes(Saved(name))).Select(c => c.ticks).ToList();

    private int DiskTick() => BitConverter.ToInt32(File.ReadAllBytes(Saved("state.bin")));

    private void AssertCleanReload(int tick)
    {
        logs.Clear();
        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);
        Assert.That(logs.Any(l => l.Contains("cut every") || l.Contains("cut.bin") || l.Contains("truncated") || l.Contains("interrupted")), Is.False);
        Assert.That(server.gameTimer, Is.EqualTo(tick));
    }

    [Test]
    public void LoadInto_TwoDamagedFiles_RepairInterruptedAfterTheFileThatSetTheCut_NextLoadReachesTheSameCut()
    {
        WriteSaved(Cmds(100, 250, 300, 350)[..^3], 400); // keeps 100, 250 and 300
        WriteMap(3, MapCmds(3, 50, 200, 220)[..^3]); // keeps 50 and 200: this file sets the cut, and is rewritten first
        Directory.CreateDirectory(Saved("world_cmds.dat.tmp")); // the second damaged file cannot be rewritten

        var first = TestServers.Standalone(tempDir);
        first.persistence!.LoadInto(first);

        Assert.That(Ticks(first.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
        Assert.That(Ticks(first.worldData.mapCmds[3]), Is.EqualTo(new[] { 50 }));
        Assert.That(first.gameTimer, Is.EqualTo(100));
        Assert.That(DiskTicks("maps/3_cmds.dat"), Is.EqualTo(new[] { 50 })); // the file that set the cut is well formed now
        Assert.That(File.Exists(Saved("cut.bin")), Is.True);

        Directory.Delete(Saved("world_cmds.dat.tmp"));
        logs.Clear();
        var second = TestServers.Standalone(tempDir);
        second.persistence!.LoadInto(second);

        Assert.That(Ticks(second.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
        Assert.That(Ticks(second.worldData.mapCmds[3]), Is.EqualTo(new[] { 50 }));
        Assert.That(second.gameTimer, Is.EqualTo(100));
        Assert.That(logs, Does.Contain(
            "Saved/cut.bin: an earlier start did not finish its repair. Cut every command file to before tick 200 and resuming at tick 100. Dropped 1 more commands."));
        Assert.That(DiskTicks("world_cmds.dat"), Is.EqualTo(new[] { 100 }));
        Assert.That(DiskTick(), Is.EqualTo(100));
        Assert.That(File.Exists(Saved("cut.bin")), Is.False);

        AssertCleanReload(100);
    }

    [Test]
    public void LoadInto_DamageAndTornCut_RepairInterruptedAfterTheEvidenceFile_NextLoadReachesTheSameCut()
    {
        WriteSaved(Cmds(100, 250, 270), 250); // undamaged, holds the only command after the saved tick
        WriteMap(3, MapCmds(3, 50, 250, 300, 400)[..^3]); // damaged, keeps 50, 250 and 300
        Directory.CreateDirectory(Saved("maps/3_cmds.dat.tmp"));

        var first = TestServers.Standalone(tempDir);
        first.persistence!.LoadInto(first);

        Assert.That(Ticks(first.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
        Assert.That(Ticks(first.worldData.mapCmds[3]), Is.EqualTo(new[] { 50 }));
        Assert.That(first.gameTimer, Is.EqualTo(100));
        Assert.That(DiskTicks("world_cmds.dat"), Is.EqualTo(new[] { 100 })); // the evidence is gone from disk

        Directory.Delete(Saved("maps/3_cmds.dat.tmp"));
        logs.Clear();
        var second = TestServers.Standalone(tempDir);
        second.persistence!.LoadInto(second);

        Assert.That(Ticks(second.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
        Assert.That(Ticks(second.worldData.mapCmds[3]), Is.EqualTo(new[] { 50 }));
        Assert.That(second.gameTimer, Is.EqualTo(100));
        Assert.That(DiskTicks("maps/3_cmds.dat"), Is.EqualTo(new[] { 50 }));
        Assert.That(DiskTick(), Is.EqualTo(100));
        Assert.That(File.Exists(Saved("cut.bin")), Is.False);

        AssertCleanReload(100);
    }

    [Test]
    public void LoadInto_TornCut_RepairInterruptedBetweenTwoMaps_NextLoadReachesTheSameCut()
    {
        WriteSaved(Cmds(100), 250);
        WriteMap(3, MapCmds(3, 50, 250, 270)); // holds the only command after the saved tick
        // A map created after the join point has no save, so its file is read (and rewritten) after map 3's.
        File.WriteAllBytes(Saved("maps/5_cmds.dat"), MapCmds(5, 60, 250));
        Directory.CreateDirectory(Saved("maps/5_cmds.dat.tmp"));

        var first = TestServers.Standalone(tempDir);
        first.persistence!.LoadInto(first);

        Assert.That(Ticks(first.worldData.mapCmds[3]), Is.EqualTo(new[] { 50 }));
        Assert.That(Ticks(first.worldData.mapCmds[5]), Is.EqualTo(new[] { 60 }));
        Assert.That(first.gameTimer, Is.EqualTo(250));
        Assert.That(DiskTicks("maps/3_cmds.dat"), Is.EqualTo(new[] { 50 }));

        Directory.Delete(Saved("maps/5_cmds.dat.tmp"));
        var second = TestServers.Standalone(tempDir);
        second.persistence!.LoadInto(second);

        Assert.That(Ticks(second.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100 }));
        Assert.That(Ticks(second.worldData.mapCmds[3]), Is.EqualTo(new[] { 50 }));
        Assert.That(Ticks(second.worldData.mapCmds[5]), Is.EqualTo(new[] { 60 }));
        Assert.That(second.gameTimer, Is.EqualTo(250));
        Assert.That(DiskTicks("maps/5_cmds.dat"), Is.EqualTo(new[] { 60 }));
        Assert.That(File.Exists(Saved("cut.bin")), Is.False);

        AssertCleanReload(250);
    }

    [Test]
    public void LoadInto_RepairInterruptedBeforeStateBin_NextLoadResumesAtTheSameTick()
    {
        WriteSaved(Cmds(100, 200, 300)[..^3], 400);
        WriteMap(3, MapCmds(3, 50, 150, 250, 350));
        Directory.CreateDirectory(Saved("state.bin.tmp")); // every command file is rewritten, state.bin is not

        var first = TestServers.Standalone(tempDir);
        first.persistence!.LoadInto(first);

        Assert.That(first.gameTimer, Is.EqualTo(150));
        Assert.That(DiskTicks("world_cmds.dat"), Is.EqualTo(new[] { 100 }));
        Assert.That(DiskTicks("maps/3_cmds.dat"), Is.EqualTo(new[] { 50, 150 }));
        Assert.That(DiskTick(), Is.EqualTo(400));

        Directory.Delete(Saved("state.bin.tmp"));
        var second = TestServers.Standalone(tempDir);
        second.persistence!.LoadInto(second);

        Assert.That(second.gameTimer, Is.EqualTo(150));
        Assert.That(DiskTick(), Is.EqualTo(150));
        Assert.That(File.Exists(Saved("cut.bin")), Is.False);

        AssertCleanReload(150);
    }

    [Test]
    public void LoadInto_UnreadableCutFile_IsIgnoredAndRemoved()
    {
        WriteSaved(Cmds(100, 200), 300);
        File.WriteAllBytes(Saved("cut.bin"), [1, 2, 3]);

        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);

        Assert.That(Ticks(server.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100, 200 }));
        Assert.That(server.gameTimer, Is.EqualTo(300));
        Assert.That(logs, Does.Contain("Saved/cut.bin is unreadable and is ignored."));
        Assert.That(File.Exists(Saved("cut.bin")), Is.False);
    }

    private MultiplayerServer LoadWithAPendingCut()
    {
        WriteSaved(Cmds(100, 200, 300)[..^3], 400);
        WriteMap(3, MapCmds(3, 50, 150, 250, 350));
        Directory.CreateDirectory(Saved("state.bin.tmp"));
        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);
        Directory.Delete(Saved("state.bin.tmp"));
        Assert.That(File.Exists(Saved("cut.bin")), Is.True);

        server.worldData.mapCmds[ScheduledCommand.Global].Add(Cmd(CommandType.Sync, 300, ScheduledCommand.Global));
        server.worldData.mapCmds[3].Add(Cmd(CommandType.Designator, 310, 3));
        return server;
    }

    [Test]
    public void WriteCommandLog_RemovesAPendingCut()
    {
        var server = LoadWithAPendingCut();

        server.persistence!.WriteCommandLog(server.worldData, 320);

        Assert.That(File.Exists(Saved("cut.bin")), Is.False);
        var reloaded = TestServers.Standalone(tempDir);
        reloaded.persistence!.LoadInto(reloaded);
        Assert.That(Ticks(reloaded.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100, 300 }));
        Assert.That(Ticks(reloaded.worldData.mapCmds[3]), Is.EqualTo(new[] { 50, 150, 310 }));
        Assert.That(reloaded.gameTimer, Is.EqualTo(320));
    }

    [Test]
    public void WriteJoinPoint_Complete_LeavesNoMarker()
    {
        var server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1];
        server.worldData.mapData[3] = [3];

        server.persistence!.WriteJoinPoint(server.worldData, 10);

        Assert.That(File.Exists(Saved("joinpoint.incomplete")), Is.False);
        Assert.That(Directory.GetFiles(Saved(""), "*", SearchOption.AllDirectories).Where(f => f.EndsWith(".tmp")), Is.Empty);
    }

    [Test]
    public void LoadInto_WithAJoinPointMarker_RefusesAndLoadsNothing()
    {
        WriteSaved(Cmds(100), 300);
        File.WriteAllBytes(Saved("joinpoint.incomplete"), BitConverter.GetBytes(300));

        var server = TestServers.Standalone(tempDir);
        var e = Assert.Throws<InconsistentSavedException>(() => server.persistence!.LoadInto(server))!;

        Assert.That(e.Message, Does.Contain("Saved/joinpoint.incomplete"));
        Assert.That(server.worldData.savedGame, Is.Null);
        Assert.That(server.worldData.mapCmds, Is.Empty);
    }

    [Test]
    public void WriteJoinPoint_KeepsTheCommandFileOfAMapCreatedDuringTheJoinPoint()
    {
        var server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1];
        server.worldData.mapData[1] = [1];
        server.worldData.mapCmds[ScheduledCommand.Global] = [Cmd(CommandType.Sync, 10, ScheduledCommand.Global)];
        server.worldData.mapCmds[1] = [Cmd(CommandType.Designator, 11, 1)];
        server.worldData.mapCmds[9] = [Cmd(CommandType.Designator, 12, 9)]; // a map the upload does not hold yet

        server.persistence!.WriteJoinPoint(server.worldData, 20);

        var reloaded = TestServers.Standalone(tempDir);
        reloaded.persistence!.LoadInto(reloaded);
        Assert.That(Ticks(reloaded.worldData.mapCmds[9]), Is.EqualTo(new[] { 12 }));
        Assert.That(Ticks(reloaded.worldData.mapCmds[1]), Is.EqualTo(new[] { 11 }));
    }

    [Test]
    public void WriteJoinPoint_DeletesMapSavesAndCommandFilesOfMapsItDoesNotHold()
    {
        WriteSaved(Cmds(100), 300);
        WriteMap(3, MapCmds(3, 50));
        var server = TestServers.Standalone(tempDir);
        server.worldData.savedGame = [1];
        server.worldData.mapData[4] = [4];
        server.worldData.mapCmds[ScheduledCommand.Global] = [];

        server.persistence!.WriteJoinPoint(server.worldData, 400);

        Assert.That(File.Exists(Saved("maps/3.dat")), Is.False);
        Assert.That(File.Exists(Saved("maps/3_cmds.dat")), Is.False);
        Assert.That(File.Exists(Saved("maps/4.dat")), Is.True);
    }

    private string SeedZip() => ZipWith(zip =>
    {
        AddEntry(zip, "info", ReplayInfo.Write(new ReplayInfo { sections = [new(100, 100)] }));
        AddEntry(zip, "world/000_save", [1, 2]);
        AddEntry(zip, "world/000_cmds", ScheduledCommand.SerializeCmds(
            [new ScheduledCommand(CommandType.Sync, 50, 0, ScheduledCommand.Global, 1, [1])]));
        AddEntry(zip, "maps/000_3_save", [3]);
        AddEntry(zip, "maps/000_3_cmds", ScheduledCommand.SerializeCmds(
            [new ScheduledCommand(CommandType.Designator, 60, 0, 3, 1, [1])]));
    });

    [Test]
    public void SeedFromSaveZip_FailingPartway_LeavesNoValidState_AndTheNextSeedSucceeds()
    {
        var zipPath = SeedZip();
        var persistence = new StandalonePersistence(tempDir);
        persistence.EnsureDirectories();
        Directory.CreateDirectory(Saved("maps/3.dat.tmp")); // the map save cannot be written

        Assert.That(() => persistence.SeedFromSaveZip(zipPath), NUnit.Framework.Throws.Exception);
        Assert.That(persistence.HasValidState(), Is.False);

        Directory.Delete(Saved("maps/3.dat.tmp"));
        persistence.SeedFromSaveZip(zipPath);

        Assert.That(persistence.HasValidState(), Is.True);
        var server = TestServers.Standalone(tempDir);
        server.persistence!.LoadInto(server);
        Assert.That(server.worldData.mapData.Keys, Is.EquivalentTo(new[] { 3 }));
        Assert.That(server.worldData.mapCmds[3], Has.Count.EqualTo(1));
    }

    [Test]
    public void SeedFromSaveZip_RemovesFilesLeftInSavedFirst()
    {
        var persistence = new StandalonePersistence(tempDir);
        persistence.EnsureDirectories();
        foreach (var leftover in new[] { "maps/5.dat", "maps/5_cmds.dat", "cut.bin", "world_cmds.dat.bad", "joinpoint.incomplete" })
            File.WriteAllBytes(Saved(leftover), [1]);

        persistence.SeedFromSaveZip(SeedZip());

        Assert.That(File.Exists(Saved("maps/5.dat")), Is.False);
        Assert.That(File.Exists(Saved("maps/5_cmds.dat")), Is.False);
        Assert.That(File.Exists(Saved("cut.bin")), Is.False);
        Assert.That(File.Exists(Saved("world_cmds.dat.bad")), Is.False);
        Assert.That(File.Exists(Saved("joinpoint.incomplete")), Is.False);
        Assert.That(File.Exists(Saved("maps/3.dat")), Is.True);
    }

    [Test]
    public void WriteJoinPoint_RemovesAPendingCut()
    {
        var server = LoadWithAPendingCut();

        server.persistence!.WriteJoinPoint(server.worldData, 320);

        Assert.That(File.Exists(Saved("cut.bin")), Is.False);
        var reloaded = TestServers.Standalone(tempDir);
        reloaded.persistence!.LoadInto(reloaded);
        Assert.That(Ticks(reloaded.worldData.mapCmds[ScheduledCommand.Global]), Is.EqualTo(new[] { 100, 300 }));
        Assert.That(Ticks(reloaded.worldData.mapCmds[3]), Is.EqualTo(new[] { 50, 150, 310 }));
        Assert.That(reloaded.gameTimer, Is.EqualTo(320));
    }
}

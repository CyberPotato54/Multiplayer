using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class GenerationWriteTest
{
    private const long MiB = HistoryLimits.MiB;

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private StandaloneHistory history = null!;
    private List<string> info = null!;
    private List<string> errors = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        errors = [];
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        dir = new TempDataDir();
        server = Worlds.WithHistory(dir.Path);
        history = server.history!;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private string Saved => Path.Combine(dir.Path, "Saved");

    private void SavedFile(string relative, byte[] data)
    {
        var path = Path.Combine(Saved, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
    }

    private static JoinPointMeta Meta => new("dylan", "ok");

    private StoreResult Store() => history.StoreJoinPoint(server.worldData, 100, Meta);

    private long HistoryBytes() => Worlds.Snapshot(Path.Combine(dir.Path, "history")).Values.Sum(b => (long)b.Length);

    [Test]
    public void StoreJoinPoint_ListsEveryFileWithSizeAndHash()
    {
        var r = Store();
        Assert.That(r.Outcome, Is.EqualTo(JoinPointWrite.Kept));
        var m = history.Manifest(r.Id!)!;
        Assert.That(m.Files.Select(f => f.Path), Is.EquivalentTo(new[]
        {
            "world.dat", "session.dat", "world_cmds.dat", "maps/0.dat", "maps/0_cmds.dat", "maps/3.dat",
            "maps/3_cmds.dat", "state.bin", "build.txt"
        }));
        foreach (var f in m.Files)
        {
            var onDisk = File.ReadAllBytes(Path.Combine(history.HistoryDir, r.Id!, f.Path));
            Assert.That(onDisk.LongLength, Is.EqualTo(f.Bytes));
            Assert.That(HistoryText.Sha256Hex(onDisk), Is.EqualTo(f.Sha256));
        }
        Assert.That(m.Bytes, Is.EqualTo(m.Files.Sum(f => f.Bytes)));
    }

    [Test]
    public void StoreJoinPoint_TakesInfoAndFactions_NotBadTmpMarkerOrProbe()
    {
        SavedFile("info.xml", [1]);
        SavedFile("factions.toml", [2]);
        SavedFile("world_cmds.dat.bad", [3]);
        SavedFile("x.tmp", [4]);
        SavedFile("joinpoint.incomplete", [5, 6, 7, 8]);
        SavedFile(".mp-write-check-abc", [9]);
        var m = history.Manifest(Store().Id!)!;
        var paths = m.Files.Select(f => f.Path).ToList();
        Assert.That(paths, Does.Contain("info.xml"));
        Assert.That(paths, Does.Contain("factions.toml"));
        foreach (var bad in new[] { "world_cmds.dat.bad", "x.tmp", "joinpoint.incomplete", ".mp-write-check-abc" })
            Assert.That(paths, Does.Not.Contain(bad));
    }

    [Test]
    public void StoreJoinPoint_LeavesOutLargeForeignAndSurplusFiles_WithH21()
    {
        SavedFile("big.bin", new byte[MiB + 1]);
        SavedFile("a b.txt", [1]);
        for (var i = 0; i <= 64; i++) SavedFile($"other{i:D2}.txt", new byte[10]);
        var r = Store();
        Assert.That(r.Outcome, Is.EqualTo(JoinPointWrite.Kept));
        Assert.That(errors, Does.Contain($"History: left big.bin out of generation {r.Id}: it is over 1 MiB."));
        Assert.That(errors, Does.Contain($"History: left a b.txt out of generation {r.Id}: its path breaks the path rule."));
        Assert.That(errors, Does.Contain($"History: left other64.txt out of generation {r.Id}: 64 other files are already taken."));
        var text = File.ReadAllText(Path.Combine(history.HistoryDir, r.Id!, "generation.toml"));
        Assert.That(GenerationManifest.TryParse(text, r.Id!, out var m, out var reason), Is.True, reason);
        var others = m!.Files.Select(f => f.Path).Where(p => p.StartsWith("other")).ToList();
        Assert.That(others, Has.Count.EqualTo(63)); // the build record is the 64th other file
        Assert.That(others, Does.Contain("other00.txt"));
        Assert.That(others, Does.Contain("other62.txt"));
        Assert.That(others, Does.Not.Contain("other63.txt"));
    }

    [Test]
    public void StoreJoinPoint_UnreadableForeignFile_LeavesItOutWithH21AndKeeps()
    {
        SavedFile("locked.bin", [1, 2, 3]);
        SavedFile("fine.txt", [4]);
        using var hold = new FileStream(Path.Combine(Saved, "locked.bin"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var r = Store();
        Assert.That(r.Outcome, Is.EqualTo(JoinPointWrite.Kept));
        Assert.That(errors, Has.Some.StartsWith($"History: left locked.bin out of generation {r.Id}: it cannot be read: IOException"));
        Assert.That(errors.Count(e => e.Contains("left locked.bin out")), Is.EqualTo(1));
        var paths = history.Manifest(r.Id!)!.Files.Select(f => f.Path).ToList();
        Assert.That(paths, Does.Contain("fine.txt"));
        Assert.That(paths, Does.Not.Contain("locked.bin"));
    }

    // M4b: the generation of a join point names the build that is running, not what Saved/ holds (nothing yet, or an
    // older build's record), because the join point's commands are this build's.
    [Test]
    public void StoreJoinPoint_TakesTheRunningBuildsRecord_WhateverSavedHolds()
    {
        var want = System.Text.Encoding.UTF8.GetBytes(StandalonePersistence.CurrentBuildRecord());
        foreach (var onDisk in new byte[]?[] { null, System.Text.Encoding.UTF8.GetBytes("protocol=1\nbuild=0.1.2+old\n") })
        {
            if (onDisk == null) { if (File.Exists(Path.Combine(Saved, "build.txt"))) File.Delete(Path.Combine(Saved, "build.txt")); }
            else SavedFile("build.txt", onDisk);
            var r = Store();
            Assert.That(r.Outcome, Is.EqualTo(JoinPointWrite.Kept));
            var stored = File.ReadAllBytes(Path.Combine(history.HistoryDir, r.Id!, "build.txt"));
            Assert.That(stored, Is.EqualTo(want));
            Assert.That(history.Manifest(r.Id!)!.Files.Count(f => f.Path == "build.txt"), Is.EqualTo(1));
        }
    }

    [Test]
    public void StoreJoinPoint_PastEightMiBOfOtherFiles_LeavesTheRestOut()
    {
        for (var i = 1; i <= 9; i++) SavedFile($"part{i}.bin", new byte[MiB - 100]); // room for the build record
        var r = Store();
        Assert.That(errors, Does.Contain($"History: left part9.bin out of generation {r.Id}: 8 MiB of other files are already taken."));
        Assert.That(history.Manifest(r.Id!)!.Files.Count(f => f.Path.StartsWith("part")), Is.EqualTo(8));
    }

    [Test]
    public void StoreJoinPoint_TwentyUnsavedMapLogs_KeepsTheSixteenLowest()
    {
        for (var id = 100; id < 120; id++) server.worldData.mapCmds[id] = [Worlds.Cmd(99, id)];
        var r = Store();
        var paths = history.Manifest(r.Id!)!.Files.Select(f => f.Path).ToList();
        for (var id = 100; id < 116; id++) Assert.That(paths, Does.Contain($"maps/{id}_cmds.dat"));
        for (var id = 116; id < 120; id++)
        {
            Assert.That(paths, Does.Not.Contain($"maps/{id}_cmds.dat"));
            Assert.That(errors, Does.Contain(
                $"History: left maps/{id}_cmds.dat out of generation {r.Id}: it is the command file of map {id}, which has no save, beyond the 16 kept."));
        }
    }

    [Test]
    public void StoreJoinPoint_LargestSetTheLimitsAllow_PassesTheReader()
    {
        server.worldData.mapData.Clear();
        server.worldData.mapCmds.Clear();
        server.worldData.mapCmds[ScheduledCommand.Global] = [Worlds.Cmd(100)];
        for (var id = 0; id < 64; id++)
        {
            server.worldData.mapData[id] = [1];
            server.worldData.mapCmds[id] = [Worlds.Cmd(99, id)];
        }
        for (var id = 64; id < 80; id++) server.worldData.mapCmds[id] = [Worlds.Cmd(99, id)];
        for (var i = 0; i < 64; i++) SavedFile($"other{i:D2}.txt", [1]);

        var r = Store();
        Assert.That(r.Outcome, Is.EqualTo(JoinPointWrite.Kept), r.Reason);
        var text = File.ReadAllText(Path.Combine(history.HistoryDir, r.Id!, "generation.toml"));
        Assert.That(GenerationManifest.TryParse(text, r.Id!, out var m, out var reason), Is.True, reason);
        Assert.That(m!.Files, Has.Count.EqualTo(212));
    }

    [Test]
    public void Ids_RiseAndSurviveARestart()
    {
        var first = Store().Id!;
        var second = Store().Id!;
        history = Generations.History(server, dir.Path);
        var third = Store().Id!;
        Assert.That(new[] { first, second, third }.Select(id => GenerationId.SeqOfEntry(id)),
            Is.EqualTo(new int?[] { 1, 2, 3 }));
    }

    [Test]
    public void Index_OrdersBySequenceNumber_PastSixDigits()
    {
        Generations.Write(dir.Path, 999999, Worlds.Now.AddHours(-3));
        Generations.Write(dir.Path, 1000000, Worlds.Now.AddHours(-2));
        history = Generations.History(server, dir.Path);
        Assert.That(history.List()[0].Seq, Is.EqualTo(1000000));
        Assert.That(Store().Id, Does.StartWith("1000001-"));
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void FailedStore_LeavesNoTmpDirectory_AndSavedUntouched(int failOnly)
    {
        var before = Worlds.Snapshot(Saved);
        history.Files.FailOnly = failOnly;
        var r = Store();
        Assert.That(r.Outcome, Is.EqualTo(JoinPointWrite.Failed));
        Assert.That(r.Reason, Does.StartWith("IOException: injected"));
        var historyDir = Path.Combine(dir.Path, "history");
        if (Directory.Exists(historyDir))
            Assert.That(Directory.GetFileSystemEntries(historyDir).Where(p => p.EndsWith(".tmp")), Is.Empty);
        var after = Worlds.Snapshot(Saved);
        Assert.That(after.Keys, Is.EquivalentTo(before.Keys));
        foreach (var (path, bytes) in before) Assert.That(after[path], Is.EqualTo(bytes), path);
    }

    [Test]
    public void StoreJoinPoint_RecordsIssuerStandingModsHashAndVersion()
    {
        server.StartInitData().SetResult(new ServerInitData(
            ClientInitDataPacket.ModData.ListBinder.Serialize([]), false, "1.0.0", [], [],
            (RoundModeEnum.ToNearest, RoundModeEnum.ToNearest), [])
        {
            ModsHash = "1b91a83337f652ad5275efacd7bb2bf149435dee9c29f719c5ffd544caa1e867"
        });
        var r = history.StoreJoinPoint(server.worldData, 100, new JoinPointMeta("dylan", "diverged"));
        var m = history.Manifest(r.Id!)!;
        Assert.That(m.Issuer, Is.EqualTo("dylan"));
        Assert.That(m.IssuerState, Is.EqualTo("diverged"));
        Assert.That(m.ModsHash, Is.EqualTo("1b91a83337f652ad5275efacd7bb2bf149435dee9c29f719c5ffd544caa1e867"));
        Assert.That(m.ServerVersion, Is.EqualTo(MpVersion.Version));
        Assert.That(m.Kind, Is.EqualTo("joinpoint"));
        Assert.That(m.Staged, Is.False);
        Assert.That(m.Tick, Is.EqualTo(100));
        Assert.That(m.CreatedUtc, Is.EqualTo(Worlds.Now));
    }

    [Test]
    public void StoreJoinPoint_WithoutRoomForTheWrite_WritesNothing()
    {
        history = Generations.History(server, dir.Path, free: 1 * MiB);
        var r = Store();
        Assert.That(r.Outcome, Is.EqualTo(JoinPointWrite.Failed));
        Assert.That(r.Reason, Does.StartWith("the data volume has 1 MiB free and the write needs "));
        Assert.That(Directory.Exists(Path.Combine(dir.Path, "history")), Is.False);
    }

    private void SetBudget(int maxTotalMiB) =>
        HistoryTestSettings.Set(server, new HistorySettings { History = new HistoryOptions { MaxTotalMiB = maxTotalMiB } });

    [Test]
    public void StoreJoinPoint_OverTheBudget_IsStaged()
    {
        SetBudget(128);
        Generations.Write(dir.Path, 1, Worlds.Now.AddMinutes(-5), declaredBytes: 128 * MiB);
        history = Generations.History(server, dir.Path);
        var r = Store();
        Assert.That(r.Outcome, Is.EqualTo(JoinPointWrite.Staged));
        Assert.That(r.Reason, Is.EqualTo("history/ would exceed its budget of 128 MiB"));
        Assert.That(history.Manifest(r.Id!)!.Staged, Is.True);
        var toml = File.ReadAllText(Path.Combine(history.HistoryDir, r.Id!, "generation.toml"));
        Assert.That(toml, Does.Contain("staged = true"));
        Assert.That(history.List().Select(g => g.Seq), Is.EqualTo(new[] { 1 }));
    }

    [Test]
    public void ThrowingFreeBytes_IsTreatedAsUnknown()
    {
        history.FreeBytes = _ => throw new IOException("no statvfs");
        Assert.That(Store().Outcome, Is.EqualTo(JoinPointWrite.Kept));
    }

    [Test]
    public void StoreCopy_KeepsCutBin_LeavesOutBadAndTmp_CapsUnsavedLogs()
    {
        SavedFile("cut.bin", new byte[8]);
        SavedFile("world_cmds.dat.bad", [3]);
        SavedFile("y.tmp", [4]);
        for (var id = 100; id < 120; id++) SavedFile($"maps/{id}_cmds.dat", [0, 0, 0, 0]);
        var r = history.StoreCopy("adopted", "");
        Assert.That(r.Outcome, Is.EqualTo(JoinPointWrite.Kept), r.Reason);
        var m = history.Manifest(r.Id!)!;
        Assert.That(m.Kind, Is.EqualTo("adopted"));
        var paths = m.Files.Select(f => f.Path).ToList();
        Assert.That(paths, Does.Contain("cut.bin"));
        Assert.That(paths, Does.Not.Contain("world_cmds.dat.bad"));
        Assert.That(paths, Does.Not.Contain("y.tmp"));
        Assert.That(paths.Count(p => p.StartsWith("maps/1") && p.EndsWith("_cmds.dat")), Is.EqualTo(16));
        Assert.That(m.Tick, Is.EqualTo(150));
    }

    [Test]
    public void StoreCopy_IsNeverStaged()
    {
        SetBudget(128);
        Generations.Write(dir.Path, 1, Worlds.Now.AddMinutes(-5), declaredBytes: 128 * MiB);
        history = Generations.History(server, dir.Path);
        var r = history.StoreCopy("prerestore", "x");
        Assert.That(r.Outcome, Is.EqualTo(JoinPointWrite.Failed));
        Assert.That(r.Reason, Is.EqualTo("history/ would exceed its budget of 128 MiB"));
        Assert.That(Directory.GetDirectories(history.HistoryDir), Has.Length.EqualTo(1));
    }

    [Test]
    public void DeleteGeneration_RenamesThenDeletes()
    {
        var kept = Store().Id!;
        history.Files.FailFrom = history.Files.Operations + 2;
        history.DeleteGeneration(kept);
        history.Files.FailFrom = 0;
        Assert.That(Directory.Exists(Path.Combine(history.HistoryDir, kept + ".del")), Is.True);
        Assert.That(history.List(), Is.Empty);
        Assert.That(errors, Does.Contain($"History: ignored {kept}.del: deleting it failed: IOException."));
        Assert.That(history.UsedBytes, Is.EqualTo(HistoryBytes()));

        var second = Store().Id!;
        Assert.That(Directory.Exists(Path.Combine(history.HistoryDir, kept + ".del")), Is.False);
        var before = history.UsedBytes;
        var bytes = Worlds.Snapshot(Path.Combine(history.HistoryDir, second)).Values.Sum(b => (long)b.Length);
        history.DeleteGeneration(second);
        Assert.That(Directory.GetFileSystemEntries(history.HistoryDir), Is.Empty);
        Assert.That(history.UsedBytes, Is.EqualTo(before - bytes));
    }

    [Test]
    public void UsedBytes_FollowsWritesAndDeletes()
    {
        Assert.That(history.UsedBytes, Is.EqualTo(0));
        var a = Store().Id!;
        Assert.That(history.UsedBytes, Is.EqualTo(HistoryBytes()));
        var b = Store().Id!;
        Assert.That(history.UsedBytes, Is.EqualTo(HistoryBytes()));
        history.Prune([a]);
        Assert.That(history.UsedBytes, Is.EqualTo(HistoryBytes()));
        history.DeleteGeneration(b);
        Assert.That(history.UsedBytes, Is.EqualTo(HistoryBytes()));
        Assert.That(history.UsedBytes, Is.EqualTo(0));
    }

    // ---- Join points through history (Task 8) ----

    // The operations of one StoreJoinPoint for the world of these tests (five world files, generation.toml, the rename);
    // the marker write is the next one.
    private const int StoreOps = 7;

    private ServerPlayer alice = null!, bob = null!;
    private EventRecorder recorder = null!;

    private static readonly byte[] WorldA = [20, 21, 22], WorldB = [30, 31, 32, 33];

    private void Players()
    {
        alice = TestServers.AddPlayingPlayer(server, "alice");
        bob = TestServers.AddPlayingPlayer(server, "bob");
        SyncOpinions.Send(alice, SyncOpinions.Opinion(30));
        recorder = new EventRecorder(server);
    }

    private void JoinPoint(byte[]? world = null) => Worlds.JoinPoint(server, alice, world ?? WorldA, (0, [30]));

    private IEnumerable<ServerEvent> Of(string kind) => recorder.Events.Where(e => e.Kind == kind);

    private Dictionary<string, string> SavedWorldFiles() =>
        Worlds.Snapshot(Saved).Where(kv => GenerationSet.IsWorldFile(kv.Key))
            .ToDictionary(kv => kv.Key, kv => Convert.ToHexString(kv.Value));

    private Dictionary<string, string> WorldFilesOf(string id) =>
        Worlds.Snapshot(Path.Combine(dir.Path, "history", id)).Where(kv => GenerationSet.IsWorldFile(kv.Key))
            .ToDictionary(kv => kv.Key, kv => Convert.ToHexString(kv.Value));

    private void Settings(Func<HistoryOptions, HistoryOptions> change) =>
        HistoryTestSettings.Change(server, s => s with { History = change(s.History) });

    private string Marker => Path.Combine(Saved, "joinpoint.incomplete");

    private byte[] SavedWorld() => File.ReadAllBytes(Path.Combine(Saved, "world.dat"));

    // The Saved/ write of the next join point throws once, at its marker.
    private void FailTheMarkerOnce() => history.Files.FailOnly = history.Files.Operations + StoreOps + 1;

    [Test]
    public void JoinPoint_MakesOneGeneration_WhoseWorldFilesEqualSaved()
    {
        Players();
        JoinPoint();
        var g = history.List().Single();
        Assert.That(SavedWorldFiles(), Is.EqualTo(WorldFilesOf(g.Id)));
        Assert.That(SavedWorld(), Is.EqualTo(WorldA));
        Assert.That(info, Does.Contain($"History: wrote generation {g.Id} at tick 100 ({g.Bytes} bytes, issuer alice)."));
        Assert.That(g.Tick, Is.EqualTo(100));
        Assert.That(history.BaseGeneration, Is.EqualTo(g.Id));
    }

    [Test]
    public void JoinPoint_DeletesCutBinAndStaleMapFiles()
    {
        Players();
        SavedFile("cut.bin", new byte[8]);
        Assert.That(File.Exists(Path.Combine(Saved, "maps", "3.dat")), Is.True);
        JoinPoint();
        Assert.That(File.Exists(Path.Combine(Saved, "cut.bin")), Is.False);
        Assert.That(File.Exists(Path.Combine(Saved, "maps", "3.dat")), Is.False);
        Assert.That(File.Exists(Path.Combine(Saved, "maps", "3_cmds.dat")), Is.False);
        Assert.That(File.Exists(Path.Combine(Saved, "maps", "0.dat")), Is.True);
    }

    [Test]
    public void JoinPoint_LeavesNoMarker()
    {
        Players();
        JoinPoint();
        Assert.That(File.Exists(Marker), Is.False);
    }

    // D13: a map command at the current tick moves the join point to the next tick (the repo's rule, pinned in
    // JoinPointTickOrderTest).
    [Test]
    public void JoinPointWithAMapCommandAtTheCurrentTick_IsWrittenOneTickLater()
    {
        Players();
        server.worldData.mapCmds[0] = [Worlds.Cmd(100, 0)];
        Assert.That(server.worldData.TryStartJoinPointCreation(true, alice), Is.True);
        TestServerHelpers.CompleteJoinPoint(server, alice);
        Assert.That(history.List().Single().Tick, Is.EqualTo(101));
        Assert.That(info, Does.Contain("Join point moved to tick 101: the log holds a map command of tick 100."));
    }

    [Test]
    public void JoinPoint_RecordsTheIssuersKeyAndStanding()
    {
        Players();
        JoinPoint();
        var first = history.List().Single();
        Assert.That(first.Issuer, Is.EqualTo("alice"));
        Assert.That(first.IssuerState, Is.EqualTo("ok"));

        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Off;
        JoinPoint(WorldB);
        var second = history.List()[0];
        Assert.That(second.Id, Is.Not.EqualTo(first.Id));
        Assert.That(second.Issuer, Is.EqualTo("alice"));
        Assert.That(second.IssuerState, Is.EqualTo("unchecked"));
    }

    [Test]
    public void JoinPointWritten_CarriesGenerationBytesAndAttempts()
    {
        Players();
        JoinPoint();
        var g = history.List().Single();
        var e = Of("joinpoint.written").Single();
        Assert.That(e.Data["generation"], Is.EqualTo(g.Id));
        Assert.That(e.Data["bytes"], Is.EqualTo(g.Bytes.ToString()));
        Assert.That(e.Data["attempts"], Is.EqualTo("1"));
        Assert.That(Of("joinpoint.failed"), Is.Empty);
    }

    [Test]
    public void KeptJoinPoint_PrunesWhatNoTierKeeps()
    {
        Players();
        Settings(h => h with { KeepRecent = 2, KeepHourly = 0, KeepDaily = 0 });
        for (var i = 1; i <= 3; i++) Generations.Write(dir.Path, i, Worlds.Now.AddMinutes(i - 10));
        history.LoadIndex();
        JoinPoint();
        Assert.That(history.List(), Has.Count.EqualTo(2));
        var pruned = Of("history.pruned").Single();
        Assert.That(pruned.Data["count"], Is.EqualTo("2"));
        Assert.That(info, Has.Some.StartsWith("History: pruned 2 generations ("));
    }

    [Test]
    public void HistoryOff_WritesSavedAsBefore_WithNoGeneration()
    {
        Players();
        Settings(h => h with { Enabled = false });
        JoinPoint();

        using var other = new TempDataDir();
        var parallel = Worlds.Server(other.Path);
        Worlds.Seed(parallel);
        parallel.worldData.savedGame = WorldA;
        parallel.worldData.sessionData = [4];
        parallel.worldData.mapData = new Dictionary<int, byte[]> { [0] = [30] };
        parallel.worldData.mapCmds = server.worldData.mapCmds;
        parallel.persistence!.WriteJoinPoint(parallel.worldData, 100);

        Assert.That(Worlds.Snapshot(Saved), Is.EqualTo(Worlds.Snapshot(Path.Combine(other.Path, "Saved"))));
        Assert.That(history.List(), Is.Empty);
        Assert.That(Worlds.Snapshot(Path.Combine(dir.Path, "history")), Is.Empty);
        Assert.That(File.Exists(Marker), Is.False);
        var e = Of("joinpoint.written").Single();
        Assert.That(e.Data["generation"], Is.EqualTo(""));
        Assert.That(e.Data.ContainsKey("bytes"), Is.False);
        Assert.That(e.Data["attempts"], Is.EqualTo("1"));
    }

    [Test]
    public void HostedServer_WritesNothing()
    {
        using var hostedDir = new TempDataDir();
        var hosted = TestServers.Hosted("host");
        hosted.history = new StandaloneHistory(hosted, hostedDir.Path);
        hosted.worldData.savedGame = [1];
        hosted.worldData.sessionData = [2];
        TestServers.AddPlayingPlayer(hosted, "host");
        Assert.That(hosted.worldData.TryStartJoinPointCreation(true), Is.True);
        hosted.worldData.EndJoinPointCreation();
        Assert.That(Directory.GetFileSystemEntries(hostedDir.Path), Is.Empty);
        Assert.That(hosted.worldData.JoinPointWriteFailed, Is.False);
    }
}

using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class StagedGenerationTest
{
    private const long MiB = HistoryLimits.MiB;
    private const int StoreOps = 8;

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
    public void JoinPointOver64MiB_IsWrittenToSaved_AndLeavesNoGeneration()
    {
        Players();
        JoinPoint(new byte[65 * MiB - 1024]);
        Assert.That(new FileInfo(Path.Combine(Saved, "world.dat")).Length, Is.EqualTo(65 * MiB - 1024));
        Assert.That(history.List(), Is.Empty);
        Assert.That(Directory.GetFileSystemEntries(Path.Combine(dir.Path, "history")), Is.Empty);
        Assert.That(errors, Has.Some.Contain(
            "is stored in Saved/ and is not kept as a generation: it is 65 MiB, over the 64 MiB limit."));
        Assert.That(Of("history.not_kept").Single().Data["reason"], Is.EqualTo("it is 65 MiB, over the 64 MiB limit"));
        Assert.That(history.BaseGeneration, Is.Null);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
        Assert.That(Of("joinpoint.written").Single().Data["generation"], Is.EqualTo(""));
    }

    [Test]
    public void UnderAFullBudget_TheJoinPointIsStaged()
    {
        Players();
        Settings(h => h with { MaxTotalMiB = 2 });
        var restorePoint = Generations.Write(dir.Path, 1, Worlds.Now.AddHours(-2), kind: "prerestore", declaredBytes: 3 * MiB);
        history.LoadIndex();
        JoinPoint();
        AssertStaged("history/ would exceed its budget of 2 MiB");
        Assert.That(history.List().Select(g => g.Id), Is.EqualTo(new[] { restorePoint }));
    }

    [Test]
    public void UnderTheFloor_TheJoinPointIsStaged()
    {
        Players();
        history.FreeBytes = _ => 300 * MiB;
        JoinPoint();
        AssertStaged("free space would fall under the floor of 512 MiB");
        Assert.That(history.List(), Is.Empty);
    }

    private void AssertStaged(string reason)
    {
        Assert.That(SavedWorld(), Is.EqualTo(WorldA));
        Assert.That(errors, Does.Contain(
            $"History: the join point at tick 100 is stored in Saved/ and is not kept as a generation: {reason}."));
        Assert.That(Of("history.not_kept").Single().Data["reason"], Is.EqualTo(reason));
        Assert.That(history.BaseGeneration, Is.Null);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
        Assert.That(File.Exists(Marker), Is.False);
        Assert.That(Directory.GetDirectories(history.HistoryDir).Where(d => File.ReadAllText(Path.Combine(d, "generation.toml")).Contains("staged = true")), Is.Empty);
    }

    [Test]
    public void NoRoomForASecondCopy_DeletesRecentAndHourly_ThenStores()
    {
        Players();
        Settings(h => h with { MinFreeMiB = 0, KeepDaily = 0 });
        history.FreeBytes = _ => 10 * MiB;
        var old = Generations.Write(dir.Path, 1, Worlds.Now.AddHours(-1), declaredBytes: 8 * MiB);
        history.LoadIndex();
        JoinPoint();
        var ids = history.List().Select(g => g.Id).ToList();
        Assert.That(ids, Has.Count.EqualTo(1));
        Assert.That(ids, Does.Not.Contain(old));
        Assert.That(Directory.Exists(Path.Combine(history.HistoryDir, old)), Is.False);
        Assert.That(Of("history.pruned"), Is.Not.Empty);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
    }

    [Test]
    public void NoRoomEvenThen_WritesAndDeletesNothing_SetsTheFlag_LogsH7()
    {
        Players();
        history.FreeBytes = _ => MiB;
        var before = Worlds.Snapshot(dir.Path);
        JoinPoint();
        Assert.That(Worlds.Snapshot(dir.Path), Is.EqualTo(before));
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        Assert.That(errors, Has.Some.StartsWith("History: the join point at tick 100 could not be stored: the data volume has 1 MiB free and the write needs "));
        Assert.That(errors, Has.Some.EndsWith(" Saved/ still holds the state before it. Trying again every 60 seconds."));
        var failed = Of("joinpoint.failed").Single();
        Assert.That(failed.Data["reason"], Does.StartWith("the data volume has 1 MiB free"));
        Assert.That(Of("joinpoint.written"), Is.Empty);
    }

    [Test]
    public void RetryFromACommandLogSave_StoresItWhenRoomReturns()
    {
        Players();
        history.FreeBytes = _ => MiB;
        JoinPoint();
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        history.FreeBytes = _ => null;
        Assert.That(server.PersistCommandLogIfChanged(), Is.True);
        Assert.That(info, Does.Contain("Wrote the last join point to Saved/ again (periodic)."));
        Assert.That(info, Does.Contain("Saved the command log (periodic) at tick 100."));
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
        Assert.That(Of("joinpoint.written").Single().Data["attempts"], Is.EqualTo("2"));
        Assert.That(history.List(), Has.Count.EqualTo(1));
        Assert.That(SavedWorld(), Is.EqualTo(WorldA));
    }

    [Test]
    public void RetryAfterAFailedSavedWrite_UsesTheStoredGeneration()
    {
        Players();
        FailTheMarkerOnce();
        JoinPoint();
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        Assert.That(history.HasPendingWrite, Is.True);
        var committed = Directory.GetDirectories(history.HistoryDir).Select(Path.GetFileName).Single()!;
        Assert.That(SavedWorld(), Is.Not.EqualTo(WorldA));

        Assert.That(server.PersistCommandLogIfChanged(), Is.True);
        Assert.That(history.List().Select(g => g.Id), Is.EqualTo(new[] { committed }));
        Assert.That(SavedWorld(), Is.EqualTo(WorldA));
        Assert.That(Of("joinpoint.written").Single().Data["generation"], Is.EqualTo(committed));
        Assert.That(history.HasPendingWrite, Is.False);
    }

    // ---- I1: the generation a live applying marker names (review-final.md, final-rereview.md) ----

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
        foreach (var sub in Directory.GetDirectories(from)) CopyDirectory(sub, Path.Combine(to, Path.GetFileName(sub)));
    }

    private MarkerState? ReadMarker() =>
        File.Exists(Marker) ? GenerationMarker.Decode(File.ReadAllBytes(Marker)) : null;

    // The world files a start finishes Saved/ to: those of the generation a live marker names, else Saved/'s own.
    private Dictionary<string, string> WorldFilesAfterAStart() =>
        ReadMarker() is { Form: MarkerForm.Named, Word: not MarkerWord.Applied } m ? WorldFilesOf(m.Id!) : SavedWorldFiles();

    // While the marker names a generation (applying or restoring), that generation exists and verifies. A start of a
    // copy of the data directory then does not stop and leaves Saved/ with the world files WorldFilesAfterAStart gives.
    private void AssertTheMarkersGenerationIsWhole(string step)
    {
        var m = ReadMarker();
        if (m is { Form: MarkerForm.Named, Word: not MarkerWord.Applied })
        {
            var path = Path.Combine(history.HistoryDir, m.Id!);
            Assert.That(Directory.Exists(path), Is.True, $"{step}: the marker names {m.Id}, which no longer exists");
            Assert.That(history.VerifyDirectory(path, m.Id!, out _), Is.Null, step);
        }
        else
        {
            Assert.That(m == null || m is { Form: MarkerForm.Named, Word: MarkerWord.Applied }, Is.True, $"{step}: marker {m}");
        }

        var expected = WorldFilesAfterAStart();
        using var copy = new TempDataDir();
        CopyDirectory(dir.Path, copy.Path);
        var instance = MultiplayerServer.instance;
        try { Generations.Start(copy.Path); }
        finally { MultiplayerServer.instance = instance; }
        var started = Worlds.Snapshot(Path.Combine(copy.Path, "Saved")).Where(kv => GenerationSet.IsWorldFile(kv.Key))
            .ToDictionary(kv => kv.Key, kv => Convert.ToHexString(kv.Value));
        Assert.That(started, Is.EqualTo(expected), step);
        Assert.That(File.Exists(Path.Combine(copy.Path, "Saved", "joinpoint.incomplete")), Is.False, step);
    }

    private void AssertTheMarkerNamesX(string x, string step)
    {
        Assert.That(ReadMarker()?.Id, Is.EqualTo(x), step);
        AssertTheMarkersGenerationIsWhole(step);
    }

    // After a write that succeeded: no marker, one generation, Saved/ holds its world files and world.
    private void AssertStoredAndApplied(byte[] world, string step)
    {
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False, step);
        Assert.That(history.HasPendingWrite, Is.False, step);
        Assert.That(File.Exists(Marker), Is.False, step);
        var kept = history.List().Single();
        Assert.That(SavedWorldFiles(), Is.EqualTo(WorldFilesOf(kept.Id)), step);
        Assert.That(SavedWorld(), Is.EqualTo(world), step);
    }

    // X is committed, its marker is written and its first Saved/ world file fails, so the marker names X. Room is made
    // tight: only deleting X lets the next write of the same size happen (rule 1). Returns X.
    private string MarkerNamesX_AndOnlyXMakesRoom()
    {
        Players();
        Settings(h => h with { MinFreeMiB = 0, KeepRecent = 1, KeepHourly = 0, KeepDaily = 0 });
        history.Files.FailOnly = history.Files.Operations + StoreOps + 2;
        JoinPoint();
        history.Files.FailOnly = 0;
        Assert.That(history.HasPendingWrite, Is.True);
        var x = history.List().Single().Id;
        Assert.That(ReadMarker()?.Id, Is.EqualTo(x));
        history.FreeBytes = _ => HistoryLimits.WriteHeadroomBytes + history.List().Single(g => g.Id == x).Bytes;
        return x;
    }

    // MarkerNamesX_AndOnlyXMakesRoom, then a join point whose first file operation fails. That operation is the marker
    // write of finishing X, which every store does first while the marker names a generation that verifies; X stays
    // named, so the room rule keeps it and refuses. No generation is committed and the pending write names none.
    private string MarkerNamesX_ThenAStoreFails()
    {
        var x = MarkerNamesX_AndOnlyXMakesRoom();
        history.Files.FailOnly = history.Files.Operations + 1;
        JoinPoint();
        history.Files.FailOnly = 0;
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        Assert.That(history.List().Select(g => g.Id), Is.EqualTo(new[] { x }));
        AssertTheMarkerNamesX(x, "after the failed store");
        return x;
    }

    [Test]
    public void RoomRule_NeverDeletesTheGenerationALiveApplyingMarkerNames()
    {
        var x = MarkerNamesX_AndOnlyXMakesRoom();

        // The next join point first finishes X's Saved/ write: its marker, five world files, then the deletion of the
        // three world files that the seeded Saved/ holds and X does not. This fault fails the third deletion, so the
        // marker still names X, the room rule keeps X out and refuses, and no further file operation follows.
        history.Files.FailOnly = history.Files.Operations + StoreOps + 2;
        JoinPoint();
        history.Files.FailOnly = 0;
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        Assert.That(history.List().Select(g => g.Id), Is.EqualTo(new[] { x }));
        AssertTheMarkerNamesX(x, "after the second join point");

        // The 60 second retry: the finish of X fails at its third file operation and every one after it fails too.
        history.Files.FailFrom = history.Files.Operations + 3;
        Assert.That(server.PersistCommandLogIfChanged(), Is.False);
        history.Files.FailFrom = 0;
        AssertTheMarkerNamesX(x, "after the failed retry");

        // The next retry finishes X, deletes it to make room, stores the join point and applies it.
        Assert.That(server.PersistCommandLogIfChanged(), Is.True);
        Assert.That(history.List().Select(g => g.Id), Does.Not.Contain(x));
        AssertStoredAndApplied(WorldA, "after the retry");
    }

    // Probe P2 of final-rereview.md: RetryJoinPointWrite after a failed store, with every operation failing from the
    // third on. Before the fix the retry deleted X (operations 1 and 2) and then failed, so the marker named a generation
    // that no longer existed and a start stopped at H8.
    [Test]
    public void RetryAfterAFailedStore_KeepsTheGenerationTheMarkerNames()
    {
        var x = MarkerNamesX_ThenAStoreFails();

        // The finish of X fails at its second world file, so X stays named and the room rule refuses.
        history.Files.FailFrom = history.Files.Operations + 3;
        Assert.That(server.worldData.RetryJoinPointWrite(100, "test"), Is.False);
        history.Files.FailFrom = 0;
        AssertTheMarkerNamesX(x, "after the failed retry");

        Assert.That(server.worldData.RetryJoinPointWrite(100, "test"), Is.True);
        AssertStoredAndApplied(WorldA, "after the retry");
    }

    // Probe P3 of final-rereview.md: a new join point after a failed store, with every operation failing from the third
    // on. Before the fix it deleted X (operations 1 and 2) and then failed.
    [Test]
    public void NewJoinPointAfterAFailedStore_KeepsTheGenerationTheMarkerNames()
    {
        var x = MarkerNamesX_ThenAStoreFails();

        history.Files.FailFrom = history.Files.Operations + 3;
        JoinPoint();
        history.Files.FailFrom = 0;
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        AssertTheMarkerNamesX(x, "after the failed join point");

        JoinPoint();
        AssertStoredAndApplied(WorldA, "after the join point");
    }

    // Probe P5 of final-rereview.md, three faults. X's first Saved/ world file fails. A second join point Y fails at
    // operation StoreOps + 1: before the fix that was Y's marker write, after Y was committed, so the marker kept naming
    // X while the pending write named Y. Then room that a deletion must make, and a new join point that fails right
    // after its two delete operations: before the fix those deleted X.
    // With the fix Y first finishes X, and operation StoreOps + 1 is the second of the three deletions of that finish:
    // the finish fails, Y is stored with X kept out of the room rule (so out of its tier pass too), and Y's own write
    // replaces the marker. The last join point then deletes X, which no marker names any more, and fails; Saved/ holds
    // Y whole.
    [Test]
    public void FailedMarkerWriteThenRoomPressure_KeepsTheGenerationTheMarkerNames()
    {
        Players();
        Settings(h => h with { MinFreeMiB = 0, KeepRecent = 1, KeepHourly = 0, KeepDaily = 0 });
        history.Files.FailOnly = history.Files.Operations + StoreOps + 2;
        JoinPoint();
        history.Files.FailOnly = 0;
        var x = history.List().Single().Id;
        AssertTheMarkerNamesX(x, "after X");

        history.Files.FailOnly = history.Files.Operations + StoreOps + 1;
        JoinPoint(WorldB);
        history.Files.FailOnly = 0;
        AssertTheMarkersGenerationIsWhole("after Y");

        history.FreeBytes = _ => HistoryLimits.WriteHeadroomBytes + history.List().Min(g => g.Bytes);
        history.Files.FailFrom = history.Files.Operations + 3;
        JoinPoint();
        history.Files.FailFrom = 0;
        AssertTheMarkersGenerationIsWhole("after the third join point");

        history.FreeBytes = _ => null;
        JoinPoint();
        AssertStoredAndApplied(WorldA, "after the last join point");
    }

    // Under the floor every join point is staged. A staged generation X that the marker names is finished first as
    // well, and then deleted as every staged generation is once Saved/ holds it (H4, history.not_kept).
    [Test]
    public void StagedGenerationTheMarkerNames_IsFinishedAndDeletedBeforeTheNextStore()
    {
        Players();
        history.FreeBytes = _ => 300 * MiB;
        history.Files.FailOnly = history.Files.Operations + StoreOps + 2;
        JoinPoint();
        history.Files.FailOnly = 0;
        var x = Directory.GetDirectories(history.HistoryDir).Select(Path.GetFileName).Single()!;
        Assert.That(history.List(), Is.Empty);
        AssertTheMarkerNamesX(x, "after X");

        JoinPoint(WorldB);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
        Assert.That(File.Exists(Marker), Is.False);
        Assert.That(SavedWorld(), Is.EqualTo(WorldB));
        Assert.That(Directory.GetDirectories(history.HistoryDir), Is.Empty);
        Assert.That(Of("history.not_kept"), Has.Exactly(2).Items);
    }

    // P5's state in this code's order, which takes two faults in one attempt: a join point Y fails the marker write of
    // finishing X (FailOnly), is committed, and fails at its own marker write (FailFrom). The marker names X and the
    // pending write names Y. Then room that one deletion makes, and a new join point whose finish of X fails at its
    // marker write and whose store fails right after it deleted a generation: that must be Y, never X.
    [Test]
    public void MarkerAndPendingWriteNameDifferentGenerations_TheMarkersOneIsKept()
    {
        var x = MarkerNamesX_AndOnlyXMakesRoom();
        history.FreeBytes = _ => null;

        var ops = history.Files.Operations;
        history.Files.FailOnly = ops + 1;
        history.Files.FailFrom = ops + 1 + StoreOps + 1;
        JoinPoint(WorldB);
        history.Files.FailOnly = 0;
        history.Files.FailFrom = 0;
        var y = history.List().Select(g => g.Id).Single(id => id != x);
        Assert.That(history.HasPendingWrite, Is.True);
        AssertTheMarkerNamesX(x, "after Y");

        history.FreeBytes = _ => HistoryLimits.WriteHeadroomBytes + history.List().Single(g => g.Id == x).Bytes;
        ops = history.Files.Operations;
        history.Files.FailOnly = ops + 1;
        history.Files.FailFrom = ops + 4;
        JoinPoint();
        history.Files.FailOnly = 0;
        history.Files.FailFrom = 0;
        Assert.That(history.List().Select(g => g.Id), Is.EqualTo(new[] { x }), "Y is deleted for room, X is kept");
        Assert.That(history.List().Select(g => g.Id), Does.Not.Contain(y));
        AssertTheMarkerNamesX(x, "after the failed join point");

        JoinPoint();
        AssertStoredAndApplied(WorldA, "after the last join point");
    }

    // ---- F1 and F2 of i1-verify-probe-r1.md: entries a failed attempt leaves behind, under rule 1 pressure ----

    private const int WorldBytes = 8 * 1024;

    private long HistoryBytes() =>
        Directory.Exists(history.HistoryDir)
            ? new DirectoryInfo(history.HistoryDir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
            : 0;

    private static byte[] World(byte fill)
    {
        var world = new byte[WorldBytes];
        Array.Fill(world, fill);
        return world;
    }

    // The probes' room: the volume holds Saved/, history/ and 2.5 worlds more, so rule 1 passes with no generation in
    // history/ and needs the one generation there deleted. Retention keeps one recent generation. Join point A is
    // stored. A store makes these file operations on this fixture: the room run's rename and deletion of A (1 and 2),
    // the five set files (3 to 7), generation.toml (8) and the rename of the .tmp directory (9).
    private string RoomForOneWorld_AndJoinPointA()
    {
        Players();
        Settings(h => h with { MinFreeMiB = 0, KeepRecent = 1, KeepHourly = 0, KeepDaily = 0 });
        history.FreeBytes = _ => HistoryLimits.WriteHeadroomBytes + 5 * WorldBytes / 2 - HistoryBytes();
        JoinPoint(World(101));
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
        return history.List().Single().Id;
    }

    private string[] HistoryEntries() =>
        Directory.GetDirectories(history.HistoryDir).Select(d => Path.GetFileName(d)!).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    // F1 (probe S1). The rename of B's .tmp directory fails and so does its cleanup, which leaves a complete .tmp that
    // takes the room of a world. The next store first does what the start's repair does with it (H15): the .tmp
    // verifies and its final name is free, so it becomes generation B, which the room rule may then delete. Before the
    // fix every retry and every join point was refused until a restart, and the stop saved no command log.
    [Test]
    public void StaleTmpOfAFailedRename_IsFinishedBeforeTheNextStore_AndTheStopSavesTheLog()
    {
        var a = RoomForOneWorld_AndJoinPointA();
        history.Files.FailFrom = history.Files.Operations + 10;
        JoinPoint(World(102));
        history.Files.FailFrom = 0;
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        var tmp = HistoryEntries().Single();
        Assert.That(tmp, Does.EndWith(".tmp"));
        Assert.That(tmp, Does.Not.StartWith(a));

        Assert.That(server.PersistCommandLog("stop"), Is.True);
        Assert.That(info, Does.Contain($"History: finished the unfinished directory {tmp}."));
        Assert.That(info, Does.Contain("Wrote the last join point to Saved/ again (stop)."));
        Assert.That(info, Has.Some.StartWith("Saved the command log (stop) at tick "));
        Assert.That(errors, Has.None.StartWith("Did not save the command log"));
        Assert.That(HistoryEntries(), Has.None.EndWith(".tmp"));
        AssertStoredAndApplied(World(102), "after the stop's retry");
    }

    // The same .tmp, and a new join point instead of a retry.
    [Test]
    public void StaleTmpOfAFailedRename_DoesNotStallTheNextJoinPoint()
    {
        RoomForOneWorld_AndJoinPointA();
        history.Files.FailFrom = history.Files.Operations + 10;
        JoinPoint(World(102));
        history.Files.FailFrom = 0;
        Assert.That(HistoryEntries().Single(), Does.EndWith(".tmp"));

        JoinPoint(World(103));
        Assert.That(HistoryEntries(), Has.None.EndWith(".tmp"));
        AssertStoredAndApplied(World(103), "after the next join point");
    }

    // A .tmp that does not verify (its generation.toml was never written) is deleted, as the start deletes it (H15).
    [Test]
    public void StalePartialTmp_IsDeletedBeforeTheNextStore()
    {
        RoomForOneWorld_AndJoinPointA();
        history.Files.FailFrom = history.Files.Operations + 9;
        JoinPoint(World(102));
        history.Files.FailFrom = 0;
        var tmp = HistoryEntries().Single();
        Assert.That(File.Exists(Path.Combine(history.HistoryDir, tmp, "generation.toml")), Is.False);

        Assert.That(server.PersistCommandLogIfChanged(), Is.True);
        Assert.That(info, Does.Contain($"History: deleted the unfinished directory {tmp}."));
        AssertStoredAndApplied(World(102), "after the retry");
    }

    // F2 (probe S2). Every join point is staged while the budget is 0. Staged B's marker write fails, so the pending
    // write names B and no marker does. A new join point replaces the pending write; B is then named by nothing and
    // takes the room of a world, and List() leaves it out of every plan. The store deletes it first, as the start's step
    // 7 deletes every staged generation. Before the fix the new join point and every retry were refused until a restart.
    [Test]
    public void StagedGenerationNothingNames_IsDeletedBeforeTheNextStore()
    {
        RoomForOneWorld_AndJoinPointA();
        Settings(h => h with { MaxTotalMiB = 0 });
        history.Files.FailOnly = history.Files.Operations + 11;
        JoinPoint(World(102));
        history.Files.FailOnly = 0;
        Assert.That(history.HasPendingWrite, Is.True);
        Assert.That(File.Exists(Marker), Is.False);
        var staged = HistoryEntries().Single();
        Assert.That(history.List(), Is.Empty);
        Settings(h => h with { MaxTotalMiB = 2048 });

        JoinPoint(World(103));
        Assert.That(HistoryEntries(), Does.Not.Contain(staged));
        AssertStoredAndApplied(World(103), "after the next join point");
        Assert.That(server.PersistCommandLog("stop"), Is.True);
    }

    // F2 (probe S2b). Staged B is applied and its deletion afterwards fails at the rename (H16). Nothing names B, and the
    // next join point's store deletes it before it plans for room.
    [Test]
    public void StagedGenerationWhoseDeletionFailed_IsDeletedBeforeTheNextStore()
    {
        RoomForOneWorld_AndJoinPointA();
        Settings(h => h with { MaxTotalMiB = 0 });
        history.Files.FailOnly = history.Files.Operations + 19;
        JoinPoint(World(102));
        history.Files.FailOnly = 0;
        var staged = HistoryEntries().Single();
        Assert.That(errors, Does.Contain($"History: ignored {staged}: deleting it failed: IOException."));
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
        Assert.That(File.Exists(Marker), Is.False);
        Settings(h => h with { MaxTotalMiB = 2048 });

        JoinPoint(World(103));
        Assert.That(HistoryEntries(), Does.Not.Contain(staged));
        AssertStoredAndApplied(World(103), "after the next join point");
    }

    // r1-m1 of track-a-verify-code-r1.md. A store sees a pending generation only when the retry found it failing its
    // check, so nothing can finish from it any more. The repair used to keep it all the same; the retry's store now
    // deletes the damaged staged generation before it plans, as it deletes any staged generation the marker does not
    // name, and stores the join point again from memory (staged again, under the floor).
    [Test]
    public void StagedGenerationThePendingWriteNames_IsDeletedByTheRetrysStore_WhenItFailsItsCheck()
    {
        Players();
        history.FreeBytes = _ => 300 * MiB;
        FailTheMarkerOnce();
        JoinPoint();
        var staged = HistoryEntries().Single();
        Assert.That(history.HasPendingWrite, Is.True);
        File.WriteAllBytes(Path.Combine(history.HistoryDir, staged, "world.dat"), [0]);

        Assert.That(server.worldData.RetryJoinPointWrite(100, "test"), Is.True);
        Assert.That(HistoryEntries(), Is.Empty);
        Assert.That(SavedWorld(), Is.EqualTo(WorldA));
        Assert.That(history.HasPendingWrite, Is.False);
    }

    // ---- Round 4: M3 and r1-m3, decision 13, r1-m7 ----

    // M3 of track-a-verify-probe-r3.md and r1-m3. The owner writes restore.request by hand as another user, so the server
    // cannot read it (mode 000, or a handle that shares nothing). Every store used to fail on that read: every join point
    // and retry logged H7, and the stop saved no command log. No start applies a request it cannot read (the process
    // stops at its data directory check), so such a request names no generation a store must keep. The stores go on,
    // and one line says why and what the next start does (F-5 of the round 1 final review).
    [TestCase("mode000")]
    [TestCase("locked")]
    public void UnreadableRestoreRequest_NamesNothing_SoTheStoresAndTheStopsSaveGoOn(string how)
    {
        Players();
        JoinPoint();
        var a = history.List().Single().Id;
        File.WriteAllText(history.RequestPath, $"id = \"{a}\"\n");
        bool storedB, storedC, stopSaved;
        using (Unreadable.Make(history.RequestPath, how))
        {
            JoinPoint(WorldB);
            storedB = !server.worldData.JoinPointWriteFailed;
            JoinPoint(WorldA);
            storedC = !server.worldData.JoinPointWriteFailed;
            stopSaved = server.PersistCommandLog("stop");
        }

        Assert.Multiple(() =>
        {
            Assert.That(storedB, Is.True, "the first join point after the request");
            Assert.That(storedC, Is.True, "the second join point after the request");
            Assert.That(stopSaved, Is.True, "the stop's command log save");
            Assert.That(H7Lines(), Is.Empty);
            Assert.That(errors.Where(l => l.StartsWith("History: restore.request cannot be read (")).ToList(), Has.Count.EqualTo(1));
            Assert.That(errors, Has.Some.EndWith(
                "), so no store keeps a generation for it. The next start stops at the data directory check until the file " +
                "can be read. Make it readable to the server's user, or delete it."));
            Assert.That(SavedWorld(), Is.EqualTo(WorldA));
        });
    }

    // Decision 13 of round 3 (an observation of track-a-verify-code-r2.md). The owner writes restore.request with the
    // number of B's complete .tmp, which saves did not list. The next store's repair finishes the .tmp as generation B,
    // and its room run takes B first (no tier keeps it; the hourly tier keeps A). The store read the request before its
    // repair, when the number named nothing, so B was deleted and the start refused the request. The request is now read
    // after the repair: B stays, the room run takes A, and the start restores B.
    [Test]
    public void RequestForATmpsNumber_KeepsTheGenerationTheRepairFinishes_FromThatStoresRoomRun()
    {
        Players();
        Settings(h => h with { MinFreeMiB = 0, KeepRecent = 1, KeepHourly = 1, KeepDaily = 0 });
        history.FreeBytes = _ => HistoryLimits.WriteHeadroomBytes + 7 * WorldBytes / 2 - HistoryBytes();
        JoinPoint(World(101));
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
        var a = history.List().Single().Id;

        history.Files.FailFrom = history.Files.Operations + StoreOps;
        JoinPoint(World(102));
        history.Files.FailFrom = 0;
        var tmp = HistoryEntries().Single(e => e.EndsWith(".tmp", StringComparison.Ordinal));
        var b = tmp.Substring(0, tmp.Length - ".tmp".Length);
        var number = Num(GenerationId.SeqOfEntry(tmp)!.Value);
        Assert.That(history.Resolve(number), Is.Null, "saves lists the .tmp's number");
        File.WriteAllText(history.RequestPath, $"id = \"{number}\"\n");

        JoinPoint(World(103));
        var finished = info.Contains($"History: finished the unfinished directory {tmp}.");
        var bKept = Directory.Exists(Path.Combine(history.HistoryDir, b));
        var aKept = Directory.Exists(Path.Combine(history.HistoryDir, a));
        var stored = !server.worldData.JoinPointWriteFailed;

        info.Clear();
        errors.Clear();
        Generations.Start(dir.Path);
        Assert.Multiple(() =>
        {
            Assert.That(finished, Is.True, "the store's repair finishes the .tmp");
            Assert.That(bKept, Is.True, "the generation the request names, after the store");
            Assert.That(aKept, Is.False, "A, which the room run takes instead");
            Assert.That(stored, Is.True, "the join point");
            Assert.That(info, Does.Contain($"Rollback: applied generation {b}. The world is at tick 100."));
            Assert.That(SavedWorld(), Is.EqualTo(World(102)));
        });
    }

    // r1-m7 (c). The repair runs before every store, so an entry it cannot finish or delete was reported (H16) at every
    // store, every 60 seconds while a retry was due. It is now reported once per run; the repair still tries each time
    // and the entry goes once a try succeeds.
    [TestCase("del")]
    [TestCase("tmp")]
    public void AnEntryTheRepairCannotHandle_IsReportedOncePerRun(string kind)
    {
        Players();
        JoinPoint();
        string entry, line;
        if (kind == "del")
        {
            entry = GenerationId.Format(50, Worlds.Now) + ".del";
            Directory.CreateDirectory(Path.Combine(history.HistoryDir, entry));
            File.WriteAllBytes(Path.Combine(history.HistoryDir, entry, "world.dat"), [1]);
            line = $"History: ignored {entry}: deleting it failed: IOException.";
        }
        else
        {
            var id = Generations.Write(dir.Path, 50, Worlds.Now);
            entry = id + ".tmp";
            Directory.Move(Path.Combine(history.HistoryDir, id), Path.Combine(history.HistoryDir, entry));
            line = $"History: ignored {entry}: renaming it to {id} failed: IOException.";
        }

        // The repair's first file operation is the deletion of the .del, or the rename of the .tmp.
        for (var i = 0; i < 3; i++)
        {
            history.Files.FailOnly = history.Files.Operations + 1;
            JoinPoint(i % 2 == 0 ? WorldB : WorldA);
            history.Files.FailOnly = 0;
            Assert.That(server.worldData.JoinPointWriteFailed, Is.False, $"join point {i + 1}");
        }
        Assert.That(errors.Count(l => l == line), Is.EqualTo(1), string.Join("\n", errors));
        Assert.That(HistoryEntries(), Does.Contain(entry));

        JoinPoint(WorldB);
        Assert.That(HistoryEntries(), Does.Not.Contain(entry));
    }

    // r1-m7 (d). A complete .tmp whose manifest says staged, left by a staged store whose rename failed. Nothing can name
    // it (a marker is written only after the rename), so it is deleted with H15 "deleted". It used to be finished with
    // H15 "finished" and then deleted in the same pass with no line.
    [Test]
    public void AStagedTmp_IsDeletedWithTheLineThatSaysSo()
    {
        Players();
        var id = Generations.Write(dir.Path, 50, Worlds.Now, staged: true);
        var tmp = id + ".tmp";
        Directory.Move(Path.Combine(history.HistoryDir, id), Path.Combine(history.HistoryDir, tmp));

        JoinPoint();

        Assert.That(info, Does.Contain($"History: deleted the unfinished directory {tmp}."));
        Assert.That(info, Has.None.Contain($"History: finished the unfinished directory {tmp}."));
        Assert.That(HistoryEntries().Where(e => e.StartsWith(id, StringComparison.Ordinal)), Is.Empty);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
    }

    // ---- R1, R2, R3, E1 and E2 of track-a-verify-probe-r2.md: a .tmp the repair cannot finish keeps its number ----

    private DateTime clock;

    // The clock moves 60 seconds at each Advance, so each attempt gets another id.
    private void MovingClock()
    {
        clock = Worlds.Now;
        server.UtcNow = () => clock;
    }

    private void Advance() => clock = clock.AddMinutes(1);

    // Join point A (World(101)) is stored. Join point B (World(102)) fails at the rename of its .tmp and at the cleanup
    // (FailFrom at the store's last operation), so B's complete .tmp stays. Join point C (World(103)) fails only at the
    // repair's rename of that .tmp (FailOnly 1, H16) and is stored. advance runs before each join point. Returns the
    // .tmp's name, B's world files and C's id.
    private (string Tmp, Dictionary<string, string> B, string C) ATmpTheRepairCannotRename(int keepRecent, Action advance)
    {
        Players();
        Settings(h => h with { MinFreeMiB = 0, KeepRecent = keepRecent, KeepHourly = 0, KeepDaily = 0 });
        advance();
        JoinPoint(World(101));
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);

        advance();
        history.Files.FailFrom = history.Files.Operations + StoreOps;
        JoinPoint(World(102));
        history.Files.FailFrom = 0;
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        var tmp = HistoryEntries().Single(e => e.EndsWith(".tmp", StringComparison.Ordinal));
        Assert.That(File.Exists(Path.Combine(history.HistoryDir, tmp, GenerationManifest.FileName)), Is.True);
        var b = WorldFilesOf(tmp);

        advance();
        history.Files.FailOnly = history.Files.Operations + 1;
        JoinPoint(World(103));
        history.Files.FailOnly = 0;
        // r1-m7 (b): H16 names the rename that failed.
        Assert.That(errors, Does.Contain($"History: ignored {tmp}: renaming it to {tmp.Substring(0, tmp.Length - ".tmp".Length)} failed: IOException."));
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
        Assert.That(SavedWorld(), Is.EqualTo(World(103)));
        var c = history.LastReport.Generation;
        Assert.That(c, Is.Not.Empty);
        return (tmp, b, c);
    }

    private static string Num(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // r3-n1: the listed ids, which begin with their numbers; the message of the Is.Unique checks on the numbers.
    private string Ids() => string.Join(", ", history.List().Select(g => g.Id));

    // R1 and R2. The clock does not move, so C's store computes the id of B's .tmp when it reuses the .tmp's number.
    // Before the fix it deleted the .tmp, a join point a start finishes (step 1), and wrote C under that id, and
    // usedBytes still counted the deleted .tmp, so the live server saw a fuller budget than a restarted one until a
    // restart. Now C gets the number after the .tmp's, the .tmp stays, the next store finishes it as B's generation, and
    // usedBytes follows the disk.
    [Test]
    public void ATmpTheRepairCannotRename_IsNotReplacedUnderItsId_AndIsCountedOnce()
    {
        var (tmp, b, c) = ATmpTheRepairCannotRename(3, () => { });
        var bId = tmp.Substring(0, tmp.Length - ".tmp".Length);
        var cIsB = c == bId;
        var tmpStays = Directory.Exists(Path.Combine(history.HistoryDir, tmp));
        var usedAfterC = history.UsedBytes;
        var diskAfterC = HistoryBytes();

        JoinPoint(World(104));
        Assert.Multiple(() =>
        {
            Assert.That(cIsB, Is.False, $"C is stored under the id of B's .tmp, {bId}");
            Assert.That(tmpStays, Is.True, "C's store deleted B's .tmp");
            Assert.That(usedAfterC, Is.EqualTo(diskAfterC), "usedBytes after C");
            Assert.That(info, Does.Contain($"History: finished the unfinished directory {tmp}."));
            Assert.That(Directory.Exists(Path.Combine(history.HistoryDir, bId)) ? WorldFilesOf(bId) : null, Is.EqualTo(b),
                $"generation {bId} after D");
            Assert.That(history.UsedBytes, Is.EqualTo(HistoryBytes()), "usedBytes after D");
            Assert.That(history.List().Select(g => g.Seq), Is.Unique, Ids());
        });
    }

    // R3. The clock moves, so C's store would reuse only the .tmp's number. C now gets the number after it, and when the
    // next store finishes the .tmp no two generations share a number.
    [Test]
    public void ATmpTheRepairCannotRename_KeepsItsNumber_SoNoTwoGenerationsShareOne()
    {
        MovingClock();
        var (tmp, _, c) = ATmpTheRepairCannotRename(3, Advance);
        var cSeq = history.List().Single(g => g.Id == c).Seq;

        Advance();
        JoinPoint(World(104));
        Assert.Multiple(() =>
        {
            Assert.That(cSeq, Is.EqualTo(GenerationId.SeqOfEntry(tmp) + 1), $"C's number ({c}, the .tmp {tmp})");
            Assert.That(info, Does.Contain($"History: finished the unfinished directory {tmp}."));
            Assert.That(history.List().Select(g => g.Seq), Is.Unique, Ids());
        });
    }

    // E1. saves lists C alone (keepRecent 1), and the owner writes restore.request with C's number by hand. D's store
    // finishes B's .tmp and E's store runs the tier pass. Before the fix C reused B's number, so after D the number
    // named B, E deleted C while the request stood, and the start restored B's world. Now the number names C throughout,
    // C stays and the start restores it.
    [Test]
    public void RequestByNumber_KeepsTheGenerationSavesListed_WhenAStaleTmpIsFinishedLater()
    {
        MovingClock();
        var (tmp, _, c) = ATmpTheRepairCannotRename(1, Advance);
        var listed = history.List().Single();
        Assert.That(listed.Id, Is.EqualTo(c));
        var number = Num(listed.Seq);
        File.WriteAllText(history.RequestPath, $"id = \"{number}\"\n");

        Advance();
        JoinPoint(World(104));
        var finished = info.Contains($"History: finished the unfinished directory {tmp}.");
        var afterD = history.Resolve(number)?.Id;
        Advance();
        JoinPoint(World(105));
        var afterE = history.Resolve(number)?.Id;
        var cKept = Directory.Exists(Path.Combine(history.HistoryDir, c));

        info.Clear();
        Generations.Start(dir.Path);
        Assert.Multiple(() =>
        {
            Assert.That(finished, Is.True, "D's store finishes B's .tmp");
            Assert.That(afterD, Is.EqualTo(c), $"\"{number}\" after D");
            Assert.That(afterE, Is.EqualTo(c), $"\"{number}\" after E");
            Assert.That(cKept, Is.True, "C, the generation the request named when it was written, is deleted while it stands");
            Assert.That(info, Does.Contain($"Rollback: applied generation {c}. The world is at tick 100."));
            Assert.That(SavedWorld(), Is.EqualTo(World(103)));
        });
    }

    // E2. The server stops with B's .tmp in place and saves listing C. A start with MP_RESTORE set to C's number
    // finishes the .tmp at step 1. Before the fix that made a second generation with C's number, and step 4 resolved
    // the number by index order. Now the number names C alone and the start restores C's world.
    [Test]
    public void MpRestoreByNumber_RestoresTheGenerationSavesListed_WhenTheStartFinishesAStaleTmp()
    {
        MovingClock();
        var (tmp, _, c) = ATmpTheRepairCannotRename(3, Advance);
        var cSeq = history.List().Single(g => g.Id == c).Seq;

        info.Clear();
        var started = Generations.Start(dir.Path, envRestore: Num(cSeq));
        Assert.Multiple(() =>
        {
            Assert.That(info, Does.Contain($"History: finished the unfinished directory {tmp}."));
            Assert.That(started.History.List().Count(g => g.Seq == cSeq), Is.EqualTo(1),
                string.Join(", ", started.History.List().Select(g => g.Id)));
            Assert.That(info, Does.Contain($"Rollback: applied generation {c}. The world is at tick 100."));
            Assert.That(SavedWorld(), Is.EqualTo(World(103)));
        });
    }

    // ---- m4 of i1-verify-code-r1.md and minors 2 and 3 of i1-verify-spec-r1.md: what the log says ----

    // m4. The next join point first finishes the write X left unfinished. That finish logs its own line and raises
    // history.repaired (as the start's H6 does); it does not log H1, which says a generation was written now. r1-m7 (a):
    // the line is an error line, as H6 is, the start's line for the same repair.
    [Test]
    public void FinishOfTheMarkedGeneration_LogsItsOwnLine_AndRaisesHistoryRepaired()
    {
        Players();
        history.Files.FailOnly = history.Files.Operations + StoreOps + 2;
        JoinPoint();
        history.Files.FailOnly = 0;
        var x = history.List().Single().Id;
        Assert.That(ReadMarker()?.Id, Is.EqualTo(x));

        JoinPoint(WorldB);

        Assert.That(errors, Does.Contain($"History: Saved/ was left unfinished by the join point at tick 100. Finished it from generation {x}."));
        Assert.That(info, Has.None.StartWith($"History: wrote generation {x} "));
        Assert.That(Of("history.repaired").Single().Data["generation"], Is.EqualTo(x));
        var y = history.List().Select(g => g.Id).Single(id => id != x);
        Assert.That(info, Has.Some.StartWith($"History: wrote generation {y} at tick 100 "));
        Assert.That(SavedWorld(), Is.EqualTo(WorldB));
    }

    private List<string> H7Lines() =>
        errors.Where(e => e.StartsWith("History: the join point at tick ") && e.Contains(" could not be stored: ")).ToList();

    // Minors 2 and 3. While the marker names X after a failed Saved/ write, H7 says that Saved/ is unfinished and a start
    // finishes it from X. When the next join point's finish of X fails and its store is then refused for room, H7 also
    // gives the error of that finish, which is what keeps the marker on X.
    [Test]
    public void H7_WhileTheMarkerNamesAGeneration_SaysSavedIsUnfinished_AndGivesTheFinishsError()
    {
        var x = MarkerNamesX_ThenAStoreFails();

        var h7 = H7Lines();
        Assert.That(h7, Has.Count.EqualTo(2));
        Assert.That(h7[0], Does.EndWith(
            $". Saved/ is unfinished: Saved/joinpoint.incomplete names generation {x}, and the next start finishes Saved/ from it. Trying again every 60 seconds."));
        Assert.That(h7[1], Does.StartWith("History: the join point at tick 100 could not be stored: the data volume has "));
        Assert.That(h7[1], Does.Contain(
            $". Saved/ is unfinished: Saved/joinpoint.incomplete names generation {x}, and finishing Saved/ from it failed: IOException: injected failure at operation "));
        Assert.That(h7[1], Does.EndWith(". Trying again every 60 seconds."));
        Assert.That(h7, Has.None.Contain("still holds the state before it"));
    }

    // Minor 3. When only the deletion of the marker fails, Saved/ already holds the new generation's world: H7 says so.
    [Test]
    public void H7_WhenOnlyTheMarkersDeletionFails_SaysSavedHoldsTheGeneration()
    {
        Players();
        JoinPoint();
        // A join point onto a Saved/ that already holds a join point's set: the store, the marker, the world files, the
        // word "applied" and, last, the deletion of the marker.
        var before = history.Files.Operations;
        JoinPoint(WorldB);
        var ops = history.Files.Operations - before;

        history.Files.FailOnly = history.Files.Operations + ops;
        JoinPoint(WorldA);
        history.Files.FailOnly = 0;
        var c = history.List().First().Id;

        Assert.That(ReadMarker(), Is.EqualTo(new MarkerState(MarkerForm.Named, MarkerWord.Applied, c)));
        Assert.That(H7Lines().Single(), Does.EndWith(
            $". Saved/ holds the world of generation {c}, and only Saved/joinpoint.incomplete is left, which the next start deletes. Trying again every 60 seconds."));
        Assert.That(SavedWorld(), Is.EqualTo(WorldA));
    }

    [Test]
    public void NewJoinPointDuringAPendingRetry_Wins()
    {
        Players();
        FailTheMarkerOnce();
        JoinPoint();
        Assert.That(history.HasPendingWrite, Is.True);
        JoinPoint(WorldB);
        Assert.That(history.HasPendingWrite, Is.False);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
        Assert.That(history.List(), Has.Count.EqualTo(2));
        Assert.That(SavedWorld(), Is.EqualTo(WorldB));
        Assert.That(File.Exists(Marker), Is.False);
    }

    [Test]
    public void PendingRetry_IsFinishedByHistory_AfterHistoryIsTurnedOff()
    {
        Players();
        FailTheMarkerOnce();
        JoinPoint();
        Settings(h => h with { Enabled = false });
        Assert.That(server.PersistCommandLogIfChanged(), Is.True);
        Assert.That(SavedWorld(), Is.EqualTo(WorldA));
        Assert.That(history.List(), Has.Count.EqualTo(1));
        Assert.That(File.Exists(Marker), Is.False);
    }

    [Test]
    public void NewJoinPointWithHistoryOff_DropsThePendingHistoryWrite()
    {
        Players();
        FailTheMarkerOnce();
        JoinPoint();
        Settings(h => h with { Enabled = false });
        JoinPoint(WorldB);
        Assert.That(history.HasPendingWrite, Is.False);
        Assert.That(server.PersistCommandLogIfChanged(), Is.True);
        Assert.That(SavedWorld(), Is.EqualTo(WorldB));
        Assert.That(history.List(), Has.Count.EqualTo(1));
        Assert.That(Directory.GetDirectories(history.HistoryDir), Has.Length.EqualTo(1));
    }

    [Test]
    public void FailureWithHistoryOff_IsRetriedThroughHistory_AfterItIsTurnedOn()
    {
        Players();
        Settings(h => h with { Enabled = false });
        Directory.Delete(Path.Combine(Saved, "maps"), true);
        File.WriteAllBytes(Path.Combine(Saved, "maps"), [1]);
        JoinPoint();
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        Assert.That(Of("joinpoint.failed"), Has.Exactly(1).Items);

        Settings(h => h with { Enabled = true });
        File.Delete(Path.Combine(Saved, "maps"));
        Assert.That(server.PersistCommandLogIfChanged(), Is.True);
        var g = history.List().Single();
        Assert.That(g.Issuer, Is.EqualTo(""));
        Assert.That(g.IssuerState, Is.EqualTo("unchecked"));
        Assert.That(Of("joinpoint.written").Single().Data["attempts"], Is.EqualTo("2"));
    }

    [Test]
    public void RetryAfterTwoFailures_ReportsAttemptsThree()
    {
        Players();
        history.FreeBytes = _ => MiB;
        JoinPoint();
        Assert.That(Of("joinpoint.failed").Single().Data["reason"], Is.Not.Empty);
        Assert.That(server.PersistCommandLogIfChanged(), Is.False);
        history.FreeBytes = _ => null;
        Assert.That(server.PersistCommandLogIfChanged(), Is.True);
        Assert.That(Of("joinpoint.written").Single().Data["attempts"], Is.EqualTo("3"));
        Assert.That(Of("joinpoint.failed"), Has.Exactly(1).Items);
    }

    [Test]
    public void RetryOfAStagedGeneration_CountsAsSuccess()
    {
        Players();
        history.FreeBytes = _ => 300 * MiB;
        FailTheMarkerOnce();
        JoinPoint();
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);
        Assert.That(errors, Has.None.Contain("is not kept as a generation"));

        Assert.That(server.worldData.RetryJoinPointWrite(100, "test"), Is.True);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.False);
        Assert.That(errors, Has.Some.Contain("is stored in Saved/ and is not kept as a generation: free space would fall"));
        Assert.That(Directory.GetDirectories(history.HistoryDir), Is.Empty);
        Assert.That(SavedWorld(), Is.EqualTo(WorldA));
    }

    [Test]
    public void DamagedPendingGeneration_IsWrittenAgainFromMemory()
    {
        Players();
        FailTheMarkerOnce();
        JoinPoint();
        var damaged = Directory.GetDirectories(history.HistoryDir).Single();
        var path = Path.Combine(damaged, "world.dat");
        var bytes = File.ReadAllBytes(path);
        bytes[0] ^= 0xFF;
        File.WriteAllBytes(path, bytes);

        server.gameTimer = 120;
        Assert.That(server.worldData.RetryJoinPointWrite(120, "test"), Is.True);
        var fresh = history.List().Single(g => g.Tick == 120);
        Assert.That(SavedWorldFiles(), Is.EqualTo(WorldFilesOf(fresh.Id)));
        Assert.That(SavedWorld(), Is.EqualTo(WorldA));
    }

    [Test]
    public void JoinPointFailed_IsRaisedOnce_NotOnFailedRetries()
    {
        Players();
        history.FreeBytes = _ => MiB;
        JoinPoint();
        server.PersistCommandLogIfChanged();
        server.PersistCommandLogIfChanged();
        Assert.That(Of("joinpoint.failed"), Has.Exactly(1).Items);
        Assert.That(Of("joinpoint.written"), Is.Empty);
    }

    [Test]
    public void H7_RepeatsAtMostEveryTenMinutes()
    {
        Players();
        var now = Worlds.Now;
        server.UtcNow = () => now;
        history.FreeBytes = _ => MiB;
        JoinPoint();
        server.gameTimer = 130;
        now = Worlds.Now.AddMinutes(9);
        server.PersistCommandLogIfChanged();
        now = Worlds.Now.AddMinutes(19);
        server.PersistCommandLogIfChanged();
        var h7 = errors.Where(e => e.StartsWith("History: the join point at tick ") && e.Contains("could not be stored")).ToList();
        Assert.That(h7, Has.Count.EqualTo(2));
        Assert.That(h7, Has.All.StartWith("History: the join point at tick 100 could not be stored"));
    }

    [Test]
    public void LowDisk_RaisesOnTheEdge()
    {
        Players();
        history.FreeBytes = _ => 400 * MiB;
        JoinPoint();
        JoinPoint(WorldB);
        Assert.That(errors.Count(e => e.StartsWith("History: the disk is low (400 MiB free, floor 512 MiB). Kept ")), Is.EqualTo(1));
        Assert.That(Of("history.low_disk").Single().Data["freeMiB"], Is.EqualTo("400"));

        history.FreeBytes = _ => 4096 * MiB;
        JoinPoint();
        history.FreeBytes = _ => 400 * MiB;
        JoinPoint(WorldA);
        Assert.That(Of("history.low_disk"), Has.Exactly(2).Items);
    }
}

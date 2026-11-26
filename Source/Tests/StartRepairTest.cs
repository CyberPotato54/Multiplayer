using System.IO.Compression;
using System.Text;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class StartRepairTest
{
    private TempDataDir dir = null!;
    private List<string> info = null!;
    private List<string> errors = null!;
    private StandaloneHistory prepared = null!;
    private string g = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        errors = [];
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        dir = new TempDataDir();
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private string SavedDir => Path.Combine(dir.Path, "Saved");
    private string SavedPath(string relative) => Path.Combine(SavedDir, relative.Replace('/', Path.DirectorySeparatorChar));
    private string HistoryPath(string name) => Path.Combine(dir.Path, "history", name);

    private void Prepare() => (prepared, g) = Generations.Prepare(dir.Path);

    private static Dictionary<string, byte[]> WorldFiles(string savedDir) =>
        Worlds.Snapshot(savedDir).Where(kv => GenerationSet.IsWorldFile(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);

    private Dictionary<string, byte[]> WorldFilesOfG() =>
        Worlds.Snapshot(HistoryPath(g)).Where(kv => GenerationSet.IsWorldFile(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);

    private void AssertSavedIsG()
    {
        var saved = WorldFiles(SavedDir);
        var gen = WorldFilesOfG();
        Assert.That(saved.Keys.OrderBy(k => k, StringComparer.Ordinal), Is.EqualTo(gen.Keys.OrderBy(k => k, StringComparer.Ordinal)));
        foreach (var (path, data) in gen) Assert.That(saved[path], Is.EqualTo(data), path);
    }

    // Saved/ half rewritten toward g: world.dat is g's, the maps are the old ones.
    private void HalfApply(MarkerWord word)
    {
        File.WriteAllBytes(SavedPath("world.dat"), [7]);
        prepared.WriteMarker(word, g);
    }

    private static void AssertSame(Dictionary<string, byte[]> expected, Dictionary<string, byte[]> actual)
    {
        Assert.That(actual.Keys.OrderBy(k => k, StringComparer.Ordinal), Is.EqualTo(expected.Keys.OrderBy(k => k, StringComparer.Ordinal)));
        foreach (var (path, data) in expected) Assert.That(actual[path], Is.EqualTo(data), path);
    }

    [Test]
    public void TmpGenerationWithoutMarker_IsDeleted_SavedUnchanged()
    {
        Prepare();
        var id = GenerationId.Format(40, Worlds.Now);
        Directory.CreateDirectory(HistoryPath(id + ".tmp"));
        File.WriteAllBytes(HistoryPath(id + ".tmp/world.dat"), [1]);
        var before = Worlds.Snapshot(SavedDir);

        Generations.Start(dir.Path);

        Assert.That(Directory.Exists(HistoryPath(id + ".tmp")), Is.False);
        Assert.That(info, Does.Contain($"History: deleted the unfinished directory {id}.tmp."));
        AssertSame(before, Worlds.Snapshot(SavedDir));
    }

    [Test]
    public void CommittedGenerationWithoutMarker_KeepsItAndLeavesSaved()
    {
        Prepare();
        var staged = Generations.Write(dir.Path, 30, Worlds.Now, staged: true);
        var before = Worlds.Snapshot(SavedDir);

        Generations.Start(dir.Path);

        Assert.That(Directory.Exists(HistoryPath(g)), Is.True);
        Assert.That(Directory.Exists(HistoryPath(staged)), Is.False);
        AssertSame(before, Worlds.Snapshot(SavedDir));
    }

    [Test]
    public void ApplyingMarker_FinishesFromTheGeneration()
    {
        Prepare();
        HalfApply(MarkerWord.Applying);

        var run = Generations.Start(dir.Path);

        AssertSavedIsG();
        Assert.That(File.Exists(run.History.MarkerPath), Is.False);
        Assert.That(errors, Does.Contain($"History: Saved/ was being rewritten when the server stopped. Finished it from generation {g}."));
        var repaired = run.History.StartEvents.Single(e => e.Kind == "history.repaired");
        Assert.That(repaired.Data["generation"], Is.EqualTo(g));
    }

    [Test]
    public void ApplyingMarker_SavedAlreadyEqual_ChangesNothingElse()
    {
        Prepare();
        Assert.That(prepared.Verify(g, out var files), Is.Null);
        prepared.WriteMarker(MarkerWord.Applying, g);
        prepared.WriteWorldFiles(files.Where(f => GenerationSet.IsWorldFile(f.Path)).ToList());
        File.WriteAllText(SavedPath("factions.toml"), "a = 2\n");

        Generations.Start(dir.Path);

        AssertSavedIsG();
        Assert.That(File.Exists(SavedPath(StandalonePersistence.IncompleteJoinPointMarker)), Is.False);
        Assert.That(File.ReadAllText(SavedPath("factions.toml")), Is.EqualTo("a = 2\n"));
    }

    [Test]
    public void ApplyingMarker_WriteFails_StopsWithH8_AndTheNextStartFinishes()
    {
        Prepare();
        HalfApply(MarkerWord.Applying);

        var ex = Assert.Throws<ServerStartException>(() => Generations.Start(dir.Path, failOnly: 1))!;
        Assert.That(ex.Message, Is.EqualTo(StandaloneHistory.H8(
            $"writing Saved/ from generation {g} failed: IOException: injected failure at operation 1")));
        Assert.That(File.Exists(SavedPath(StandalonePersistence.IncompleteJoinPointMarker)), Is.True);

        Generations.Start(dir.Path);

        AssertSavedIsG();
        Assert.That(errors, Does.Contain($"History: Saved/ was being rewritten when the server stopped. Finished it from generation {g}."));
    }

    [Test]
    public void RestoringMarker_FinishesTheRestore()
    {
        Prepare();
        HalfApply(MarkerWord.Restoring);
        File.WriteAllBytes(SavedPath("mapowners.toml"), [1, 2]);

        var run = Generations.Start(dir.Path);

        AssertSavedIsG();
        Assert.That(File.Exists(SavedPath("mapowners.toml")), Is.False);
        Assert.That(File.Exists(SavedPath(StandalonePersistence.IncompleteJoinPointMarker)), Is.False);
        Assert.That(File.ReadAllText(SavedPath("factions.toml")), Is.EqualTo("a = 1\n"));
        Assert.That(info, Does.Contain($"Rollback: applied generation {g}. The world is at tick 100."));
        var applied = run.History.StartEvents.Single(e => e.Kind == "rollback.applied");
        Assert.That(applied.Data["generation"], Is.EqualTo(g));
        Assert.That(applied.Data["tick"], Is.EqualTo("100"));
        Assert.That(applied.Data["prerestore"], Is.EqualTo(""));
    }

    [Test]
    public void AppliedMarker_IsDeleted_AndALeftoverStagedGenerationGoes()
    {
        Prepare();
        var staged = Generations.Write(dir.Path, 30, Worlds.Now, staged: true);
        prepared.WriteMarker(MarkerWord.Applying, g);
        prepared.Files.OverwriteMarkerWord(prepared.MarkerPath, MarkerWord.Applied);
        var before = Worlds.Snapshot(SavedDir);
        before.Remove(StandalonePersistence.IncompleteJoinPointMarker);

        Generations.Start(dir.Path);

        Assert.That(File.Exists(SavedPath(StandalonePersistence.IncompleteJoinPointMarker)), Is.False);
        Assert.That(Directory.Exists(HistoryPath(staged)), Is.False);
        AssertSame(before, Worlds.Snapshot(SavedDir));
    }

    [Test]
    public void ReliabilityMarker_WithoutRequest_StaysAndLoadIntoRefuses()
    {
        Prepare();
        File.WriteAllBytes(SavedPath(StandalonePersistence.IncompleteJoinPointMarker), BitConverter.GetBytes(100));

        var ex = Assert.Throws<InconsistentSavedException>(() => Generations.Start(dir.Path))!;

        Assert.That(ex.Message, Does.StartWith("Saved/joinpoint.incomplete exists"));
        Assert.That(File.Exists(SavedPath(StandalonePersistence.IncompleteJoinPointMarker)), Is.True);
    }

    [Test]
    public void CutBin_IsDeletedByAFinish_AndCopiedIntoAnAdoptedGeneration()
    {
        Prepare();
        File.WriteAllBytes(SavedPath("cut.bin"), new byte[8]);
        prepared.WriteMarker(MarkerWord.Applying, g);
        Generations.Start(dir.Path);
        Assert.That(File.Exists(SavedPath("cut.bin")), Is.False);

        using var other = new TempDataDir();
        var server = Worlds.Server(other.Path);
        Worlds.Seed(server);
        File.WriteAllBytes(Path.Combine(other.Path, "Saved", "cut.bin"), new byte[8]);
        var history = Generations.History(server, other.Path);
        history.AdoptIfUnknown(server.worldData);
        Assert.That(history.BaseGeneration, Is.Not.Null);
        Assert.That(history.Manifest(history.BaseGeneration!)!.Files.Select(f => f.Path), Does.Contain("cut.bin"));
    }

    [TestCase("unreadable")]
    [TestCase("missing")]
    [TestCase("damaged")]
    public void UnfinishableMarker_StopsWithH8_SavedAndSaveZipUntouched(string kind)
    {
        Prepare();
        File.WriteAllBytes(Path.Combine(dir.Path, "save.zip"), [9, 9, 9]);
        string reason;
        switch (kind)
        {
            case "unreadable":
                File.WriteAllBytes(SavedPath(StandalonePersistence.IncompleteJoinPointMarker), [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
                reason = "the marker is unreadable";
                break;
            case "missing":
                var absent = GenerationId.Format(99, Worlds.Now);
                File.WriteAllBytes(SavedPath(StandalonePersistence.IncompleteJoinPointMarker), GenerationMarker.Encode(MarkerWord.Applying, absent));
                reason = $"the marker names generation {absent}, which does not exist";
                break;
            default:
                prepared.WriteMarker(MarkerWord.Applying, g);
                File.WriteAllBytes(Path.Combine(HistoryPath(g), "world.dat"), [8]);
                reason = $"the marker names generation {g}, which fails its check: world.dat has another SHA-256";
                break;
        }
        var saved = Worlds.Snapshot(SavedDir);
        var zip = File.ReadAllBytes(Path.Combine(dir.Path, "save.zip"));

        var ex = Assert.Throws<ServerStartException>(() => Generations.Start(dir.Path))!;

        Assert.That(ex.Message, Is.EqualTo(StandaloneHistory.H8(reason)));
        AssertSame(saved, Worlds.Snapshot(SavedDir));
        Assert.That(File.ReadAllBytes(Path.Combine(dir.Path, "save.zip")), Is.EqualTo(zip));
    }

    [Test]
    public void NoWorld_WithGenerations_StopsWithH19_AndSaveZipIsNotUsed()
    {
        Prepare();
        File.WriteAllBytes(Path.Combine(dir.Path, "save.zip"), [9, 9, 9]);
        File.Delete(SavedPath("world.dat"));

        var ex = Assert.Throws<ServerStartException>(() => Generations.Start(dir.Path))!;

        Assert.That(ex.Message, Does.StartWith("History: Saved/ has no world and history/ holds 1 generations."));
        Assert.That(info.Any(l => l.Contains("Seeding")), Is.False);
        Assert.That(File.Exists(SavedPath("world.dat")), Is.False);
    }

    [Test]
    public void NoWorld_WithoutGenerations_SeedsAsToday()
    {
        using (var zip = ZipFile.Open(Path.Combine(dir.Path, "save.zip"), ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("world/000_save");
            using var stream = entry.Open();
            stream.Write([1, 2, 3], 0, 3);
        }

        Generations.Start(dir.Path);

        Assert.That(info.Any(l => l.StartsWith("Seeding Saved/ directory from")), Is.True);
        Assert.That(File.Exists(SavedPath("world.dat")), Is.True);
    }

    [Test]
    public void TmpDirectoryWithACommitFileThatVerifies_IsFinished()
    {
        Prepare();
        var id = Generations.Write(dir.Path, 40, Worlds.Now);
        Directory.Move(HistoryPath(id), HistoryPath(id + ".tmp"));

        var run = Generations.Start(dir.Path);

        Assert.That(info, Does.Contain($"History: finished the unfinished directory {id}.tmp."));
        Assert.That(Directory.Exists(HistoryPath(id)), Is.True);
        Assert.That(run.History.List().Select(i => i.Id), Does.Contain(id));
    }

    [Test]
    public void DelDirectory_IsDeleted()
    {
        Prepare();
        var id = GenerationId.Format(40, Worlds.Now);
        Directory.CreateDirectory(HistoryPath(id + ".del"));
        File.WriteAllBytes(HistoryPath(id + ".del/world.dat"), [1]);

        Generations.Start(dir.Path);

        Assert.That(Directory.Exists(HistoryPath(id + ".del")), Is.False);
        Assert.That(info, Does.Contain($"History: deleted the unfinished directory {id}.del."));
    }

    [Test]
    public void StrayTmpFilesInSaved_DoNotStopTheStart()
    {
        Prepare();
        File.WriteAllBytes(SavedPath("world.dat.tmp"), [1]);
        Directory.CreateDirectory(SavedPath("maps"));
        File.WriteAllBytes(SavedPath("maps/1.dat.tmp"), [1]);

        Assert.DoesNotThrow(() => Generations.Start(dir.Path));
    }

    [Test]
    public void Adopts_OnTheFirstStart_AfterASeed_AndAfterAHandRestore()
    {
        var seeded = Worlds.Server(dir.Path);
        Worlds.Seed(seeded);

        var first = Generations.Start(dir.Path);
        var id = GenerationId.Format(1, Worlds.Now.AddHours(1));
        Assert.That(info, Does.Contain($"History: Saved/ matches no stored generation. Kept it as generation {id} (adopted)."));
        Assert.That(first.History.BaseGeneration, Is.EqualTo(id));
        Assert.That(first.History.StartEvents.Single(e => e.Kind == "history.adopted").Data["generation"], Is.EqualTo(id));
        Assert.That(first.History.Manifest(id)!.Kind, Is.EqualTo("adopted"));
        Assert.That(first.History.Manifest(id)!.Issuer, Is.EqualTo(""));

        // A hand restore: Saved/ gets another world while history/ holds the generations of the first.
        info.Clear();
        File.WriteAllBytes(SavedPath("world.dat"), [42]);
        var second = Generations.Start(dir.Path);
        Assert.That(info.Count(l => l.StartsWith("History: Saved/ matches no stored generation. Kept it")), Is.EqualTo(1));
        Assert.That(second.History.BaseGeneration, Is.Not.EqualTo(id));
        Assert.That(second.History.StartEvents.Count(e => e.Kind == "history.adopted"), Is.EqualTo(1));
    }

    [Test]
    public void SavedWithoutSessionDat_IsAdoptedOnce()
    {
        var seeded = Worlds.Server(dir.Path);
        Worlds.Seed(seeded);
        File.Delete(SavedPath("session.dat"));

        var first = Generations.Start(dir.Path);
        var second = Generations.Start(dir.Path);

        Assert.That(info.Count(l => l.StartsWith("History: Saved/ matches no stored generation. Kept it")), Is.EqualTo(1));
        Assert.That(first.History.BaseGeneration, Is.Not.Null);
        Assert.That(second.History.BaseGeneration, Is.EqualTo(first.History.BaseGeneration));
        Assert.That(second.History.List().Count, Is.EqualTo(1));
    }

    [Test]
    public void NoAdoption_WhenTheBaseMatches()
    {
        var seeded = Worlds.Server(dir.Path);
        Worlds.Seed(seeded);
        var history = Generations.History(seeded, dir.Path);
        var stored = history.StoreJoinPoint(seeded.worldData, 100, new JoinPointMeta("dylan", "ok"));
        Assert.That(stored.Outcome, Is.EqualTo(JoinPointWrite.Kept));

        var run = Generations.Start(dir.Path);

        Assert.That(run.History.BaseGeneration, Is.EqualTo(stored.Id));
        Assert.That(run.History.List().Count, Is.EqualTo(1));
        Assert.That(info.Any(l => l.Contains("matches no stored generation")), Is.False);
    }

    [TestCase("size")]
    [TestCase("room")]
    public void Adoption_SkippedWithH23_OverTheSizeLimit_OrWithoutRoom(string kind)
    {
        var seeded = Worlds.Server(dir.Path);
        Worlds.Seed(seeded);
        if (kind == "size") File.WriteAllBytes(SavedPath("world.dat"), new byte[65 * HistoryLimits.MiB]);

        var run = Generations.Start(dir.Path, free: kind == "room" ? HistoryLimits.MiB : null);

        Assert.That(run.History.List(), Is.Empty);
        Assert.That(run.History.BaseGeneration, Is.Null);
        var line = errors.Single(l => l.StartsWith("History: Saved/ matches no stored generation and no copy was kept: "));
        if (kind == "size") Assert.That(line, Does.Match(@"it is [0-9]+ MiB, over the 64 MiB limit\.$"));
        else Assert.That(line, Does.Contain("the data volume has 1 MiB free and the write needs"));
    }

    [Test]
    public void InvalidGenerationDirectory_IsIgnored_AndCounted()
    {
        Prepare();
        var id = Generations.Write(dir.Path, 40, Worlds.Now, files: new Dictionary<string, byte[]> { ["world.dat"] = new byte[1000] });
        File.Delete(HistoryPath(id + "/" + GenerationManifest.FileName));

        var run = Generations.Start(dir.Path);

        Assert.That(errors, Does.Contain($"History: ignored {id}: generation.toml is missing."));
        Assert.That(run.History.List().Select(i => i.Id), Does.Not.Contain(id));
        Assert.That(run.History.UsedBytes, Is.GreaterThanOrEqualTo(1000));
    }
}

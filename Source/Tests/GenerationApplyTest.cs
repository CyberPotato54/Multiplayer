using System.Text;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class GenerationApplyTest
{
    private TempDataDir dir = null!;
    private TempDataDir otherDir = null!;
    private MultiplayerServer server = null!;
    private StandaloneHistory history = null!;
    private List<string> info = null!;
    private List<string> errors = null!;
    private string g = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        errors = [];
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;

        // The second world, in memory only: world [7], map 5 only.
        otherDir = new TempDataDir();
        var other = Worlds.Server(otherDir.Path);
        other.worldData.savedGame = [7];
        other.worldData.mapData.Clear();
        other.worldData.mapData[5] = [15];
        other.worldData.mapCmds.Clear();
        other.worldData.mapCmds[ScheduledCommand.Global] = [Worlds.Cmd(100)];
        other.worldData.mapCmds[5] = [];

        dir = new TempDataDir();
        server = Worlds.Server(dir.Path);
        Worlds.Seed(server);
        SavedFile("factions.toml", Encoding.UTF8.GetBytes("a = 1\n"));
        history = Generations.History(server, dir.Path);
        var result = history.StoreJoinPoint(other.worldData, 100, new JoinPointMeta("dylan", "ok"));
        Assert.That(result.Outcome, Is.EqualTo(JoinPointWrite.Kept));
        g = result.Id!;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
        otherDir.Dispose();
    }

    private string SavedDir => Path.Combine(dir.Path, "Saved");

    private string SavedPath(string relative) => Path.Combine(SavedDir, relative.Replace('/', Path.DirectorySeparatorChar));

    private string GenPath(string relative) =>
        Path.Combine(dir.Path, "history", g, relative.Replace('/', Path.DirectorySeparatorChar));

    private void SavedFile(string relative, byte[] data)
    {
        var path = SavedPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
    }

    private static List<string> WorldFiles(string savedDir) =>
        Worlds.Snapshot(savedDir).Keys.Where(GenerationSet.IsWorldFile).OrderBy(k => k, StringComparer.Ordinal).ToList();

    private List<string> WorldFilesOf(string id) =>
        history.Manifest(id)!.Files.Select(f => f.Path).Where(GenerationSet.IsWorldFile)
            .OrderBy(k => k, StringComparer.Ordinal).ToList();

    // The two forms of the apply as the product runs them, at start step 3 of a new start: the marker "applying <g>"
    // finishes a join point (world files only, H6), and "restoring <g> -" finishes a rollback that kept no restore point
    // (every file, H12). Each sets the word to applied, logs its lines and deletes the marker. (These tests called
    // ApplyFinish and ApplyRestore, which ended the marker before any line and which no product path called after the
    // design pass hist-sm; hardening round 4 removed them.)
    private void Finish(bool joinPoint)
    {
        history.WriteMarker(joinPoint ? MarkerWord.Applying : MarkerWord.Restoring, g, joinPoint ? null : "");
        Generations.History(server, dir.Path).PrepareForLoad(null);
    }

    [Test]
    public void JoinPointFinish_WritesWorldFiles_RemovesUnlistedWorldFiles_LeavesOtherFiles()
    {
        File.WriteAllText(SavedPath("factions.toml"), "a = 2\n");           // newer than G's copy
        File.WriteAllBytes(SavedPath("cut.bin"), new byte[8]);
        Finish(joinPoint: true);
        Assert.That(WorldFiles(SavedDir), Is.EqualTo(WorldFilesOf(g)));     // maps/0.dat, maps/3.dat, cut.bin gone
        Assert.That(File.ReadAllText(SavedPath("factions.toml")), Is.EqualTo("a = 2\n"));
        Assert.That(File.Exists(history.MarkerPath), Is.False);
        Assert.That(errors, Does.Contain($"History: Saved/ was being rewritten when the server stopped. Finished it from generation {g}."));
    }

    [Test]
    public void JoinPointFinish_ForgetsTheTickOfAnEarlierSetAside()
    {
        SavedFile("setaside.bin", new byte[8]);
        Finish(joinPoint: true);
        Assert.That(File.Exists(SavedPath("setaside.bin")), Is.False);
    }

    [Test]
    public void RollbackFinish_MakesListedFilesEqual_RemovesWalkableUnlisted_KeepsBadAndLarge()
    {
        File.WriteAllText(SavedPath("factions.toml"), "a = 2\n");
        SavedFile("mapowners.toml", [1]);
        SavedFile("world_cmds.dat.bad", [2]);
        SavedFile("big.bin", new byte[HistoryLimits.MiB + 1]);
        Finish(joinPoint: false);
        Assert.That(File.ReadAllText(SavedPath("factions.toml")), Is.EqualTo("a = 1\n"));
        Assert.That(File.Exists(SavedPath("mapowners.toml")), Is.False);
        Assert.That(File.Exists(SavedPath("world_cmds.dat.bad")), Is.True);
        Assert.That(File.Exists(SavedPath("big.bin")), Is.True);
        Assert.That(WorldFiles(SavedDir), Is.EqualTo(WorldFilesOf(g)));
        Assert.That(File.Exists(history.MarkerPath), Is.False);
        Assert.That(info, Does.Contain($"Rollback: applied generation {g}. The world is at tick 100."));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SecondApply_ChangesNothing(bool joinPoint)
    {
        Finish(joinPoint);
        var before = Worlds.Snapshot(SavedDir);
        Finish(joinPoint);
        Assert.That(Worlds.Snapshot(SavedDir), Is.EqualTo(before));
    }

    [TestCase("hash", "world.dat has another SHA-256")]
    [TestCase("size", "world.dat has 2 bytes and the manifest says 1")]
    [TestCase("missing", "maps/5.dat is missing")]
    [TestCase("dotdot", "path \"../x\" breaks the path rule")]
    [TestCase("absolute", "path \"/world.dat\" breaks the path rule")]
    [TestCase("files257", "it lists 257 files, more than 256")]
    public void Verify_RefusesADamagedGeneration_AndWritesNothing(string damage, string reason)
    {
        var tomlPath = GenPath(GenerationManifest.FileName);
        switch (damage)
        {
            case "hash": File.WriteAllBytes(GenPath("world.dat"), [8]); break;
            case "size": File.WriteAllBytes(GenPath("world.dat"), [7, 7]); break;
            case "missing": File.Delete(GenPath("maps/5.dat")); break;
            case "dotdot":
                File.WriteAllText(tomlPath, File.ReadAllText(tomlPath).Replace("path = \"world.dat\"", "path = \"../x\""));
                break;
            case "absolute":
                File.WriteAllText(tomlPath, File.ReadAllText(tomlPath).Replace("path = \"world.dat\"", "path = \"/world.dat\""));
                break;
            case "files257":
            {
                var m = history.Manifest(g)!;
                var many = Enumerable.Range(0, 257).Select(i => new ManifestFile($"f{i:D3}.dat", 1, m.Files[0].Sha256)).ToList();
                File.WriteAllBytes(tomlPath, new UTF8Encoding(false).GetBytes((m with { Files = many }).ToToml()));
                break;
            }
        }
        var before = Worlds.Snapshot(SavedDir);
        Assert.That(history.Verify(g, out var files), Is.EqualTo(reason));
        Assert.That(files, Is.Empty);
        Assert.That(Worlds.Snapshot(SavedDir), Is.EqualTo(before));
    }

    [Test]
    public void Verify_UnknownId_SaysItDoesNotExist()
    {
        Assert.That(history.Verify("000999-20261114T203015Z", out _),
            Is.EqualTo("generation 000999-20261114T203015Z does not exist"));
    }

    [Test]
    public void VerifyDirectory_ChecksATmpDirectoryByItsFinalName()
    {
        var tmp = Path.Combine(dir.Path, "history", g + ".tmp");
        Directory.Move(Path.Combine(dir.Path, "history", g), tmp);
        Assert.That(history.VerifyDirectory(tmp, g, out _), Is.Null);
        Assert.That(history.VerifyDirectory(tmp, "000999-20261114T203015Z", out _),
            Is.EqualTo($"id {g} differs from the directory name"));
    }

    [Test]
    public void Apply_CreatesAMissingSaved()
    {
        Directory.Delete(SavedDir, true);
        Finish(joinPoint: false);
        Assert.That(WorldFiles(SavedDir), Is.EqualTo(WorldFilesOf(g)));
        Assert.That(File.ReadAllText(SavedPath("factions.toml")), Is.EqualTo("a = 1\n"));
    }

    // Makes Saved/<relative> a directory with mode 000 and returns; skips on Windows and for users that bypass modes.
    private string UnreadableDir(string relative)
    {
        if (OperatingSystem.IsWindows())
            Assert.Ignore("Unix file modes only");
        var path = SavedPath(relative);
        Directory.CreateDirectory(path);
        File.SetUnixFileMode(path, UnixFileMode.None);
        try
        {
            Directory.GetFileSystemEntries(path);
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Assert.Ignore("this user bypasses file permissions (root?)");
        }
        catch (UnauthorizedAccessException)
        {
        }
        return path;
    }

    private static void Restore(string path) =>
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

    [TestCase(true)]
    [TestCase(false)]
    public void Apply_UnreadableForeignDirectory_StillApplies(bool joinPoint)
    {
        var foreign = UnreadableDir("foreign");
        try
        {
            File.WriteAllBytes(SavedPath("cut.bin"), new byte[8]);
            Finish(joinPoint);
            Restore(foreign);                                               // the snapshot helper lists every directory
            Assert.That(WorldFiles(SavedDir), Is.EqualTo(WorldFilesOf(g)));
            Assert.That(File.Exists(history.MarkerPath), Is.False);
        }
        finally { Restore(foreign); }
    }

    [Test]
    public void Apply_UnreadableDirectoryUnderMaps_StopsTheStartWithH8_AndKeepsTheMarker()
    {
        var sub = UnreadableDir("maps/sub");
        try
        {
            var e = Assert.Throws<ServerStartException>(() => Finish(joinPoint: true))!;
            Assert.That(e.Message, Does.StartWith($"History: Saved/ is unfinished and cannot be completed: writing Saved/ from generation {g} failed: IOException: Saved/maps/sub cannot be checked for stale world files: "));
            Assert.That(GenerationMarker.Decode(File.ReadAllBytes(history.MarkerPath)).Word, Is.EqualTo(MarkerWord.Applying));
        }
        finally { Restore(sub); }
    }

    [Test]
    public void LoadInto_AfterApply_CutsNothing()
    {
        Finish(joinPoint: true);
        errors.Clear();
        server.persistence!.LoadInto(server);
        Assert.That(errors.Where(e => e.StartsWith("Saved/")), Is.Empty);
        Assert.That(Worlds.Snapshot(SavedDir).Keys.Where(k => k.EndsWith(".bad")), Is.Empty);
    }

    [Test]
    public void EndMarker_InterruptedAfterTheOverwrite_LeavesTheWordApplied()
    {
        history.WriteMarker(MarkerWord.Applying, g);
        history.Files.FailFrom = history.Files.Operations + 2;               // the DeleteFile of EndMarker
        Assert.Throws<IOException>(() => history.EndMarker());
        var state = GenerationMarker.Decode(File.ReadAllBytes(history.MarkerPath));
        Assert.That(state, Is.EqualTo(new MarkerState(MarkerForm.Named, MarkerWord.Applied, g)));
    }
}

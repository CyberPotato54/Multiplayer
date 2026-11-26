using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class CrashPointTest
{
    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private static TempDataDir CopyOf(string path)
    {
        var copy = new TempDataDir();
        CopyDirectory(path, copy.Path);
        return copy;
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
        foreach (var sub in Directory.GetDirectories(from)) CopyDirectory(sub, Path.Combine(to, Path.GetFileName(sub)));
    }

    private static int Operations(Func<Generations.StartRun> start) => start().History.Files.Operations;

    private static Dictionary<string, string> WorldFiles(string dir) =>
        Worlds.Snapshot(Path.Combine(dir, "Saved")).Where(kv => GenerationSet.IsWorldFile(kv.Key))
            .ToDictionary(kv => kv.Key, kv => Convert.ToHexString(kv.Value));

    private static Dictionary<string, string> WorldFilesOf(string dir, string id) =>
        Worlds.Snapshot(Path.Combine(dir, "history", id)).Where(kv => GenerationSet.IsWorldFile(kv.Key))
            .ToDictionary(kv => kv.Key, kv => Convert.ToHexString(kv.Value));

    // Saved/ partly g's (world.dat), the rest old, marker "applying g", a cut.bin of the old world.
    private static string PrepareHalfFinishedJoinPoint(string dir)
    {
        var (history, g) = Generations.Prepare(dir);
        File.WriteAllBytes(Path.Combine(dir, "Saved", "world.dat"), [7]);
        File.WriteAllBytes(Path.Combine(dir, "Saved", "cut.bin"), new byte[8]);
        history.WriteMarker(MarkerWord.Applying, g);
        return g;
    }

    [Test]
    public void FinishSweep()
    {
        using var fixture = new TempDataDir();
        var g = PrepareHalfFinishedJoinPoint(fixture.Path);
        int n;
        using (var probe = CopyOf(fixture.Path)) n = Operations(() => Generations.Start(probe.Path));
        Assert.That(n, Is.GreaterThan(3));

        for (var k = 1; k <= n; k++)
        {
            using var dir = CopyOf(fixture.Path);
            try { Generations.Start(dir.Path, failFrom: k); }
            catch (ServerStartException) { }
            Generations.Start(dir.Path);
            Assert.That(WorldFiles(dir.Path), Is.EqualTo(WorldFilesOf(dir.Path, g)), $"k = {k}");
            Assert.That(File.Exists(Path.Combine(dir.Path, "Saved", "joinpoint.incomplete")), Is.False, $"k = {k}");
        }
    }

    [Test]
    public void RestoreSweep()
    {
        using var fixture = new TempDataDir();
        const string t = "000136-20261114T200015Z";
        Generations.Write(fixture.Path, 136, Worlds.Now.AddMinutes(-30), tick: 90, files: new Dictionary<string, byte[]>
        {
            ["world.dat"] = [7], ["session.dat"] = [], ["world_cmds.dat"] = new byte[4], ["state.bin"] = BitConverter.GetBytes(90),
        });
        Worlds.Seed(Worlds.Server(fixture.Path));
        File.WriteAllText(Path.Combine(fixture.Path, "restore.request"), "id = \"136\"\n");
        var saved = WorldFiles(fixture.Path);

        int n;
        using (var probe = CopyOf(fixture.Path)) n = Operations(() => Generations.Start(probe.Path, utc: Worlds.Now.AddHours(1)));
        Assert.That(n, Is.GreaterThan(3));

        for (var k = 1; k <= n; k++)
        {
            using var dir = CopyOf(fixture.Path);
            try { Generations.Start(dir.Path, failFrom: k, utc: Worlds.Now.AddHours(1)); }
            catch (ServerStartException) { }
            Generations.Start(dir.Path, utc: Worlds.Now.AddHours(2));

            Assert.That(WorldFiles(dir.Path), Is.EqualTo(WorldFilesOf(dir.Path, t)), $"k = {k}");
            var copies = Directory.GetDirectories(Path.Combine(dir.Path, "history"))
                .Select(Path.GetFileName).Where(name => GenerationId.Pattern.IsMatch(name!))
                .Where(name => GenerationManifest.TryParse(File.ReadAllText(Path.Combine(dir.Path, "history", name!, "generation.toml")),
                    name!, out var m, out _) && m!.Kind == "prerestore").ToList();
            Assert.That(copies, Has.Count.EqualTo(1), $"k = {k}");
            Assert.That(WorldFilesOf(dir.Path, copies[0]!), Is.EqualTo(saved), $"k = {k}");
            Assert.That(File.Exists(Path.Combine(dir.Path, "restore.request")), Is.False, $"k = {k}");

            var snapshot = Worlds.Snapshot(dir.Path);
            Generations.Start(dir.Path, utc: Worlds.Now.AddHours(2));
            var after = Worlds.Snapshot(dir.Path);
            Assert.That(after.Keys.OrderBy(x => x, StringComparer.Ordinal), Is.EqualTo(snapshot.Keys.OrderBy(x => x, StringComparer.Ordinal)), $"k = {k}");
            foreach (var (path, data) in snapshot) Assert.That(after[path], Is.EqualTo(data), $"k = {k} {path}");
        }
    }

    // ---- Join points (Task 8) ----

    private sealed record JoinPointRun(MultiplayerServer Server, ServerPlayer Issuer);

    private static JoinPointRun SweepServer(string dir, long? free)
    {
        var server = Worlds.WithHistory(dir, free);
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        return new JoinPointRun(server, alice);
    }

    private static void RunJoinPoint(JoinPointRun run) =>
        Worlds.JoinPoint(run.Server, run.Issuer, [20, 21, 22], (0, [30]));

    private static readonly long Staging = 300 * HistoryLimits.MiB;

    // The world files of Saved/ before the join point (Before) and after a clean one (New), and the operations of the
    // clean write.
    private static (Dictionary<string, string> Before, Dictionary<string, string> New, int Operations) Reference(long? free)
    {
        using var before = new TempDataDir();
        SweepServer(before.Path, free);
        using var clean = new TempDataDir();
        var run = SweepServer(clean.Path, free);
        RunJoinPoint(run);
        return (WorldFiles(before.Path), WorldFiles(clean.Path), run.Server.history!.Files.Operations);
    }

    private static void AssertSane(string dir, Dictionary<string, string> before, Dictionary<string, string> @new,
        List<string> errors, int k)
    {
        var world = WorldFiles(dir);
        Assert.That(world, Is.EqualTo(before).Or.EqualTo(@new), $"k = {k}");
        Assert.That(errors, Has.None.StartsWith("Saved/"), $"k = {k}");
        Assert.That(Directory.GetFiles(dir, "*.bad", SearchOption.AllDirectories), Is.Empty, $"k = {k}");
        var history = Path.Combine(dir, "history");
        if (!Directory.Exists(history)) return;
        foreach (var entry in Directory.GetFileSystemEntries(history))
        {
            Assert.That(entry, Does.Not.EndWith(".tmp").And.Not.EndWith(".del"), $"k = {k}");
            var toml = Path.Combine(entry, "generation.toml");
            if (File.Exists(toml)) Assert.That(File.ReadAllText(toml), Does.Not.Contain("staged = true"), $"k = {k}");
        }
    }

    private static void JoinPointSweepOf(long? free)
    {
        var (before, @new, n) = Reference(free);
        Assert.That(n, Is.GreaterThan(5));
        var errors = new List<string>();
        ServerLog.error = errors.Add;
        for (var k = 1; k <= n; k++)
        {
            errors.Clear();
            using var dir = new TempDataDir();
            var run = SweepServer(dir.Path, free);
            run.Server.history!.Files.FailFrom = k;
            RunJoinPoint(run);
            MultiplayerServer.instance = null;
            Generations.Start(dir.Path, free: free);
            AssertSane(dir.Path, before, @new, errors, k);
        }
    }

    [Test]
    public void JoinPointSweep() => JoinPointSweepOf(null);

    [Test]
    public void StagedSweep() => JoinPointSweepOf(Staging);

    [Test]
    public void RetrySweep()
    {
        var (_, _, n) = Reference(null);
        using var referenceDir = new TempDataDir();
        var reference = SweepServer(referenceDir.Path, null);
        RunJoinPoint(reference);
        reference.Server.PersistCommandLogIfChanged();
        var expected = WorldFiles(referenceDir.Path);

        for (var k = 1; k <= n; k++)
        {
            using var dir = new TempDataDir();
            var run = SweepServer(dir.Path, null);
            run.Server.history!.Files.FailFrom = k;
            RunJoinPoint(run);
            run.Server.history.Files.FailFrom = 0;
            run.Server.PersistCommandLogIfChanged();
            Assert.That(WorldFiles(dir.Path), Is.EqualTo(expected), $"k = {k}");
            Assert.That(run.Server.worldData.JoinPointWriteFailed, Is.False, $"k = {k}");
        }
    }
}

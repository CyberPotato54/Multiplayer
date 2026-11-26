using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Multiplayer.Common;

namespace Tests;

/// <summary>
/// Finding I1 of the Plan 2 review, swept. Sequences of one to three attempts, each drawn from five kinds (a join point,
/// the 60 second retry, a command log save's retry, a join point with a new map set, a restart through
/// Generations.Start), run with each fault in turn on each attempt: none, FailOnly k and FailFrom k for every file
/// operation k that the attempt makes without a fault from the same state. After every step: (1) while
/// Saved/joinpoint.incomplete names a generation, that generation exists and verifies; (2) a start of a copy of the data
/// directory does not stop and loads one whole world, the one the marker or Saved/ holds, and never an older one than
/// after the step before; (3) without a live marker, Saved/ holds one whole world; (4) liveness (probes F1 and F2 of
/// i1-verify-probe-r1.md): from the state after the step, without a restart, at most two fault-free attempts store a join
/// point, both as two 60 second retries (when a write is unfinished) and as two new join points. Stored means no write
/// is pending, no marker is live and Saved/ holds the world in memory whole. The exception the product allows, a disk
/// too full for any world (rule 1 fails even after the room run because history/ holds only generations the room rule
/// may not take, a generation a live marker names whose finish fails, or directories that are not generations), cannot
/// arise here: KeepDaily is 0, no attempt makes a prerestore generation or a foreign directory, a fault-free finish
/// succeeds, and Capacity holds two worlds once history/ is empty. So (4) is asserted without that exception. A run whose
/// fault stopped its last start has no server; only a restart goes on from there, and (2) already started a copy of it.
/// The bound. A one-attempt prefix is extended when its write is unfinished: the marker is live, the join point waits
/// for its retry, or a fault stopped the start. A two-attempt prefix is extended only when the marker is live. No prefix
/// is extended when an earlier one reached the same state (Run.State). From a state with no live marker a single attempt
/// cannot break (1) to (3): Saved/ is written only under a marker, and the deletions before an attempt's own marker are
/// its store's repair and its room run. The room run then has no marked generation to take, and the repair deletes only
/// what a start would also finish or delete (*.del, a *.tmp, a staged generation), never the generation a marker names.
/// So the third attempt is run where it matters. (4) is checked once per state that a step reaches (Run.State).
/// </summary>
[TestFixture]
public class MarkerFaultSweepTest
{
    public enum Mode
    {
        // Retention keeps one recent generation; free space unknown.
        Off,
        // As Off, and the volume holds Saved/, history/ and Capacity bytes more: rule 1 passes with no generation in
        // history/ and needs one deleted while one is there, which is the case where only X can make room.
        Room,
    }

    public enum Attempt { JoinPoint, Retry60, LogSaveRetry, NewJoinPoint, Restart }

    private const int MaxAttempts = 3;
    private const int WorldBytes = 8 * 1024;
    private const long Capacity = HistoryLimits.WriteHeadroomBytes + 5 * WorldBytes / 2;

    private static readonly Attempt[] Attempts = Enum.GetValues<Attempt>();

    private readonly record struct Fault(char Type, int K)
    {
        public static readonly Fault None = new('n', 0);
        public override string ToString() => Type switch { 'o' => $"FailOnly {K}", 'f' => $"FailFrom {K}", _ => "no fault" };
    }

    private sealed record Step(Attempt Attempt, Fault Fault)
    {
        public override string ToString() => $"{Attempt} ({Fault})";
    }

    private sealed record Prefix(IReadOnlyList<Step> Steps, int LastStart);

    private sealed record Outcome(string? Loaded, string? Failure);

    private readonly Dictionary<string, Outcome> checkedDisks = new(StringComparer.Ordinal);
    private readonly HashSet<string> liveChecked = new(StringComparer.Ordinal);
    private readonly int[] storedAfter = new int[3];
    private int cases;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        checkedDisks.Clear();
        liveChecked.Clear();
        Array.Clear(storedAfter);
        cases = 0;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    [TestCase(Mode.Off)]
    [TestCase(Mode.Room)]
    public void EverySequenceOfUpToThreeAttempts_KeepsTheMarkersGenerationWhole(Mode mode)
    {
        var watch = Stopwatch.StartNew();
        var reached = new HashSet<string>(StringComparer.Ordinal);
        var frontier = new List<Prefix> { new(Array.Empty<Step>(), 0) };
        var perDepth = new List<int>();
        for (var depth = 1; depth <= MaxAttempts; depth++)
        {
            var next = new List<Prefix>();
            foreach (var prefix in frontier)
                foreach (var attempt in Attempts)
                {
                    var n = RunCase(mode, prefix, new Step(attempt, Fault.None), depth, reached, next);
                    for (var k = 1; k <= n; k++)
                    {
                        RunCase(mode, prefix, new Step(attempt, new Fault('o', k)), depth, reached, next);
                        RunCase(mode, prefix, new Step(attempt, new Fault('f', k)), depth, reached, next);
                    }
                }
            perDepth.Add(cases - perDepth.Sum());
            frontier = next;
        }
        TestContext.Out.WriteLine($"{mode}: {cases} cases ({string.Join(" + ", perDepth)} by length), " +
                                  $"{reached.Count} prefixes extended, {checkedDisks.Count} distinct data directories " +
                                  $"started, liveness checked in {liveChecked.Count} states ({storedAfter[1]} sequences " +
                                  $"stored a join point at the first attempt, {storedAfter[2]} at the second), " +
                                  $"{watch.Elapsed.TotalSeconds:F1} s");
    }

    // Probe F4 of i1-verify-probe-r1.md (S4). Generations.Start arms its faults for that start only. A start that a
    // fault does not stop (here the adoption of the sweep's first state fails at operation 1 and is logged as H23)
    // returns its history with no fault armed, so the next join point, which has none, is stored.
    [Test]
    public void GenerationsStart_ReturnsTheHistoryWithNoFaultArmed()
    {
        var dir = NewDir();
        try
        {
            Worlds.WithHistory(dir);
            MultiplayerServer.instance = null;
            var started = Generations.Start(dir, failFrom: 1, utc: Worlds.Now);
            Assert.That(started.History.List(), Is.Empty, "the adoption failed");
            Assert.That(started.History.Files.FailFrom, Is.Zero, "FailFrom after the start");
            Assert.That(started.History.Files.FailOnly, Is.Zero, "FailOnly after the start");

            started.Server.history = started.History;
            var alice = TestServers.AddPlayingPlayer(started.Server, "alice");
            started.Server.gameTimer += 10;
            Worlds.JoinPoint(started.Server, alice, [9, 9, 9], (0, [39]));
            Assert.That(started.Server.worldData.JoinPointWriteFailed, Is.False, "the next join point");
            Assert.That(started.History.List(), Has.Count.EqualTo(1));
        }
        finally
        {
            MultiplayerServer.instance = null;
            Directory.Delete(dir, true);
        }
    }

    // Replays the prefix, runs the step, checks. Returns the file operations the step made.
    private int RunCase(Mode mode, Prefix prefix, Step step, int depth, HashSet<string> reached, List<Prefix> next)
    {
        cases++;
        var steps = prefix.Steps.Append(step).ToList();
        var path = $"[{mode}] {string.Join(", ", steps)}";
        using var run = new Run(mode);
        foreach (var s in prefix.Steps) run.Do(s);
        int ops;
        try { ops = run.Do(step); }
        catch (Exception e) when (e is not AssertionException)
        {
            Assert.Fail($"{path}: the attempt threw {e}");
            throw;
        }
        var loaded = Check(run, prefix.LastStart, path);
        var state = run.State();
        if (depth < MaxAttempts && (depth == 1 ? run.Unfinished() : run.MarkerIsLive()) && reached.Add(state))
            next.Add(new Prefix(steps, loaded));
        CheckLiveness(mode, run, steps, state, path);
        return ops;
    }

    // (4). The join points run on this run; the retries, when a write is unfinished, on a second replay of the steps.
    private void CheckLiveness(Mode mode, Run run, IReadOnlyList<Step> steps, string state, string path)
    {
        if (!run.Up || !liveChecked.Add(state)) return;
        var unfinished = run.Unfinished();
        Live(run, Attempt.JoinPoint, path);
        if (!unfinished) return;
        using var again = new Run(mode);
        foreach (var s in steps) again.Do(s);
        Live(again, Attempt.Retry60, path);
    }

    private void Live(Run run, Attempt attempt, string path)
    {
        for (var i = 1; i <= 2; i++)
        {
            run.Do(new Step(attempt, Fault.None));
            if (!run.Stored()) continue;
            storedAfter[i]++;
            return;
        }
        Assert.Fail($"{path}: (4) two fault-free attempts of {attempt} stored no join point. State: {run.State()}");
    }

    private int Check(Run run, int lastStart, string path)
    {
        var disk = DiskSignature(run.Dir);
        if (!checkedDisks.TryGetValue(disk, out var outcome))
        {
            outcome = CheckDisk(run);
            checkedDisks[disk] = outcome;
        }
        if (outcome.Failure != null) Assert.Fail($"{path}: {outcome.Failure}");
        var j = run.Worlds.IndexOf(outcome.Loaded!);
        if (j < 0) Assert.Fail($"{path}: (2) a start loads a world that no attempt made");
        if (j < lastStart) Assert.Fail($"{path}: (2) a start loads world {j}, older than world {lastStart} after the step before");
        return j;
    }

    private static Outcome Fail(string reason) => new(null, reason);

    private static Outcome CheckDisk(Run run)
    {
        var saved = Path.Combine(run.Dir, "Saved");
        var marker = Path.Combine(saved, StandalonePersistence.IncompleteJoinPointMarker);
        string? expected = null;
        if (File.Exists(marker))
        {
            var m = GenerationMarker.Decode(File.ReadAllBytes(marker));
            if (m.Form != MarkerForm.Named) return Fail($"(1) the marker is in the form {m.Form}");
            if (m.Word != MarkerWord.Applied)
            {
                var generation = Path.Combine(run.Dir, "history", m.Id!);
                if (!Directory.Exists(generation)) return Fail($"(1) the marker names {m.Id}, which does not exist");
                var why = run.Verify(generation, m.Id!, out var files);
                if (why != null) return Fail($"(1) the marker names {m.Id}, which fails its check: {why}");
                expected = Key(files.ToDictionary(f => f.Path, f => f.Data));
            }
        }
        if (expected == null)
        {
            var problem = WholeSaved(saved, out expected);
            if (problem != null) return Fail($"(3) Saved/ has no live marker and {problem}");
        }

        var copy = NewDir();
        var instance = MultiplayerServer.instance;
        try
        {
            CopyDirectory(run.Dir, copy);
            var started = Generations.Start(copy, utc: Worlds.Now, settings: run.Settings);
            var loaded = KeyOf(started.Server.worldData);
            if (loaded != expected) return Fail("(2) a start loads another world than the marker or Saved/ holds");
            if (File.Exists(Path.Combine(copy, "Saved", StandalonePersistence.IncompleteJoinPointMarker)))
                return Fail("(2) a start leaves the marker");
            return new Outcome(loaded, null);
        }
        catch (Exception e)
        {
            return Fail($"(2) a start throws {e.GetType().Name}: {e.Message}");
        }
        finally
        {
            MultiplayerServer.instance = instance;
            Directory.Delete(copy, true);
        }
    }

    // Null when Saved/ holds one whole world, whose key is set; else what is wrong.
    private static string? WholeSaved(string saved, out string? key)
    {
        key = null;
        var files = Worlds.Snapshot(saved).Where(kv => GenerationSet.IsWorldFile(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var required in new[] { "world.dat", "session.dat", "world_cmds.dat", "state.bin" })
            if (!files.ContainsKey(required)) return $"no {required}";
        if (files.ContainsKey("cut.bin")) return "a cut.bin";
        foreach (var path in files.Keys.Where(p => p.EndsWith("_cmds.dat", StringComparison.Ordinal) && p.StartsWith("maps/", StringComparison.Ordinal)))
            if (!files.ContainsKey(path.Replace("_cmds.dat", ".dat"))) return $"{path} without its map save";
        key = Key(files);
        return null;
    }

    // ---- World keys: the base files that a join point replaces together ----

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data))[..16];

    private static string Key(byte[] world, byte[] session, IEnumerable<KeyValuePair<int, byte[]>> maps) =>
        $"{Hash(world)}/{Hash(session)}/" + string.Join(",", maps.OrderBy(m => m.Key).Select(m => $"{m.Key}:{Hash(m.Value)}"));

    private static string KeyOf(WorldData data) =>
        Key(data.savedGame ?? [], data.sessionData ?? [], data.mapData);

    // From world files by their relative path.
    private static string Key(IReadOnlyDictionary<string, byte[]> files)
    {
        var maps = new Dictionary<int, byte[]>();
        foreach (var (path, data) in files)
        {
            if (!path.StartsWith("maps/", StringComparison.Ordinal) || !path.EndsWith(".dat", StringComparison.Ordinal) ||
                path.EndsWith("_cmds.dat", StringComparison.Ordinal)) continue;
            if (int.TryParse(path["maps/".Length..^".dat".Length], out var id)) maps[id] = data;
        }
        return Key(files.TryGetValue("world.dat", out var w) ? w : [], files.TryGetValue("session.dat", out var s) ? s : [], maps);
    }

    // ---- Directories: on tmpfs when there is one, since every write is flushed ----

    private static string NewDir()
    {
        var root = Directory.Exists("/dev/shm") ? "/dev/shm" : Path.GetTempPath();
        var dir = Path.Combine(root, "mp-sweep-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
        foreach (var sub in Directory.GetDirectories(from)) CopyDirectory(sub, Path.Combine(to, Path.GetFileName(sub)));
    }

    private static string Relative(string root, string path) =>
        path.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length + 1).Replace(Path.DirectorySeparatorChar, '/');

    private static string DiskSignature(string dir)
    {
        var sb = new StringBuilder();
        foreach (var d in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories).Select(p => Relative(dir, p))
                     .OrderBy(p => p, StringComparer.Ordinal))
            sb.Append("d ").Append(d).Append('\n');
        foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
            sb.Append("f ").Append(Relative(dir, f)).Append(' ').Append(Hash(File.ReadAllBytes(f))).Append('\n');
        return Hash(Encoding.UTF8.GetBytes(sb.ToString()));
    }

    private static long HistoryBytes(string dataDir)
    {
        var history = Path.Combine(dataDir, "history");
        return Directory.Exists(history)
            ? new DirectoryInfo(history).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
            : 0;
    }

    // ---- One run: a data directory and the server on it ----

    private sealed class Run : IDisposable
    {
        public readonly string Dir;
        public readonly HistorySettings Settings;
        public readonly List<string> Worlds = new();
        private readonly Mode mode;
        private MultiplayerServer? server;
        private StandaloneHistory? history;
        private ServerPlayer? alice;
        private int joinPoints;

        public Run(Mode mode)
        {
            this.mode = mode;
            Dir = NewDir();
            var s = Tests.Worlds.WithHistory(Dir);
            HistoryTestSettings.Change(s, h => h with
            {
                History = h.History with { KeepRecent = 1, KeepHourly = 0, KeepDaily = 0, MinFreeMiB = 0 },
            });
            Settings = HistorySettings.Of(s);
            Attach(s, s.history!);
            Worlds.Add(KeyOf(s.worldData));
        }

        public void Dispose()
        {
            MultiplayerServer.instance = null;
            try { Directory.Delete(Dir, true); }
            catch (IOException) { }
        }

        private long? Free(string dataDir) => mode == Mode.Room ? Capacity - HistoryBytes(dataDir) : null;

        private void Attach(MultiplayerServer s, StandaloneHistory h)
        {
            server = s;
            history = h;
            s.history = h;
            h.FreeBytes = Free;
            alice = TestServers.AddPlayingPlayer(s, "alice");
        }

        public string? Verify(string path, string id, out IReadOnlyList<GenerationSet.Entry> files)
        {
            var instance = MultiplayerServer.instance;
            try { return new StandaloneHistory(server ?? TestServers.Standalone(), Dir).VerifyDirectory(path, id, out files); }
            finally { MultiplayerServer.instance = instance; }
        }

        // Runs one attempt with the fault armed relative to its first file operation, and only that fault: a step
        // without one runs with none armed. Returns the file operations the attempt made.
        public int Do(Step step)
        {
            if (step.Attempt == Attempt.Restart) return Restart(step.Fault);
            if (server == null) return 0; // a fault stopped the last start: nothing runs until a restart
            var files = history!.Files;
            files.FailOnly = 0;
            files.FailFrom = 0;
            var before = files.Operations;
            if (step.Fault.Type == 'o') files.FailOnly = before + step.Fault.K;
            if (step.Fault.Type == 'f') files.FailFrom = before + step.Fault.K;
            try
            {
                switch (step.Attempt)
                {
                    case Attempt.JoinPoint:
                        JoinPoint(newMaps: false);
                        break;
                    case Attempt.NewJoinPoint:
                        JoinPoint(newMaps: true);
                        break;
                    case Attempt.Retry60:
                        server.gameTimer += 10;
                        server.worldData.mapCmds[ScheduledCommand.Global].Add(Tests.Worlds.Cmd(server.gameTimer));
                        server.MarkCommandLogChanged();
                        server.PersistCommandLogIfChanged();
                        break;
                    case Attempt.LogSaveRetry:
                        server.PersistCommandLog("last player left");
                        break;
                }
            }
            finally
            {
                files.FailOnly = 0;
                files.FailFrom = 0;
            }
            return files.Operations - before;
        }

        // A join point at the next tick. Its world is new; the new map set swaps map 0 for map 1.
        private void JoinPoint(bool newMaps)
        {
            joinPoints++;
            server!.gameTimer += 10;
            var world = new byte[WorldBytes];
            Array.Fill(world, (byte)(100 + joinPoints));
            world[0] = newMaps ? (byte)1 : (byte)0;
            var map = newMaps ? (1, new[] { (byte)(60 + joinPoints) }) : (0, new[] { (byte)(30 + joinPoints) });
            Tests.Worlds.JoinPoint(server, alice!, world, map);
            var key = KeyOf(server.worldData);
            if (!Worlds.Contains(key)) Worlds.Add(key);
        }

        // The server stops without a save (as a crash or a kill) and starts again on the data directory.
        private int Restart(Fault fault)
        {
            server = null;
            history = null;
            alice = null;
            MultiplayerServer.instance = null;
            Generations.StartRun started;
            try
            {
                started = Generations.Start(Dir, failFrom: fault.Type == 'f' ? fault.K : 0,
                    failOnly: fault.Type == 'o' ? fault.K : 0, utc: Tests.Worlds.Now, settings: Settings, freeBytes: Free);
            }
            catch (Exception) when (fault.Type != 'n')
            {
                return 0; // the fault stopped the start; the server stays down
            }
            Attach(started.Server, started.History);
            var key = KeyOf(started.Server.worldData);
            if (!Worlds.Contains(key)) Assert.Fail("the restart loaded a world that no attempt made");
            return started.History.Files.Operations;
        }

        // True when Saved/joinpoint.incomplete names a generation that Saved/ is becoming (applying or restoring).
        public bool MarkerIsLive()
        {
            var path = Path.Combine(Dir, "Saved", StandalonePersistence.IncompleteJoinPointMarker);
            return File.Exists(path) && GenerationMarker.Decode(File.ReadAllBytes(path)) is
                { Form: MarkerForm.Named, Word: not MarkerWord.Applied };
        }

        // A write is unfinished: the marker is live, the last join point still has to be written (a retry is due), or
        // a fault stopped the last start.
        public bool Unfinished() =>
            MarkerIsLive() || server == null || server.worldData.JoinPointWriteFailed;

        // False when a fault stopped the last start.
        public bool Up => server != null;

        // A join point is stored: none is pending, no marker is live and Saved/ holds the world in memory whole.
        public bool Stored() =>
            server != null && !server.worldData.JoinPointWriteFailed && !MarkerIsLive() &&
            WholeSaved(Path.Combine(Dir, "Saved"), out var key) == null && key == KeyOf(server.worldData);

        // The state that decides how later attempts run, as the bound compares it. It leaves out what only changes
        // bytes or log lines: command files and state.bin (their size moves B by tens of bytes, inside every margin),
        // the tick, attempt counters and log flags. While a marker is live it leaves out the world files of Saved/ too:
        // every later path rewrites all of them from a generation before the marker goes (a start, the finish before a
        // store, an apply), and nothing reads them before that. A history/*.tmp directory counts only by name and
        // whether it is complete (its generation.toml written); a *.del one by name.
        public string State()
        {
            var sb = new StringBuilder();
            var live = MarkerIsLive();
            foreach (var (path, data) in Tests.Worlds.Snapshot(Path.Combine(Dir, "Saved")).OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (GenerationSet.IsWorldFile(path) && live) continue;
                sb.Append("s ").Append(path);
                if (!IsLog(path)) sb.Append(' ').Append(Hash(data));
                sb.Append('\n');
            }
            var historyDir = Path.Combine(Dir, "history");
            if (Directory.Exists(historyDir))
                foreach (var dir in Directory.GetDirectories(historyDir).OrderBy(d => d, StringComparer.Ordinal))
                {
                    var name = Path.GetFileName(dir);
                    var toml = Path.Combine(dir, GenerationManifest.FileName);
                    sb.Append("h ").Append(name);
                    if (name.EndsWith(".tmp", StringComparison.Ordinal)) sb.Append(File.Exists(toml) ? " complete" : " partial");
                    else if (!name.EndsWith(".del", StringComparison.Ordinal))
                    {
                        GenerationManifest.TryParse(File.Exists(toml) ? File.ReadAllText(toml) : "", name, out var m, out var why);
                        sb.Append(' ').Append(m == null ? why : $"{m.Kind} {m.Staged}");
                        foreach (var (path, data) in Tests.Worlds.Snapshot(dir).OrderBy(kv => kv.Key, StringComparer.Ordinal))
                            if (path != GenerationManifest.FileName && !IsLog(path))
                                sb.Append(' ').Append(path).Append(':').Append(Hash(data));
                    }
                    sb.Append('\n');
                }
            sb.Append(string.Join(",", Worlds)).Append('|').Append(joinPoints);
            if (server == null) return sb.Append("|down").ToString();
            var pending = typeof(StandaloneHistory).GetField("pending", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(history);
            var pendingText = pending == null
                ? "none"
                : $"{pending.GetType().GetProperty("Generation")!.GetValue(pending)} {pending.GetType().GetProperty("Staged")!.GetValue(pending)}";
            var nextSeq = typeof(StandaloneHistory).GetField("nextSeq", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(history);
            sb.Append('|').Append(KeyOf(server.worldData)).Append('|').Append(server.worldData.JoinPointWriteFailed)
                .Append("|pending ").Append(pendingText).Append("|next ").Append(nextSeq)
                .Append("|base ").Append(history!.BaseGeneration)
                .Append("|index ").Append(string.Join(",", history.List().Select(g => g.Id)));
            return sb.ToString();
        }

        private static bool IsLog(string path) =>
            path == "state.bin" || path.EndsWith("_cmds.dat", StringComparison.Ordinal);
    }
}

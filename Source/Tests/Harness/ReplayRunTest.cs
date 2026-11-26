using System.IO.Compression;
using System.Text.Json;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class ReplayRunTest
{
    private RigFixture f = null!;

    [SetUp]
    public void SetUp()
    {
        f = new RigFixture { DefaultDigestLine = false };
    }

    [TearDown]
    public void TearDown() => f.Dispose();

    private static ReplayRequest Request(bool same = false, bool localise = true, LaunchMode mode = LaunchMode.Batch) =>
        new("plain", SameProcess: same, Localise: localise, Mode: mode);

    private static string L0(int t, string w = "7") => $"t={t} w={t}:{w} m0={t}:9 ids={t}:20";

    private static string L1(int t, string things = "1") => $"s t={t} m0.things={things}";

    // A trusted replay-h2 verdict may sit beside the run under runs/, so the run is the folder that is not it.
    private string Dir => Directory.GetDirectories(Path.Combine(f.Root, "runs"))
        .Single(d => !Path.GetFileName(d).StartsWith("20260101", StringComparison.Ordinal));

    private JsonElement Verdict()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "verdict.json")));
        return doc.RootElement.Clone();
    }

    private string[] Findings() =>
        Verdict().GetProperty("findings").EnumerateArray().Select(e => e.GetString()!).ToArray();

    private void Lines(string role, int from, int to, Func<int, string>? make = null)
    {
        for (var t = from; t <= to; t++) f.WriteDigest(role, (make ?? (x => L0(x)))(t));
    }

    private void Boot(string role) => f.Write(role, "boot version=" + RigFixture.Version + " mode=batch");

    /// Runs script(role, startNumber) when a role's process starts; start 1 is the first run, 2 is the rerun.
    private void Script(Action<string, int> script)
    {
        foreach (var role in new[] { "a", "b" })
        {
            var r = role;
            f.OnStart(r, () => script(r, f.Starts(r)));
        }
    }

    /// The step event of each tick step in the role's first-run plan (step n is the line's place among the `when`
    /// lines), as the game writes them.
    private void StepEvents(string role)
    {
        var plan = Path.Combine(Dir, role, "harness", "plan.txt");
        var n = 0;
        foreach (var line in File.ReadAllLines(plan).Where(l => l.StartsWith("when ", StringComparison.Ordinal)))
        {
            n++;
            var m = System.Text.RegularExpressions.Regex.Match(line, @"^when tick == (\d+) do (\w+)");
            if (m.Success && m.Groups[2].Value != "quit")
                f.Write(role, $"step n={n} verb={m.Groups[2].Value} ok=true tick={m.Groups[1].Value}");
        }
    }

    /// A skip event for each tick step of the role's first-run plan, as the hook writes when its timer jumped past it.
    private void SkipEvents(string role)
    {
        var plan = Path.Combine(Dir, role, "harness", "plan.txt");
        var n = 0;
        foreach (var line in File.ReadAllLines(plan).Where(l => l.StartsWith("when ", StringComparison.Ordinal)))
        {
            n++;
            var m = System.Text.RegularExpressions.Regex.Match(line, @"^when tick == (\d+) do (\w+)");
            if (m.Success && m.Groups[2].Value != "quit")
                f.Write(role, $"skip n={n} verb={m.Groups[2].Value} tick={m.Groups[1].Value} timer=99999");
        }
    }

    private void Finish(string role, bool markEnd = true)
    {
        if (markEnd) StepEvents(role);
        if (markEnd) f.Write(role, "mark name=end timer=18044");
        f.Write(role, "errors");
        f.Write(role, "done");
        f.Game(role)!.Exit(0);
    }

    private string BuildSeed(string name, string rwVersion = "1.6.4871 rev590", int end = 44)
    {
        var path = f.Layout.SeedZip(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var info = ReplayInfo.Write(new ReplayInfo
        {
            name = "Harness", playerFaction = 0, multifaction = false, asyncTime = false, rwVersion = rwVersion,
            sections = [new ReplaySection(end, end)]
        });
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, bytes) in new[] { ("info", info), ("world/000_save", new byte[] { 1 }) })
        {
            using var s = zip.CreateEntry(entry).Open();
            s.Write(bytes, 0, bytes.Length);
        }

        return path;
    }

    private static string PlanLines(Plan plan) =>
        string.Join("\n", PlanText.Format(plan).Split('\n').Where(l => l.StartsWith("when ", StringComparison.Ordinal)));

    // The plan.

    [Test]
    public void PlanFor_TwoProcesses_IsReplayThenMarkThenQuit()
    {
        var run = Path.Combine("runs", "r");
        var plan = ReplayRun.PlanFor("a", run, Request(), null);

        var h = RunLayout.HarnessDir(run, "a");
        var zip = Path.Combine(run, "a", "input.zip");
        plan.DigestPath.Should().Be(Path.Combine(h, "digest.log"));
        plan.Sample.Should().Be(600);
        PlanText.Format(plan).Should().Contain($"digest = {Path.Combine(h, "digest.log")}").And.Contain("sample = 600");
        PlanLines(plan).Should().Be(string.Join("\n",
            $"when menu do replay {zip} 18000 3", "when playing do mark end", "when playing do quit"));
    }

    [Test]
    public void PlanFor_SameProcess_ReplaysTwiceIntoTwoFiles()
    {
        var run = Path.Combine("runs", "r");
        var plan = ReplayRun.PlanFor("a", run, Request(same: true), null);

        var h = RunLayout.HarnessDir(run, "a");
        var zip = Path.Combine(run, "a", "input.zip");
        plan.DigestPath.Should().EndWith("digest-1.log");
        PlanLines(plan).Should().Be(string.Join("\n",
            $"when menu do replay {zip} 18000 3",
            $"when playing do replay {zip} 18000 3 {Path.Combine(h, "digest-2.log")}",
            "when playing do mark end", "when playing do quit"));
    }

    [Test]
    public void PlanFor_Rerun_SamplesEveryTickAndQuitsAtTheDifference()
    {
        var plan = ReplayRun.PlanFor("b", Path.Combine("runs", "r", "rerun"), Request(), 700);

        plan.Sample.Should().Be(1);
        PlanText.Format(plan).Should().Contain("sample = 1").And.Contain("when tick == 700 do quit");
        PlanLines(plan).Should().NotContain("mark end");
    }

    [Test]
    public void PlannedMinutes_FollowsG66()
    {
        ReplayRun.PlannedMinutes(Request(), 44).Should().Be(9);
        ReplayRun.PlannedMinutes(Request(same: true), 44).Should().Be(15);
        ReplayRun.PlannedMinutes(Request(), 9000).Should().Be(11);
    }

    // The input.

    [Test]
    public void Resolve_SeedName_Zip_AndSavedDirectory()
    {
        using var fx = new SavedFixture();
        var zip = fx.BuildReplayZip();
        var saved = fx.SeedSaved(zip);
        BuildSeed("two");

        var seed = ReplayRun.Resolve(f.Layout, "two");
        var asZip = ReplayRun.Resolve(f.Layout, zip);
        var asSaved = ReplayRun.Resolve(f.Layout, saved);

        seed.Kind.Should().Be("seed");
        seed.Path.Should().Be(f.Layout.SeedZip("two"));
        asZip.Kind.Should().Be("zip");
        asZip.Info.sections[^1].end.Should().Be(1200);
        asSaved.Kind.Should().Be("saved");
        var run = Path.Combine(fx.Dir, "run");
        Directory.CreateDirectory(run);
        var made = ReplayRun.Materialize(asSaved, run);
        made.Should().Be(Path.Combine(run, "input.zip"));
        using (var opened = ZipFile.OpenRead(made))
        {
            opened.GetEntry("info").Should().NotBeNull();
            opened.GetEntry("world/000_save").Should().NotBeNull();
        }

        ReplayRun.LogEnd(asSaved.Info).Should().Be(1200);
        File.Exists(ReplayRun.Materialize(seed, run)).Should().BeTrue();
    }

    [Test]
    public void Resolve_UnknownInput_Throws()
    {
        var act = () => ReplayRun.Resolve(f.Layout, "nope");

        act.Should().Throw<ArgumentException>().WithMessage("no seed, zip or Saved directory named nope");
    }

    [Test]
    public void Resolve_HistoryGeneration_IsASavedInput()
    {
        using var fx = new SavedFixture();
        var saved = fx.SeedSaved(fx.BuildReplayZip());
        var generation = fx.In(Path.Combine("history", "0003-x"));
        CopyTree(saved, generation);
        File.WriteAllText(Path.Combine(generation, "generation.toml"), "");

        var input = ReplayRun.Resolve(f.Layout, generation);

        input.Kind.Should().Be("saved");
        var run = fx.In("run");
        Directory.CreateDirectory(run);
        File.Exists(ReplayRun.Materialize(input, run)).Should().BeTrue();
    }

    private static void CopyTree(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(source)) CopyTree(dir, Path.Combine(target, Path.GetFileName(dir)));
    }

    [Test]
    public void Resolve_DesyncZip_IsRefused()
    {
        using var fx = new SavedFixture();
        var path = fx.In("Desync-1.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using var s = zip.CreateEntry("replay.rwmts").Open();
            s.WriteByte(1);
        }

        var act = () => ReplayRun.Resolve(f.Layout, path);

        act.Should().Throw<ArgumentException>()
            .WithMessage($"{path} holds no replay info: a desync zip is no replay input");
    }

    [Test]
    public void Resolve_SeedNameMustBePlain()
    {
        File.Copy(f.Layout.SeedZip("plain"), Path.Combine(f.Root, "seed.zip"));

        foreach (var name in new[] { "..", "a:b" })
        {
            var n = name;
            var act = () => ReplayRun.Resolve(f.Layout, n);
            act.Should().Throw<ArgumentException>().WithMessage($"no seed, zip or Saved directory named {n}");
        }
    }

    // The runs.

    [Test]
    public void Run_TwoProcesses_PassesOnEqualDigests()
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            Finish(role);
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(0);

        var v = Verdict();
        v.GetProperty("result").GetString().Should().Be("pass");
        v.GetProperty("digest").GetProperty("comparedTicks").GetInt32().Should().Be(17);
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt")).Should().Contain("input=plain").And.Contain("kind=seed");
        File.Exists(Path.Combine(f.RunDir, "a", "input.zip")).Should().BeTrue();
        File.Exists(Path.Combine(f.RunDir, "b", "input.zip")).Should().BeTrue();
        f.Runner.Starts.Select(s => s.Args).Should()
            .OnlyContain(a => !a.Any(x => x.StartsWith("-connect=", StringComparison.Ordinal)));
        Directory.GetDirectories(f.RunDir).Select(Path.GetFileName).Should().NotContain("rerun");
    }

    [Test]
    public void Run_TwoProcesses_DesyncsAndRerunsToLocalise()
    {
        Script((role, start) =>
        {
            Boot(role);
            if (start == 1)
                Lines(role, 44, 60, t => role == "b" && t == 50 ? L0(t, "8") : L0(t));
            else
            {
                Lines(role, 44, 50);
                Lines(role, 44, 50, t => L1(t, role == "b" && t == 50 ? "2" : "1"));
                Finish(role, false);
            }
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(1);

        var v = Verdict();
        v.GetProperty("result").GetString().Should().Be("desync");
        v.GetProperty("reason").GetString().Should().Be("digest");
        var findings = Findings();
        findings.Should().Contain(x => x.StartsWith("first run: tick 50 level 0 w:", StringComparison.Ordinal));
        findings.Should().Contain(x => x.StartsWith("rerun: tick 50 level 1 m0.things:", StringComparison.Ordinal));
        var plan = File.ReadAllText(Path.Combine(f.RunDir, "rerun", "a", "harness", "plan.txt"));
        plan.Should().Contain("sample = 1").And.Contain("when tick == 50 do quit");
        File.Exists(Path.Combine(f.RunDir, "evidence", "rerun", "a", "digest.log")).Should().BeTrue();
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt")).Split('\n').Count(l => l.StartsWith("registry=", StringComparison.Ordinal))
            .Should().Be(1);
    }

    [Test]
    public void Run_RerunGuard_IgnoresTheFirstPhasesKilledGamesStillListedWithNoImage()
    {
        Script((role, start) =>
        {
            Boot(role);
            if (start == 1)
            {
                Lines(role, 44, 60, t => role == "b" && t == 50 ? L0(t, "8") : L0(t));
                f.Table.Processes.Add(new ProcessInfo(f.Game(role)!.Id, "RimWorldWin64", null, null));
            }
            else
            {
                Lines(role, 44, 50);
                Lines(role, 44, 50, t => L1(t, role == "b" && t == 50 ? "2" : "1"));
                Finish(role, false);
            }
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(1);

        Findings().Should().NotContain(x => x.StartsWith("rerun refused", StringComparison.Ordinal));
        f.Starts("a").Should().Be(2);
        f.Starts("b").Should().Be(2);
    }

    [Test]
    public void Run_FirstDiffThatMoves_IsNamed()
    {
        Script((role, start) =>
        {
            Boot(role);
            if (start == 1) Lines(role, 44, 60, t => role == "b" && t == 50 ? L0(t, "8") : L0(t));
            else Lines(role, 44, 48, t => role == "b" && t == 48 ? L0(t, "9") : L0(t));
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(1);

        Findings().Should().Contain("the first difference moved from tick 50 to tick 48");
        Findings().Should().Contain(x => x.StartsWith("rerun: tick 48 level 0 w:", StringComparison.Ordinal));
    }

    [Test]
    public void Run_RerunWithoutDifference_IsNamed()
    {
        Script((role, start) =>
        {
            Boot(role);
            if (start == 1) Lines(role, 44, 60, t => role == "b" && t == 50 ? L0(t, "8") : L0(t));
            else
            {
                Lines(role, 44, 50);
                Finish(role, false);
            }
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(1);

        Verdict().GetProperty("reason").GetString().Should().Be("digest");
        Findings().Should().Contain(
            "the rerun showed no difference up to tick 50: the first difference did not reproduce");
    }

    [Test]
    public void Run_RerunQuitAtD_IsNoReplayMissing()
    {
        Script((role, start) =>
        {
            Boot(role);
            if (start == 1) Lines(role, 44, 60, t => role == "b" && t == 50 ? L0(t, "8") : L0(t));
            else
            {
                Lines(role, 44, 50);
                Finish(role, false);
            }
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(1);

        Verdict().GetProperty("reason").GetString().Should().Be("digest");
        Findings().Should().NotContain(x => x.Contains("replay-missing") || x.Contains("never ran tick step"));
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt")).Split('\n').Count(l => l.StartsWith("registry=", StringComparison.Ordinal))
            .Should().Be(1);
    }

    [Test]
    public void Run_RerunEndedWithoutAResult_IsNamed()
    {
        Script((role, start) =>
        {
            Boot(role);
            if (start == 1) Lines(role, 44, 60, t => role == "b" && t == 50 ? L0(t, "8") : L0(t));
            else f.Game(role)!.Exit(1);
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(1);

        Findings().Should().Contain(x => x.StartsWith("rerun ended without a result: ", StringComparison.Ordinal));
    }

    [Test]
    public void Run_RerunRefusedByTheGuard_KeepsTheDesync()
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60, t => role == "b" && t == 50 ? L0(t, "8") : L0(t));
            if (role == "b") File.WriteAllText(f.Layout.BusyPath, "");
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(1);

        Verdict().GetProperty("reason").GetString().Should().Be("digest");
        Findings().Should().Contain(x => x.StartsWith("rerun refused: BUSY exists", StringComparison.Ordinal));
        f.Starts("a").Should().Be(1);
        f.Starts("b").Should().Be(1);
    }

    [Test]
    public void Run_NoLocalise_SkipsTheRerun()
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60, t => role == "b" && t == 50 ? L0(t, "8") : L0(t));
        });

        ReplayRun.Run(f.Context, Request(localise: false)).Should().Be(1);

        Directory.Exists(Path.Combine(f.RunDir, "rerun")).Should().BeFalse();
        f.Starts("a").Should().Be(1);
    }

    [Test]
    public void Run_SameProcess_ComparesThePasses()
    {
        f.OnStart("a", () =>
        {
            Boot("a");
            var h = Path.GetDirectoryName(f.DigestPath("a"))!;
            Directory.CreateDirectory(h);
            File.WriteAllLines(Path.Combine(h, "digest-1.log"), Enumerable.Range(44, 10).Select(t => L0(t)));
            File.WriteAllLines(Path.Combine(h, "digest-2.log"),
                Enumerable.Range(44, 10).Select(t => t == 45 ? L0(t, "8") : L0(t)));
        });

        ReplayRun.Run(f.Context, Request(same: true)).Should().Be(1);

        Verdict().GetProperty("reason").GetString().Should().Be("digest");
        f.Starts("b").Should().Be(0);
        Directory.GetDirectories(f.RunDir).Select(Path.GetFileName).Should().NotContain("rerun");
        f.RunDir.Should().EndWith("-replay-same");
    }

    [Test]
    public void Run_ErrorsWhenAnInstanceDoesNotReachTheEnd()
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 50);
            Finish(role, markEnd: role == "a");
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(3);

        var v = Verdict();
        v.GetProperty("result").GetString().Should().Be("error");
        v.GetProperty("reason").GetString().Should().Be("replay-missing");
        v.GetProperty("detail").GetString().Should().Be("b: the replay did not reach its end");
    }

    [Test]
    public void Run_EqualRunsWithNoTickCompared_AreDigestMissing()
    {
        Script((role, start) =>
        {
            Boot(role);
            Finish(role);
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(2);

        Verdict().GetProperty("reason").GetString().Should().Be("digest-missing");
    }

    [Test]
    public void Run_StopsAtOnceWhenTheOwnersGameAppears()
    {
        var image = Path.Combine(f.SteamGame, "RimWorldWin64.exe");
        DateTime? seen = null;
        f.When(() => f.Starts("a") > 0 && f.Starts("b") > 0, () =>
        {
            f.Table.Processes.Add(new ProcessInfo(99, "RimWorldWin64", image, f.Clock.UtcNow));
            seen = f.Clock.UtcNow;
            f.Prefs.Values["Screenmanager Resolution Width_h182942802"] = 1424;
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(2);

        f.Game("a")!.Killed.Should().BeTrue();
        f.Game("b")!.Killed.Should().BeTrue();
        (f.Clock.UtcNow - seen!.Value).Should().BeLessThan(TimeSpan.FromSeconds(3));
        Verdict().GetProperty("reason").GetString().Should().Be("owners-game");
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt"))
            .Should().Contain("registry=restored 1 values; the owner's game ran during the run");
    }

    [Test]
    public void Run_Windowed_IsRefusedOutsideTheOwnerWindow()
    {
        ReplayRun.Run(f.Context, Request(mode: LaunchMode.Windowed)).Should().Be(4);

        f.Out.ToString().Should().Contain("a windowed run needs the owner window (none)");
        f.Starts("a").Should().Be(0);
    }

    [Test]
    public void Run_UsesTheCopyOfTheSeedsGameVersion()
    {
        BuildSeed("old");
        File.WriteAllText(Path.Combine(f.SteamGame, "Version.txt"), "1.6.4900 rev600\n");
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 50);
            Finish(role);
        });

        ReplayRun.Run(f.Context, new ReplayRequest("old")).Should().Be(0);
    }

    // Heavy mode.

    private static ReplayRequest Heavy(int? saveEvery = null, int? reloadEvery = null, int? dense = null,
        int? roundtrip = null) => new("plain", SaveEvery: saveEvery, ReloadEvery: reloadEvery, Dense: dense,
        Roundtrip: roundtrip);

    private static string[] TickLines(Plan plan) =>
        PlanLines(plan).Split('\n').Where(l => l.StartsWith("when tick ==", StringComparison.Ordinal)).ToArray();

    private void WriteFile(string relative, string text)
    {
        var path = Path.Combine(Dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void WriteSave(string role, string name, params string[] lines) =>
        WriteFile(Path.Combine(role, "harness", name), string.Join("\n", lines) + "\n");

    private void WriteTrustedH2() =>
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(f.Root, "runs", "20260101-000000-replay-h2")).FullName,
                "verdict.json"),
            "{\"schema\":2,\"scenario\":\"replay-h2\",\"result\":\"pass\",\"build\":{\"mod\":\"abc1234\"}}");

    [Test]
    public void Schedule_EveryKFromTheLogEnd()
    {
        ReplayRun.Schedule(44, 1800, 600, null).Should().Equal(644, 1244);
        ReplayRun.Schedule(44, 1801, 600, null).Should().Equal(644, 1244, 1844);
    }

    [Test]
    public void Schedule_DenseIsTwentyTicksAroundT()
    {
        ReplayRun.Schedule(44, 18000, 600, 1000).Should().Equal(Enumerable.Range(990, 20));
        ReplayRun.Schedule(44, 1000, 600, 1040).Should().Equal(Enumerable.Range(1030, 14));
    }

    [Test]
    public void PlanFor_SaveEvery_PutsSavehashOnAOnly()
    {
        var run = Path.Combine("runs", "r");

        TickLines(ReplayRun.PlanFor("a", run, Heavy(saveEvery: 6000), null, 44)).Should()
            .Equal("when tick == 6044 do savehash", "when tick == 12044 do savehash");
        TickLines(ReplayRun.PlanFor("b", run, Heavy(saveEvery: 6000), null, 44)).Should().BeEmpty();
    }

    [Test]
    public void PlanFor_SaveEvery_WhoseLastSaveIsTheEndTick_HashesThatTickOnce()
    {
        // ticks 1801 from the log end 44 end at timer 1844, which is also the third save of --save-every 600.
        var request = Heavy(saveEvery: 600) with { Ticks = 1801 };
        var plan = ReplayRun.PlanFor("a", Path.Combine("runs", "r"), request, null, 44);

        TickLines(plan).Should().Equal("when tick == 644 do savehash", "when tick == 1244 do savehash",
            "when tick == 1844 do savehash");
        var act = () => PlanParser.Parse(PlanText.Format(plan));
        act.Should().NotThrow();
    }

    [Test]
    public void PlanFor_ReloadEvery_PutsReloadOnAOnly()
    {
        var run = Path.Combine("runs", "r");

        TickLines(ReplayRun.PlanFor("a", run, Heavy(reloadEvery: 6000), null, 44)).Should()
            .Equal("when tick == 6044 do reload", "when tick == 12044 do reload",
                "when tick == 18043 do savehash xml");
        TickLines(ReplayRun.PlanFor("b", run, Heavy(reloadEvery: 6000), null, 44)).Should()
            .Equal("when tick == 18043 do savehash xml");
    }

    [Test]
    public void PlanFor_TwoProcesses_HashesTheLastTickOnBothSides()
    {
        var run = Path.Combine("runs", "r");

        foreach (var role in new[] { "a", "b" })
            TickLines(ReplayRun.PlanFor(role, run, Request(), null, 44)).Should()
                .Equal("when tick == 18043 do savehash xml");
    }

    [Test]
    public void PlanFor_Roundtrip_IsOneProcessWithOneTickStep()
    {
        var plan = ReplayRun.PlanFor("a", Path.Combine("runs", "r"), Heavy(roundtrip: 6044), null, 44);

        TickLines(plan).Should().Equal("when tick == 6044 do roundtrip xml");
    }

    [Test]
    public void PlannedMinutes_HeavyAddsTenSecondsPerSave()
    {
        ReplayRun.PlannedMinutes(Heavy(reloadEvery: 600), 44).Should().Be(14);
        ReplayRun.PlannedMinutes(Heavy(roundtrip: 6044), 44).Should().Be(10);
    }

    [Test]
    public void Run_H2_PassIsRecordedAsReplayH2()
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            Finish(role);
        });

        ReplayRun.Run(f.Context, Heavy(saveEvery: 600)).Should().Be(0);

        Verdict().GetProperty("result").GetString().Should().Be("pass");
        Verdict().GetProperty("scenario").GetString().Should().Be("replay-h2");
        Dir.Should().EndWith("-replay-h2");
        File.ReadAllText(Path.Combine(Dir, "a", "harness", "plan.txt")).Should().Contain("when tick == 600 do savehash");
        File.ReadAllText(Path.Combine(Dir, "b", "harness", "plan.txt")).Should().NotContain("savehash");
    }

    [TestCase("reload", "replay-h1")]
    [TestCase("roundtrip", "replay-h3")]
    public void Run_H1AndH3_AreNamedInFolderAndVerdict(string mode, string scenario)
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            if (mode == "roundtrip")
            {
                WriteSave(role, "save-6044-before.sha", "world/grid 22");
                WriteSave(role, "save-6044-after.sha", "world/grid 22");
            }

            Finish(role);
        });

        var request = mode == "reload" ? Heavy(reloadEvery: 600) : Heavy(roundtrip: 6044);
        ReplayRun.Run(f.Context, request).Should().Be(0);

        Verdict().GetProperty("scenario").GetString().Should().Be(scenario);
        Dir.Should().EndWith("-" + scenario);
        if (mode == "roundtrip") f.Starts("b").Should().Be(0);
    }

    [Test]
    public void Run_H3_DifferentSavesAreARoundtripDesync()
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            WriteSave(role, "save-6044-before.sha", "game/info 11", "world/grid 22");
            WriteSave(role, "save-6044-after.sha", "game/info 11", "world/grid 99");
            Finish(role);
        });

        ReplayRun.Run(f.Context, Heavy(roundtrip: 6044)).Should().Be(1);

        var v = Verdict();
        v.GetProperty("result").GetString().Should().Be("desync");
        v.GetProperty("reason").GetString().Should().Be("roundtrip");
        Findings().Should().Contain("roundtrip 6044: world/grid");
    }

    // A dump with one flag value, as the driver writes it: gzip of the canonical save document.
    private void WriteDump(string role, string name, string flag)
    {
        var path = Path.Combine(Dir, role, "harness", name);
        using var gz = new System.IO.Compression.GZipStream(File.Create(path),
            System.IO.Compression.CompressionMode.Compress);
        var bytes = System.Text.Encoding.UTF8.GetBytes(
            $"<savegame><game><world><grid><cells><li><flag>{flag}</flag></li></cells></grid></world></game></savegame>");
        gz.Write(bytes, 0, bytes.Length);
    }

    [Test]
    public void Run_H3_WithDumps_NamesTheFirstDifferenceInsideEachElement()
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            WriteSave(role, "save-6044-before.sha", "game/info 11", "world/grid 22");
            WriteSave(role, "save-6044-after.sha", "game/info 11", "world/grid 99");
            WriteDump(role, "save-6044-before.xml.gz", "False");
            WriteDump(role, "save-6044-after.xml.gz", "True");
            Finish(role);
        });

        ReplayRun.Run(f.Context, Heavy(roundtrip: 6044)).Should().Be(1);

        Findings().Should().Contain("roundtrip 6044: world/grid");
        Findings().Should().Contain("roundtrip 6044: world/grid: grid/cells/li/flag: False | True");
        Verdict().GetProperty("evidence").EnumerateArray().Select(e => e.GetString())
            .Should().Contain(new[] { "a/save-6044-before.xml.gz", "a/save-6044-after.xml.gz" });
    }

    [Test]
    public void Run_H3_WithoutDumps_KeepsTheElementFindingOnly()
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            WriteSave(role, "save-6044-before.sha", "world/grid 22");
            WriteSave(role, "save-6044-after.sha", "world/grid 99");
            Finish(role);
        });

        ReplayRun.Run(f.Context, Heavy(roundtrip: 6044)).Should().Be(1);

        Findings().Should().Equal("roundtrip 6044: world/grid");
    }

    [Test]
    public void Run_H3_MissingFileIsAnError()
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            WriteSave(role, "save-6044-before.sha", "game/info 11");
            Finish(role);
        });

        ReplayRun.Run(f.Context, Heavy(roundtrip: 6044)).Should().Be(3);

        var v = Verdict();
        v.GetProperty("reason").GetString().Should().Be("replay-missing");
        v.GetProperty("detail").GetString().Should().Be("a: no round trip at tick 6044");
    }

    [TestCase(true, 1, "desync", "checkpoint")]
    [TestCase(false, 2, "inconclusive", "checkpoint-untrusted")]
    public void Run_EndHashDifference_FollowsTheTrustRule(bool trusted, int exit, string result, string reason)
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            if (trusted) WriteTrustedH2();
            WriteSave(role, "save-17999.sha", "game/info 11", role == "a" ? "world/grid 22" : "world/grid 99");
            Finish(role);
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(exit);

        var v = Verdict();
        v.GetProperty("result").GetString().Should().Be(result);
        v.GetProperty("reason").GetString().Should().Be(reason);
        v.GetProperty("checkpoints").GetProperty("trusted").GetBoolean().Should().Be(trusted);
        v.GetProperty("checkpoints").GetProperty("items")[0].GetProperty("tick").GetInt32().Should().Be(17999);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Run_EndHashDifference_WithDumps_NamesTheFirstDifferenceInsideTheElement(bool trusted)
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            if (trusted) WriteTrustedH2();
            WriteSave(role, "save-17999.sha", "game/info 11", role == "a" ? "world/grid 22" : "world/grid 99");
            WriteDump(role, "save-17999.xml.gz", role == "a" ? "False" : "True");
            Finish(role);
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(trusted ? 1 : 2);

        Findings().Should().Contain("checkpoint 17999: world/grid");
        Findings().Should().Contain("checkpoint 17999: world/grid: grid/cells/li/flag: False | True");
        Verdict().GetProperty("evidence").EnumerateArray().Select(e => e.GetString())
            .Should().Contain(new[] { "a/save-17999.xml.gz", "b/save-17999.xml.gz" });
    }

    [Test]
    public void Run_EndHashDifference_WithoutDumps_KeepsTheElementFindingOnly()
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            WriteTrustedH2();
            WriteSave(role, "save-17999.sha", "game/info 11", role == "a" ? "world/grid 22" : "world/grid 99");
            Finish(role);
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(1);

        Findings().Should().Equal("checkpoint 17999: world/grid");
    }

    [Test]
    public void Run_EndHash_OneSidedFileIsCheckpointMissing()
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            if (role == "a") WriteSave(role, "save-17999.sha", "game/info 11");
            Finish(role);
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(2);

        Verdict().GetProperty("reason").GetString().Should().Be("checkpoint-missing");
    }

    [Test]
    public void Run_LocaliseRerun_AddsALevel2DumpAndNamesTheElement()
    {
        Script((role, start) =>
        {
            Boot(role);
            if (start == 1)
            {
                Lines(role, 44, 60, t => role == "b" && t == 50 ? L0(t, "8") : L0(t));
                return;
            }

            Lines(role, 44, 50);
            WriteSave(Path.Combine("rerun", role), "save-50.sha", "world/grid " + (role == "a" ? "22" : "99"));
            var xml = Path.Combine(Dir, "rerun", role, "harness", "save-50.xml.gz");
            using (var gz = new System.IO.Compression.GZipStream(File.Create(xml),
                       System.IO.Compression.CompressionMode.Compress))
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(
                    $"<savegame><game><world><grid>{(role == "a" ? "1" : "2")}</grid></world></game></savegame>");
                gz.Write(bytes, 0, bytes.Length);
            }

            Finish(role, false);
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(1);

        foreach (var role in new[] { "a", "b" })
        {
            var plan = File.ReadAllText(Path.Combine(Dir, "rerun", role, "harness", "plan.txt"));
            plan.IndexOf("when tick == 50 do savehash xml", StringComparison.Ordinal).Should().BeGreaterThan(0)
                .And.BeLessThan(plan.IndexOf("when tick == 50 do quit", StringComparison.Ordinal));
        }

        Findings().Should().Contain("level 2 at tick 50: world/grid: grid: 1 | 2");
        Verdict().GetProperty("reason").GetString().Should().Be("digest");
    }

    [Test]
    public void ReplayVerb_HeavyOptionsExcludeEachOther()
    {
        BuildSeed("two");

        string Out(params string[] args)
        {
            var w = new StringWriter();
            HarnessMain.Run(new[] { "replay", "two" }.Concat(args).Concat(new[] { "--root", f.Root }).ToArray(), w)
                .Should().Be(3);
            return w.ToString();
        }

        Out("--save-every", "600", "--reload-every", "600")
            .Should().Contain("--save-every, --reload-every and --roundtrip exclude each other");
        Out("--dense", "1000").Should().Contain("--dense needs --save-every or --reload-every");
        Out("--roundtrip", "100", "--same-process").Should().Contain("--roundtrip excludes --twice and --same-process");
        Out("--roundtrip", "100", "--twice").Should().Contain("--roundtrip excludes --twice and --same-process");
        Out("--save-every", "600", "--same-process").Should().Contain("--save-every runs in two processes");
        Out("--roundtrip", "20").Should().Contain("--roundtrip 20 lies outside the replay's timers 45 to 18043");
        Out("--save-every", "600", "--dense", "20000")
            .Should().Contain("--dense 20000 lies outside the replay's timers 45 to 18043");
        Out("--save-every", "0").Should().Contain("--save-every needs a positive number");
    }

    [TestCase("--save-every", "18000", "save")]
    [TestCase("--reload-every", "18000", "reload")]
    public void ReplayVerb_RefusesAnEmptySchedule(string option, string every, string what)
    {
        BuildSeed("two");
        var w = new StringWriter();
        HarnessMain.Run(new[] { "replay", "two", option, every, "--root", f.Root }, w).Should().Be(3);
        w.ToString().Should().Contain($"{option} 18000 puts no {what} in the timers 45 to 18043");

        w = new StringWriter();
        HarnessMain.Run(new[] { "replay", "two", "--ticks", "600", option, "600", "--root", f.Root }, w).Should().Be(3);
        w.ToString().Should().Contain($"{option} 600 puts no {what} in the timers 45 to 643");
    }

    [Test]
    public void ReplayVerb_RefusesAnEmptyScheduleOfOneTickWithoutAReversedRange()
    {
        BuildSeed("two");
        var w = new StringWriter();

        HarnessMain.Run(new[] { "replay", "two", "--ticks", "1", "--save-every", "600", "--root", f.Root }, w)
            .Should().Be(3);

        w.ToString().Should().Contain("--save-every 600 puts no save in a run of 1 tick")
            .And.NotContain("45 to 44");
    }

    [Test]
    public void HeavyRefusal_CoversOneProcessRunsAndTheHeavyOptionsThatExcludeEachOther()
    {
        ReplayRun.HeavyRefusal(Heavy(roundtrip: 6044) with { SaveEvery = 600 }, 44).Should()
            .Be("--save-every, --reload-every and --roundtrip exclude each other");
        ReplayRun.HeavyRefusal(Heavy(saveEvery: 600, reloadEvery: 600), 44).Should()
            .Be("--save-every, --reload-every and --roundtrip exclude each other");
        ReplayRun.HeavyRefusal(Heavy(roundtrip: 6044) with { ReloadEvery = 600 }, 44).Should()
            .Be("--save-every, --reload-every and --roundtrip exclude each other");
        ReplayRun.HeavyRefusal(Heavy(saveEvery: 600) with { SameProcess = true }, 44).Should()
            .Be("--save-every and --reload-every run in two processes");
        ReplayRun.HeavyRefusal(Heavy(roundtrip: 6044), 44).Should().BeNull();
        ReplayRun.HeavyRefusal(Heavy(saveEvery: 600), 44).Should().BeNull();
    }

    [Test]
    public void Run_EmptyScheduleOrSameProcessWithSchedule_IsAnErrorBeforeAnyStart()
    {
        Script((role, start) => throw new AssertionException("no instance may start"));

        ReplayRun.Run(f.Context, Heavy(saveEvery: 18000)).Should().Be(3);
        f.Out.ToString().Should().Contain("--save-every 18000 puts no save in the timers 1 to 17999");
        ReplayRun.Run(f.Context, Heavy(reloadEvery: 600) with { Ticks = 600 }).Should().Be(3);
        f.Out.ToString().Should().Contain("--reload-every 600 puts no reload in the timers 1 to 599");
        ReplayRun.Run(f.Context, Heavy(saveEvery: 600) with { SameProcess = true }).Should().Be(3);
        f.Out.ToString().Should().Contain("--save-every and --reload-every run in two processes");
        ReplayRun.Run(f.Context, Heavy(roundtrip: 6044) with { SaveEvery = 600 }).Should().Be(3);
        f.Out.ToString().Should().Contain("--save-every, --reload-every and --roundtrip exclude each other");
        f.Starts("a").Should().Be(0);
        f.Starts("b").Should().Be(0);
        Directory.GetFiles(f.Root, "verdict.json", SearchOption.AllDirectories).Should().BeEmpty();
    }

    [Test]
    public void Run_H2_WithOnlySkippedSaveSteps_IsAPlanError()
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            SkipEvents(role);
            f.Write(role, "mark name=end timer=18044");
            f.Write(role, "errors");
            f.Write(role, "done");
            f.Game(role)!.Exit(0);
        });

        ReplayRun.Run(f.Context, Heavy(saveEvery: 600)).Should().Be(3);

        var v = Verdict();
        v.GetProperty("result").GetString().Should().Be("error");
        v.GetProperty("reason").GetString().Should().Be("plan");
        v.GetProperty("detail").GetString().Should().Be("a ran no savehash step: every save step was skipped");
    }

    [Test]
    public void Run_H3_HasNoDigestOnB()
    {
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            WriteSave(role, "save-6044-before.sha", "world/grid 22");
            WriteSave(role, "save-6044-after.sha", "world/grid 22");
            Finish(role);
        });

        ReplayRun.Run(f.Context, Heavy(roundtrip: 6044)).Should().Be(0);

        var digest = Verdict().GetProperty("digest");
        digest.GetProperty("a").GetProperty("on").GetBoolean().Should().BeTrue();
        digest.GetProperty("b").GetProperty("on").GetBoolean().Should().BeFalse();
        digest.GetProperty("sample").GetProperty("b").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Test]
    public void Run_BudgetPassing_KeepsTheReasonAndWritesTheMessageIntoRunTxt()
    {
        Script((role, start) => Boot(role));

        ReplayRun.Run(f.Context, Request()).Should().Be(3);

        var v = Verdict();
        v.GetProperty("reason").GetString().Should().Be("replay-missing");
        v.GetProperty("detail").GetString()
            .Should().Be("a: the replay did not reach its end; b: the replay did not reach its end");
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt")).Should().Contain("limit=the limit of 24 minutes passed");
    }

    [Test]
    public void Run_MalformedSaveIgnoreList_IsAnErrorWithAVerdict()
    {
        File.WriteAllText(Path.Combine(f.ExeDir, SaveIgnoreList.FileName), "no bar in this line\n");
        Script((role, start) =>
        {
            Boot(role);
            Lines(role, 44, 60);
            Finish(role);
        });

        ReplayRun.Run(f.Context, Request()).Should().Be(3);

        var v = Verdict();
        v.GetProperty("result").GetString().Should().Be("error");
        v.GetProperty("reason").GetString().Should().Be("plan");
        v.GetProperty("detail").GetString().Should().Be("save-ignore.txt: line 1: expected '<why> | <regex>'");
    }

    // The verb.

    [Test]
    public void ReplayVerb_UsageErrors()
    {
        string Out(params string[] args)
        {
            var w = new StringWriter();
            HarnessMain.Run(new[] { "replay" }.Concat(args).Concat(new[] { "--root", f.Root }).ToArray(), w)
                .Should().Be(3);
            return w.ToString();
        }

        Out().Should().Contain("replay needs one input");
        Out("plain", "--twice", "--same-process").Should().Contain("--twice and --same-process exclude each other");
        Out("plain", "--fly").Should().Contain("unknown flag: --fly");
        Out("nope").Should().Contain("no seed, zip or Saved directory named nope");
        Out("plain", "--ticks", "0").Should().Contain("--ticks needs a positive number");
        Out("plain", "--speed", "5").Should().Contain("--speed needs 1 to 4");
    }
}

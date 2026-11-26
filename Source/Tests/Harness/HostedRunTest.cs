using System.Text.Json;
using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class HostedRunTest
{
    private const string RunDir = "/runs/r";
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan TenSeconds = TimeSpan.FromSeconds(10);
    private static readonly SeedInfo Plain = new("plain", false, false, 0, new[] { 0 });

    private RigFixture f = null!;

    [SetUp]
    public void SetUp()
    {
        f = new RigFixture();
        f.Plays("a", 44);
        f.Plays("b", 44);
        f.OnStart("a", () => f.Write("a", "hosting port=30512"));
    }

    [TearDown]
    public void TearDown() => f.Dispose();

    private static string[] Lines(Plan plan) =>
        plan.Steps.Select(s => $"when {s.Condition} do {s.Verb}{(s.Args.Count > 0 ? " " + string.Join(" ", s.Args) : "")}")
            .ToArray();

    private static string InputZip(string runDir) => Path.Combine(RunLayout.InstanceDir(runDir, "a"), "input.zip");

    private static string OutZip(string runDir) => Path.Combine(RunLayout.InstanceDir(runDir, "a"), "out.zip");

    private int Run(HostedRequest? request = null, RigContext? context = null) =>
        HostedRun.Run(context ?? f.Context, request ?? new HostedRequest("plain"));

    private JsonElement Verdict()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(f.RunDir, "verdict.json")));
        return doc.RootElement.Clone();
    }

    private string Reason() => Verdict().GetProperty("reason").GetString()!;

    private void Beats(int valid = 17900)
    {
        f.Write("a", $"beat timer=18000 behind=0 valid={valid}");
        f.Write("b", $"beat timer=18000 behind=0 valid={valid}");
    }

    private void EndsAfterBothPlay(int valid = 17900)
    {
        f.When(() => f.BothPlay, () =>
        {
            Beats(valid);
            f.Write("a", "mark name=end timer=18000");
            f.Write("b", "mark name=end timer=18000");
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");
    }

    private void KeepsBeating(string role) =>
        f.Each(TenSeconds, () => f.BothPlay && f.Game(role) is { HasExited: false },
            () => f.Write(role, "beat timer=600 behind=0 valid=600"));

    [Test]
    public void Plans_HostOnAAndConnectB()
    {
        var (a, b) = HostedRun.Plans(RunDir, new HostedRequest("plain"), Plain, 30512);

        Lines(a).Should().Equal($"when menu do host {InputZip(RunDir)} 30512 0", "when playing do speed 3",
            "when timer >= 18000 do mark end", "when event end do quit");
        Lines(b).Should().Equal(Lines(Scenarios.Build(new ScenarioOptions("pair-run", Plain, RunDir)).PlanB));
        a.DigestPath.Should().Be(Path.Combine(RunLayout.HarnessDir(RunDir, "a"), "digest.log"));
        a.Sample.Should().Be(600);
        b.Sample.Should().Be(600);
    }

    [Test]
    public void Plans_DebugModeAndNoDigest()
    {
        var (a, b) = HostedRun.Plans(RunDir, new HostedRequest("plain", DebugMode: true, Digest: false), Plain, 30513);

        Lines(a).First().Should().Be($"when menu do host {InputZip(RunDir)} 30513 1");
        a.DigestPath.Should().BeNull();
        b.DigestPath.Should().BeNull();
    }

    [Test]
    public void Plans_SaveSeedAddsTheSaveStep()
    {
        var (a, _) = HostedRun.Plans(RunDir, new HostedRequest("plain", SaveSeed: "x"), Plain, 30512);

        Lines(a).TakeLast(3).Should().Equal("when timer >= 18000 do mark end",
            $"when event save do save-replay {OutZip(RunDir)}", "when event end do quit");
    }

    [Test]
    public void Run_StartsBAfterAHostsAndPasses()
    {
        EndsAfterBothPlay();

        Run().Should().Be(0);

        f.Journal.IndexOf("start b").Should().BeGreaterThan(f.Journal.IndexOf("wrote a playing"));
        var a = f.Runner.Starts.Single(s => s.Args.Contains("-username=HarnessA"));
        var b = f.Runner.Starts.Single(s => s.Args.Contains("-username=HarnessB"));
        a.Args.Should().NotContain(x => x.StartsWith("-connect", StringComparison.Ordinal));
        b.Args.Should().Contain("-connect=127.0.0.1:30512");
        f.Runner.Starts.Should().NotContain(s => s.Exe.EndsWith("Server.exe", StringComparison.Ordinal));
        File.Exists(InputZip(f.RunDir)).Should().BeTrue();
        Verdict().GetProperty("result").GetString().Should().Be("pass");
        Verdict().GetProperty("scenario").GetString().Should().Be("hosted");
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt")).Should().Contain("scenario=hosted")
            .And.Contain("registry=unchanged");
        f.Signals("a").Should().Contain("end");
        f.Signals("b").Should().Contain("end");
    }

    [Test]
    public void Run_ClientDesyncIsADesync()
    {
        f.When(() => f.BothPlay, () => f.Write("b", "desynced tick=900 zip=none"));
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        Run().Should().Be(1);

        Reason().Should().Be("client");
    }

    [Test]
    public void Run_ValidLagIsACoverageFailure()
    {
        f.When(() => f.BothPlay, () =>
        {
            f.Write("a", "beat timer=18000 behind=0 valid=17900");
            f.Write("b", "beat timer=18000 behind=0 valid=17000");
            f.Write("a", "mark name=end timer=18000");
            f.Write("b", "mark name=end timer=18000");
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        Run().Should().Be(2);

        Reason().Should().Be("coverage");
        Verdict().GetProperty("coverage").EnumerateArray().Select(e => e.GetString())
            .Should().Equal("b's last beat shows valid 17000 at timer 18000");
    }

    [Test]
    public void Run_NoBeatOnBIsACoverageFailure()
    {
        f.When(() => f.BothPlay, () =>
        {
            f.Write("a", "mark name=end timer=18000");
            f.Write("b", "mark name=end timer=18000");
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        Run().Should().Be(2);

        Verdict().GetProperty("coverage").EnumerateArray().Select(e => e.GetString())
            .Should().Equal("b wrote no beat");
    }

    [Test]
    public void CheckHosted_ReadsTheLastBeatOfEveryRoleButA()
    {
        var facts = new RunFacts("hosted", Multiplayer.Common.StandaloneDesyncCheck.Report, 0, RigEnd.ReachedEnd, null, 0,
            new List<string>(), new List<SyncStatsPoll>(), new List<RunEvent>(), new List<InstanceFacts>
            {
                new("a", LaunchMode.Batch, new List<HarnessEvent>()),
                new("b", LaunchMode.Batch, new List<HarnessEvent>
                {
                    Event("beat timer=600 behind=0 valid=-1"),
                    Event("beat timer=18000 behind=0 valid=17700"),
                }),
            }, new List<string>(), new List<string>());

        Coverage.HostedValidLag.Should().Be(300);
        Coverage.CheckHosted(facts).Should().BeEmpty();
        var late = facts with
        {
            Instances = new List<InstanceFacts>
            {
                facts.Instances[0],
                new("b", LaunchMode.Batch, new List<HarnessEvent> { Event("beat timer=18000 behind=0 valid=17699") }),
            }
        };
        Coverage.CheckHosted(late).Should().Equal("b's last beat shows valid 17699 at timer 18000");
    }

    private static HarnessEvent Event(string text) =>
        EventLine.TryParse(new DateTime(2026, 11, 15, 9, 30, 0, DateTimeKind.Utc).ToString(EventLine.TimeFormat) + " " + text, out var e) ? e : throw new InvalidOperationException(text);

    [Test]
    public void Run_SaveSeedWritesTheSeed()
    {
        EndsAfterBothPlay();
        f.When(() => f.Signals("a").Contains("save"), () =>
        {
            File.Copy(Path.Combine(f.Root, "seeds", "plain", "seed.zip"), OutZip(f.RunDir), true);
            f.Write("a", $"saved zip={OutZip(f.RunDir)}");
        });

        Run(new HostedRequest("plain", SaveSeed: "x")).Should().Be(0);

        File.Exists(Path.Combine(f.Root, "seeds", "x", "seed.zip")).Should().BeTrue();
        File.ReadAllText(Path.Combine(f.Root, "seeds", "x", "seed.txt")).Should().Contain("from=plain");
        f.Signals("a").Should().Contain("save").And.Contain("end");
    }

    // Two runs at once (design-parallel-rig.md section 9): --save-seed writes under the seed's writer lock, held for
    // the whole run.
    [Test]
    public void Run_SaveSeed_WithTwoConcurrentRuns_IsRefusedWhileARunReadsTheSeed()
    {
        f.Concurrent();
        using var reader = SeedLock.TryRead(f.Layout, "x");

        Run(new HostedRequest("plain", SaveSeed: "x")).Should().Be(4);

        f.Out.ToString().Should().Contain("refused: seed x is in use by another run");
        f.Starts("a").Should().Be(0);
    }

    [Test]
    public void Run_SaveSeed_WithTwoConcurrentRuns_WritesUnderTheWriterLock()
    {
        f.Concurrent();
        EndsAfterBothPlay();
        bool? readable = null;
        f.When(() => f.Signals("a").Contains("save"), () =>
        {
            using (var probe = SeedLock.TryRead(f.Layout, "x")) readable = probe != null;
            File.Copy(Path.Combine(f.Root, "seeds", "plain", "seed.zip"), OutZip(f.RunDir), true);
            f.Write("a", $"saved zip={OutZip(f.RunDir)}");
        });

        Run(new HostedRequest("plain", SaveSeed: "x")).Should().Be(0);

        readable.Should().BeFalse();
        File.Exists(Path.Combine(f.Root, "seeds", "x", "seed.zip")).Should().BeTrue();
        using var after = SeedLock.TryWrite(f.Layout, "x");
        after.Should().NotBeNull();
    }

    [Test]
    public void Run_SaveSeedHandsOnTheColoniesOfTheInputSeed()
    {
        f.WriteSeed("two", true, 16, 0, 1);
        var twoZip = f.Layout.SeedZip("two");
        const string Colonies = "faction=16 map=0\nfaction=17 map=1\n";
        using (var zip = System.IO.Compression.ZipFile.Open(twoZip, System.IO.Compression.ZipArchiveMode.Update))
        using (var w = new StreamWriter(zip.CreateEntry("harness/colonies.txt").Open()))
            w.Write(Colonies);
        EndsAfterBothPlay();
        // The game's own save holds no colonies entry.
        f.When(() => f.Signals("a").Contains("save"), () =>
        {
            File.Copy(Path.Combine(f.Root, "seeds", "plain", "seed.zip"), OutZip(f.RunDir), true);
            f.Write("a", $"saved zip={OutZip(f.RunDir)}");
        });

        Run(new HostedRequest("two", SaveSeed: "x")).Should().Be(0, f.Out.ToString());

        var saved = SeedInfo.FromZip("x", f.Layout.SeedZip("x"));
        saved.Colonies.Should().Equal(new SeedColony(16, 0), new SeedColony(17, 1));
        using var read = System.IO.Compression.ZipFile.OpenRead(f.Layout.SeedZip("x"));
        using var text = new StreamReader(read.GetEntry("harness/colonies.txt")!.Open());
        text.ReadToEnd().Should().Be(Colonies);
    }

    private void AddColonies(string seedZip)
    {
        using var zip = System.IO.Compression.ZipFile.Open(seedZip, System.IO.Compression.ZipArchiveMode.Update);
        using var w = new StreamWriter(zip.CreateEntry("harness/colonies.txt").Open());
        w.Write("faction=16 map=0\nfaction=17 map=1\n");
    }

    private void SaveFromPlainSeed()
    {
        EndsAfterBothPlay();
        f.When(() => f.Signals("a").Contains("save"), () =>
        {
            File.Copy(Path.Combine(f.Root, "seeds", "plain", "seed.zip"), OutZip(f.RunDir), true);
            f.Write("a", $"saved zip={OutZip(f.RunDir)}");
        });
    }

    [Test]
    public void Run_SaveSeedOverItsOwnInputSeed_KeepsTheColonies()
    {
        f.WriteSeed("two", true, 16, 0, 1);
        AddColonies(f.Layout.SeedZip("two"));
        SaveFromPlainSeed();

        Run(new HostedRequest("two", SaveSeed: "two", Force: true)).Should().Be(0, f.Out.ToString());

        SeedInfo.FromZip("two", f.Layout.SeedZip("two")).Colonies.Should().Equal(new SeedColony(16, 0),
            new SeedColony(17, 1));
    }

    [Test]
    public void Run_SaveSeedFailingAfterThePlacement_LeavesNoSeedZip()
    {
        SaveFromPlainSeed();
        // A directory where seed.txt goes makes the write after the zip's placement fail.
        Directory.CreateDirectory(f.Layout.SeedText("x"));

        Run(new HostedRequest("plain", SaveSeed: "x")).Should().Be(3);

        Reason().Should().Be("seed");
        File.Exists(f.Layout.SeedZip("x")).Should().BeFalse();
    }

    [Test]
    public void Run_AWaitsForPlayingForThePhaseLimitPlusTheHostVerbsLimit()
    {
        using var g = new RigFixture();
        var begin = g.Clock.UtcNow;

        HostedRun.Run(g.Context, new HostedRequest("plain")).Should().Be(3);

        var verdict = JsonDocument.Parse(File.ReadAllText(Path.Combine(g.RunDir, "verdict.json"))).RootElement;
        verdict.GetProperty("detail").GetString().Should().Be("a did not reach playing within 420 s");
        (g.Clock.UtcNow - begin).Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(420));
    }

    // Night 1 rig B: harness.toml's phaseScale multiplies the phase limit of a hosted run too, and run.txt records it.
    [Test]
    public void PhaseScale_MultipliesTheHostedPhaseLimitAndIsRecordedInRunTxt()
    {
        using var g = new RigFixture();
        g.AddConfig("phaseScale = 2\n");

        HostedRun.Run(g.Context, new HostedRequest("plain")).Should().Be(3);

        var verdict = JsonDocument.Parse(File.ReadAllText(Path.Combine(g.RunDir, "verdict.json"))).RootElement;
        verdict.GetProperty("detail").GetString().Should().Be("a did not reach playing within 540 s");
        File.ReadAllText(Path.Combine(g.RunDir, "run.txt")).Should().Contain("phaseScale=2\n");
    }

    [Test]
    public void Run_DebugModeShowsInTheVerdictProfile()
    {
        EndsAfterBothPlay();

        Run(new HostedRequest("plain", DebugMode: true)).Should().Be(0);

        Verdict().GetProperty("profile").GetProperty("debugMode").GetBoolean().Should().BeTrue();
    }

    [Test]
    public void Run_SaveSeedOfARunThatDoesNotPass_WritesNoSeed()
    {
        f.DefaultDigestLine = false;
        f.When(() => f.BothPlay, () =>
        {
            f.WriteDigest("a", "t=100 w=100:7 m0=100:9 ids=100:20");
            f.WriteDigest("b", "t=100 w=100:7 m0=100:8 ids=100:20");
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        Run(new HostedRequest("plain", SaveSeed: "x")).Should().Be(1);

        Directory.Exists(Path.Combine(f.Root, "seeds", "x")).Should().BeFalse();
    }

    [Test]
    public void Run_SaveSeedWithoutSaved_IsErrorSeed()
    {
        EndsAfterBothPlay();

        Run(new HostedRequest("plain", SaveSeed: "x")).Should().Be(3);

        Reason().Should().Be("seed");
        Verdict().GetProperty("detail").GetString().Should().Be("a wrote no saved event within 120 s");
        Directory.Exists(Path.Combine(f.Root, "seeds", "x")).Should().BeFalse();
    }

    [Test]
    public void HostedRun_StopsAtOnceWhenTheOwnersGameAppears()
    {
        var image = Path.Combine(f.SteamGame, "RimWorldWin64.exe");
        DateTime? seen = null;
        f.When(() => f.BothPlay, () =>
        {
            f.Table.Processes.Add(new ProcessInfo(99, "RimWorldWin64", image, f.Clock.UtcNow));
            seen = f.Clock.UtcNow;
            f.Prefs.Values["Screenmanager Resolution Width_h182942802"] = 1424;
        });

        Run().Should().Be(2);

        f.Game("a")!.Killed.Should().BeTrue();
        f.Game("b")!.Killed.Should().BeTrue();
        (f.Clock.UtcNow - seen!.Value).Should().BeLessThan(TimeSpan.FromSeconds(3));
        Reason().Should().Be("owners-game");
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt"))
            .Should().Contain("registry=restored 1 values; the owner's game ran during the run");
    }

    [Test]
    public void HostedRun_KillsAtOnceWhenTheOwnersGameAppearsInTheGraceLoop()
    {
        // The instances ignore the end signal, so the grace loop runs for its full 20 s unless the game is noticed.
        var image = Path.Combine(f.SteamGame, "RimWorldWin64.exe");
        DateTime? appeared = null;
        f.When(() => f.BothPlay, () =>
        {
            Beats();
            f.Write("a", "mark name=end timer=18000");
            f.Write("b", "mark name=end timer=18000");
        });
        f.When(() => f.Signals("a").Contains("end") && f.Signals("b").Contains("end"), () =>
        {
            f.Table.Processes.Add(new ProcessInfo(99, "RimWorldWin64", image, f.Clock.UtcNow));
            appeared = f.Clock.UtcNow;
            f.Prefs.Values["Screenmanager Resolution Width_h182942802"] = 1424;
        });

        Run();

        // Nothing sleeps after the kills, so the clock at the end of the run is the time of the kills.
        (f.Clock.UtcNow - appeared!.Value).Should().BeLessThan(TimeSpan.FromSeconds(10));
        f.Game("a")!.Killed.Should().BeTrue();
        f.Game("b")!.Killed.Should().BeTrue();
        Verdict().GetProperty("result").GetString().Should().Be("inconclusive");
        Reason().Should().Be("owners-game");
        f.Prefs.Values["Screenmanager Resolution Width_h182942802"].Should().Be(3440);
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt"))
            .Should().Contain("registry=restored 1 values; the owner's game ran during the run");
    }

    [Test]
    public void Run_DigestDifferenceIsADesync()
    {
        f.DefaultDigestLine = false;
        DateTime? written = null;
        DateTime? ended = null;
        f.When(() => f.BothPlay, () =>
        {
            f.WriteDigest("a", "t=100 w=100:7 m0=100:9 ids=100:20");
            f.WriteDigest("b", "t=100 w=100:7 m0=100:8 ids=100:20");
            written = f.Clock.UtcNow;
        });
        f.When(() => f.Signals("a").Contains("end") && f.Signals("b").Contains("end"), () => ended = f.Clock.UtcNow);
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        Run().Should().Be(1);

        (ended!.Value - written!.Value).Should().BeLessThan(TimeSpan.FromSeconds(2));
        Reason().Should().Be("digest");
        Verdict().GetProperty("digest").GetProperty("firstDiff").GetProperty("tick").GetInt32().Should().Be(100);
    }

    [Test]
    public void Run_TakesTheNextFreePort()
    {
        EndsAfterBothPlay();

        Run(context: f.Context with { PortFree = p => p != 30512 }).Should().Be(0);

        File.ReadAllText(Path.Combine(f.RunDir, "a", "harness", "plan.txt"))
            .Should().Contain($"when menu do host {InputZip(f.RunDir)} 30513 0");
        f.Runner.Starts.Single(s => s.Args.Contains("-username=HarnessB")).Args
            .Should().Contain("-connect=127.0.0.1:30513");
    }

    [Test]
    public void Run_NoFreePortIsAStartError()
    {
        Run(context: f.Context with { PortFree = _ => false }).Should().Be(3);

        Reason().Should().Be("start");
        Verdict().GetProperty("detail").GetString().Should().Be("no free UDP port from 30512 to 30531");
        f.Starts("a").Should().Be(0);
    }

    [TestCase("hang", "hang", 3)]
    [TestCase("crash", "crash", 3)]
    [TestCase("window", "window", 3)]
    [TestCase("plan", "plan", 3)]
    [TestCase("slow", "slow", 2)]
    public void Run_EndsOfTheLoop(string kind, string reason, int code)
    {
        switch (kind)
        {
            case "hang":
                KeepsBeating("a");
                break;
            case "crash":
                f.When(() => f.BothPlay, () => f.Game("a")!.Exit(1));
                break;
            case "window":
                KeepsBeating("a");
                f.Each(Second, () => f.BothPlay && f.Game("b") is { HasExited: false },
                    () => f.Write("b", "window type=GamePasswordWindow"));
                break;
            case "plan":
                f.When(() => f.BothPlay, () => f.Write("a", "planerror line=3 text=x"));
                break;
            case "slow":
                KeepsBeating("a");
                KeepsBeating("b");
                break;
        }

        Run().Should().Be(code);

        Reason().Should().Be(reason);
        var detail = Verdict().TryGetProperty("detail", out var d) ? d.GetString() : null;
        switch (kind)
        {
            case "hang": detail.Should().Be("b: no beat for 60 s"); break;
            case "crash": detail.Should().Be("a exited with code 1"); break;
            case "window": detail.Should().StartWith("b: GamePasswordWindow for "); break;
            case "plan": detail.Should().Be("a plan line 3: x"); break;
        }
    }

    [Test]
    public void PlannedMinutes_FollowsG66()
    {
        HostedRun.PlannedMinutes(new HostedRequest("plain")).Should().Be(8);
        HostedRun.PlannedMinutes(new HostedRequest("plain", SaveSeed: "x")).Should().Be(9);
    }

    [Test]
    public void RunCommand_SaveSeedRules()
    {
        string Text(params string[] args)
        {
            var output = new StringWriter();
            lastCode = RunCommand.Execute(HarnessArgs.Parse(args.Append("--root").Append(f.Root).ToArray()), output);
            return output.ToString();
        }

        Text("run", "hosted", "--save-seed", "../x").Should().Contain("--save-seed needs a plain name, got '../x'");
        lastCode.Should().Be(3);

        Directory.CreateDirectory(Path.Combine(f.Root, "seeds", "x"));
        File.Copy(Path.Combine(f.Root, "seeds", "plain", "seed.zip"), Path.Combine(f.Root, "seeds", "x", "seed.zip"));
        Text("run", "hosted", "--save-seed", "x")
            .Should().Contain($"seed x exists at {f.Layout.SeedZip("x")}: pass --force to replace it");
        lastCode.Should().Be(3);

        // An empty root stops a Windows run at the missing harness.toml, before any real process or registry access.
        var emptyRoot = Path.Combine(Path.GetTempPath(), "harness-saveseed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(emptyRoot);
        try
        {
            Directory.CreateDirectory(Path.Combine(emptyRoot, "seeds", "x"));
            File.WriteAllText(Path.Combine(emptyRoot, "seeds", "x", "seed.zip"), "x");
            var output = new StringWriter();
            lastCode = RunCommand.Execute(
                HarnessArgs.Parse(new[] { "run", "hosted", "--save-seed", "x", "--force", "--root", emptyRoot }), output);
            output.ToString().Should().NotContain("exists at");
            if (OperatingSystem.IsWindows())
            {
                lastCode.Should().Be(4);
                output.ToString().Should().Contain("refused: harness.toml is missing");
            }
            else
            {
                lastCode.Should().Be(3);
                output.ToString().Should().Contain("run needs Windows");
            }
        }
        finally
        {
            Directory.Delete(emptyRoot, true);
        }

        Text("run", "hosted", "--out-seed", "y").Should().Contain("--out-seed belongs to second-colony");
        lastCode.Should().Be(3);
    }

    private int lastCode;
}

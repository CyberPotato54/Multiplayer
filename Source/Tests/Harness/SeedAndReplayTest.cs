using System.Text.Json;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class SeedAndReplayTest
{
    private const string Complete =
        "Ticks done: 18000\nTPS: 412.5\nTimer: 18000\nWorld: 300/12\nMap 0 rand: 1800/77\n";

    private static readonly TimeSpan FiveSeconds = TimeSpan.FromSeconds(5);

    private RigFixture f = null!;

    [SetUp]
    public void SetUp() => f = new RigFixture();

    [TearDown]
    public void TearDown() => f.Dispose();

    private static RunRequest Request() => new(ReplayTwice.Name, "plain", 18000, 3, StandaloneDesyncCheck.Report,
        LaunchMode.Batch, LaunchMode.Batch, false);

    private string OutputOf(string role) => Path.Combine(f.RunDir, role, "replay", "r1.txt");

    private bool BothStarted => f.Starts("a") > 0 && f.Starts("b") > 0;

    private JsonElement Verdict()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(f.RunDir, "verdict.json")));
        return doc.RootElement.Clone();
    }

    [Test]
    public void SeedPlan_IsTheSeedVerbThenQuit()
    {
        var run = Path.Combine("runs", "r");
        var outZip = Path.Combine(run, "seed", "out.zip");
        var plain = SeedCommand.SeedPlan(run, "plain");
        var mf = SeedCommand.SeedPlan(run, "mf");

        PlanText.Format(plain).Split('\n').Skip(2).Where(l => l.Length > 0).Should().Equal(
            $"when menu do seed harness 120 0.05 0 0 {outZip}", "when timer += 0 do quit");
        PlanText.Format(mf).Should().Contain($"seed harness 120 0.05 1 1 {outZip}");
        plain.Role.Should().Be("seed");
    }

    [Test]
    public void SeedPlan_OfTheEconomySeeds_RunsTheEconSeedVerb()
    {
        var run = Path.Combine("runs", "r");
        var outZip = Path.Combine(run, "seed", "out.zip");

        PlanText.Format(SeedCommand.SeedPlan(run, "econ-a")).Should()
            .Contain($"when menu do econ-seed-a harness 120 0.05 1 1 {outZip} Peaceful");
        PlanText.Format(SeedCommand.SeedPlan(run, "econ-a-sync")).Should()
            .Contain($"econ-seed-a harness 120 0.05 1 0 {outZip} Peaceful");
        SeedCommand.Seeds["econ-a"].Should().Be((true, true));
        SeedCommand.Seeds["econ-a-sync"].Should().Be((true, false));
        PlanParser.Parse(PlanText.Format(SeedCommand.SeedPlan(run, "econ-a"))).Steps[0].Verb.Should().Be("econ-seed-a");
    }

    [Test]
    public void SeedRun_OfAnEconomySeed_WaitsForTheEconSeedStep()
    {
        f.When(() => f.Starts("b") > 0, () =>
        {
            File.Copy(Path.Combine(f.Root, "seeds", "plain", "seed.zip"), Path.Combine(f.RunDir, "seed", "out.zip"),
                true);
            f.Write("b", "step n=1 verb=econ-seed-a ok=true");
            f.Write("b", "done");
            f.Game("b")!.Exit(0);
        });

        SeedCommand.Run(f.Context, "econ-a", false).Should().Be(0);

        File.Exists(f.Layout.SeedZip("econ-a")).Should().BeTrue();
    }

    // Two runs at once (design-parallel-rig.md section 9): seed holds its seed's writer lock for its whole run.
    [Test]
    public void Seed_WithTwoConcurrentRuns_IsRefusedWhileARunReadsTheSeed()
    {
        f.Concurrent();
        using var reader = SeedLock.TryRead(f.Layout, "econ-a");

        SeedCommand.Run(f.Context, "econ-a", false).Should().Be(4);

        f.Out.ToString().Should().Contain("refused: seed econ-a is in use by another run");
        f.Starts("b").Should().Be(0);
        Directory.Exists(f.Layout.RunsDir).Should().BeFalse();
    }

    [Test]
    public void Seed_WithTwoConcurrentRuns_HoldsTheWriterLockWhileItRuns()
    {
        f.Concurrent();
        bool? readable = null;
        f.When(() => f.Starts("b") > 0, () =>
        {
            using (var probe = SeedLock.TryRead(f.Layout, "econ-a")) readable = probe != null;
            File.Copy(Path.Combine(f.Root, "seeds", "plain", "seed.zip"), Path.Combine(f.RunDir, "seed", "out.zip"),
                true);
            f.Write("b", "step n=1 verb=econ-seed-a ok=true");
            f.Write("b", "done");
            f.Game("b")!.Exit(0);
        });

        SeedCommand.Run(f.Context, "econ-a", false).Should().Be(0);

        readable.Should().BeFalse();
        using var after = SeedLock.TryWrite(f.Layout, "econ-a");
        after.Should().NotBeNull();
    }

    [Test]
    public void ExtraArgs_FollowG34()
    {
        var d = Path.Combine("x", "run", "a");
        ReplayTwice.ExtraArgs(d, 18000).Should().Equal(
            "-replay=r1.txt:seed:18000:60;r2.txt:seed:2000000000:60",
            $"-replaydata={Path.Combine(d, "replay")}");
    }

    [Test]
    public void Compare_IgnoresTheTpsLine()
    {
        var other = Complete.Replace("TPS: 412.5", "TPS: 399.1");
        ReplayTwice.Compare(Complete, other).Should().BeNull();
        ReplayTwice.Compare(Complete, Complete.Replace("1800/77", "1800/78"))
            .Should().Be("line 5: Map 0 rand: 1800/77 | Map 0 rand: 1800/78");
        ReplayTwice.Compare(Complete, "Ticks done: 18000\nTPS: 1\nTimer: 18000\nWorld: 300/12\n")
            .Should().Be("line 5: Map 0 rand: 1800/77 | <missing>");
    }

    [Test]
    public void Compare_IgnoresTheWallClockMpTimingLine()
    {
        const string timing = "MpTiming ticks from timer 0 to 18000: tick 4570 ms | rest 12 ms\n";
        ReplayTwice.Compare(Complete + timing, Complete + timing.Replace("4570", "4569")).Should().BeNull();
        ReplayTwice.Compare(Complete + timing, Complete).Should().Be("line 6: MpTiming | <missing>");
    }

    [TestCase("", false)]
    [TestCase("Ticks done: 18000\n", false)]
    [TestCase("Ticks done: 18000\nTPS: 412.5\nTimer: 18000\nWorld: 300/12\nMap 0 rand: 1800/77", false)]
    [TestCase("Ticks done: 18000\nTPS: 412.5\nTimer: 18000\nWorld: 300/12\nMap 0 rand: 1800/77\n", true)]
    public void IsComplete_NeedsTheThreeLinesAndAFinalLineFeed(string text, bool expected) =>
        ReplayTwice.IsComplete(text).Should().Be(expected);

    [Test]
    public void SeedText_HoldsTheInputs()
    {
        var text = SeedCommand.SeedText("mf", new BuildInfo("abc1234", "abc1234", "0.11.5+abc1234"), "1.6.4871 rev590",
            new SeedInfo("mf", true, true, 11, new[] { 0 }), new DateTime(2026, 11, 15, 9, 30, 0, DateTimeKind.Utc));
        text.Should().Contain("name=mf\n").And.Contain("seedString=harness\n").And.Contain("mapSize=120\n")
            .And.Contain("coverage=0.05\n").And.Contain("multifaction=true\n").And.Contain("asyncTime=true\n")
            .And.Contain("hostFaction=11\n").And.Contain("maps=0\n").And.Contain("build=abc1234\n")
            .And.Contain("modVersion=0.11.5+abc1234\n").And.Contain("game=1.6.4871 rev590\n")
            .And.Contain("mods=zetrith.prepatcher,");
    }

    [Test]
    public void ReplayTwice_PassesWhenBothFilesAreEqual()
    {
        f.When(() => BothStarted, () =>
        {
            File.WriteAllText(OutputOf("a"), Complete);
            File.WriteAllText(OutputOf("b"), Complete.Replace("TPS: 412.5", "TPS: 380.0"));
        });

        ReplayTwice.Run(f.Context, Request()).Should().Be(0);

        f.Game("a")!.Killed.Should().BeTrue();
        f.Game("b")!.Killed.Should().BeTrue();
        Verdict().GetProperty("result").GetString().Should().Be("pass");
        Verdict().GetProperty("oracle").GetProperty("epochs").GetInt32().Should().Be(0);
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt")).Should().Contain("registry=unchanged");
        File.Exists(Path.Combine(f.RunDir, "a", "MpReplays", "seed.zip")).Should().BeTrue();
        f.Runner.Starts.Select(s => s.Args).Should().OnlyContain(a =>
            a.Any(x => x.StartsWith("-replay=r1.txt:seed:18000:60;", StringComparison.Ordinal))
            && !a.Any(x => x.StartsWith("-connect=", StringComparison.Ordinal)));
    }

    [Test]
    public void ReplayTwice_EqualFilesAfterTheLogLimitAreInconclusive()
    {
        f.When(() => BothStarted, () =>
        {
            File.WriteAllText(OutputOf("a"), Complete);
            File.WriteAllText(OutputOf("b"), Complete);
            f.Write("a", "loglimit");
        });

        ReplayTwice.Run(f.Context, Request()).Should().Be(2);

        var verdict = Verdict();
        verdict.GetProperty("result").GetString().Should().Be("inconclusive");
        verdict.GetProperty("reason").GetString().Should().Be("loglimit");
    }

    [Test]
    public void ReplayTwice_DifferentFilesAreADesync()
    {
        f.When(() => BothStarted, () =>
        {
            File.WriteAllText(OutputOf("a"), Complete);
            File.WriteAllText(OutputOf("b"), Complete.Replace("1800/77", "1800/78"));
        });

        ReplayTwice.Run(f.Context, Request()).Should().Be(1);

        var verdict = Verdict();
        verdict.GetProperty("result").GetString().Should().Be("desync");
        verdict.GetProperty("reason").GetString().Should().Be("replay-diff");
        verdict.GetProperty("findings")[0].GetString().Should().Be("line 5: Map 0 rand: 1800/77 | Map 0 rand: 1800/78");
        File.Exists(Path.Combine(f.RunDir, "evidence", "a", "r1.txt")).Should().BeTrue();
    }

    [Test]
    public void ReplayTwice_WaitsForCompleteFiles()
    {
        const string Head = "Ticks done: 18000\n";
        f.When(() => BothStarted, () =>
        {
            File.WriteAllText(OutputOf("a"), Head);
            File.WriteAllText(OutputOf("b"), Complete);
        });
        DateTime? appendAt = null;
        f.Each(TimeSpan.FromMilliseconds(250), () => File.Exists(OutputOf("a")) && appendAt == null, () =>
        {
            appendAt = f.Clock.UtcNow + FiveSeconds;
        });
        f.Each(TimeSpan.FromMilliseconds(250), () => appendAt != null && f.Clock.UtcNow >= appendAt
            && File.ReadAllText(OutputOf("a")) == Head, () =>
        {
            File.AppendAllText(OutputOf("a"), Complete.Substring(Head.Length));
            f.Journal.Add("append a");
        });

        ReplayTwice.Run(f.Context, Request()).Should().Be(0);

        f.Journal.Should().Contain("append a");
        f.Journal.IndexOf("kill a").Should().BeGreaterThan(f.Journal.IndexOf("append a"));
    }

    [Test]
    public void ReplayTwice_ErrorsWhenAFileNeverCompletes()
    {
        f.When(() => BothStarted, () =>
        {
            File.WriteAllText(OutputOf("a"), Complete);
            File.WriteAllText(OutputOf("b"), "Ticks done: 18000\n");
        });

        ReplayTwice.Run(f.Context, Request()).Should().Be(3);

        var verdict = Verdict();
        verdict.GetProperty("result").GetString().Should().Be("error");
        verdict.GetProperty("reason").GetString().Should().Be("replay-missing");
        verdict.GetProperty("detail").GetString().Should().Be("b: r1.txt is incomplete");
        f.Game("a")!.Killed.Should().BeTrue();
        f.Game("b")!.Killed.Should().BeTrue();
    }

    [Test]
    public void ReplayTwice_ErrorsWhenAFileIsMissing()
    {
        f.When(() => BothStarted, () => File.WriteAllText(OutputOf("a"), Complete));

        ReplayTwice.Run(f.Context, Request()).Should().Be(3);

        Verdict().GetProperty("detail").GetString().Should().Be("b: r1.txt is missing");
    }

    [Test]
    public void ReplayTwice_BudgetPassing_WritesTheMessageIntoRunTxt()
    {
        ReplayTwice.Run(f.Context, Request()).Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("replay-missing");
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt"))
            .Should().MatchRegex(@"limit=the limit of \d+ minutes passed\n");
    }

    // The seed instance's username is HarnessSeed, which the fixture files under role b.
    [Test]
    public void SeedRun_CopiesTheZipAndWritesSeedText()
    {
        f.When(() => f.Starts("b") > 0, () =>
        {
            File.Copy(Path.Combine(f.Root, "seeds", "plain", "seed.zip"), Path.Combine(f.RunDir, "seed", "out.zip"),
                true);
            f.Write("b", "step n=1 verb=seed ok=true");
            f.Write("b", "done");
            f.Game("b")!.Exit(0);
        });

        SeedCommand.Run(f.Context, "mf", false).Should().Be(0);

        File.Exists(f.Layout.SeedZip("mf")).Should().BeTrue();
        File.ReadAllText(f.Layout.SeedText("mf")).Should().Contain("name=mf\n").And.Contain("build=abc1234\n");
        f.Out.ToString().Should().Contain("seed mf written:");
        File.Exists(f.Layout.RegistryPendingPath).Should().BeFalse();
    }

    [Test]
    public void SeedRun_ExistingSeedNeedsForce()
    {
        SeedCommand.Run(f.Context, "plain", false).Should().Be(3);
        f.Starts("b").Should().Be(0);
    }

    [Test]
    public void SeedRun_FailedStepReturnsThree()
    {
        f.When(() => f.Starts("b") > 0, () =>
            f.Write("b", "step n=1 verb=seed ok=false text=generation failed"));

        SeedCommand.Run(f.Context, "mf", false).Should().Be(3);

        File.Exists(f.Layout.SeedZip("mf")).Should().BeFalse();
        f.Game("b")!.Killed.Should().BeTrue();
    }

    private const string Width = "Screenmanager Resolution Width_h182942802";

    private string OwnersGameImage => Path.Combine(f.SteamGame, "RimWorldWin64.exe");

    [Test]
    public void SeedRun_StopsAtOnceWhenTheOwnersGameAppears_AndRestoresTheValues()
    {
        f.When(() => f.Starts("b") > 0, () =>
        {
            f.Table.Processes.Add(new ProcessInfo(99, "RimWorldWin64", OwnersGameImage, f.Clock.UtcNow));
            f.Prefs.Values[Width] = 1424;
        });

        SeedCommand.Run(f.Context, "mf", false).Should().Be(3);

        f.Game("b")!.Killed.Should().BeTrue();
        f.Prefs.Values[Width].Should().Be(3440);
        f.Out.ToString().Should().Contain($"seed mf failed: the owner's game runs: {OwnersGameImage}");
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt"))
            .Should().Contain("registry=restored 1 values; the owner's game ran during the run");
        File.Exists(f.Layout.SeedZip("mf")).Should().BeFalse();
        f.Clock.Sleeps.Should().BeLessThan(100);
    }

    [Test]
    public void SeedRun_PollCountsTheRunsOwnInstanceWhoseImageCannotBeRead()
    {
        var added = default(DateTime);
        f.When(() => f.Starts("b") > 0, () =>
        {
            added = f.Clock.UtcNow;
            f.Table.Processes.Add(new ProcessInfo(f.Game("b")!.Id, "RimWorldWin64", null, f.Game("b")!.StartTimeUtc));
        });
        f.When(() => added != default && f.Clock.UtcNow - added > TimeSpan.FromSeconds(15), () =>
        {
            File.Copy(Path.Combine(f.Root, "seeds", "plain", "seed.zip"), Path.Combine(f.RunDir, "seed", "out.zip"),
                true);
            f.Write("b", "step n=1 verb=seed ok=true");
            f.Write("b", "done");
            f.Game("b")!.Exit(0);
        });

        SeedCommand.Run(f.Context, "mf", false).Should().Be(0);

        File.ReadAllText(Path.Combine(f.RunDir, "run.txt")).Should().Contain("registry=unchanged");
    }

    [Test]
    public void ReplayTwice_StopsAtOnceWhenTheOwnersGameAppears_AndRestoresTheValues()
    {
        f.When(() => BothStarted, () =>
        {
            f.Table.Processes.Add(new ProcessInfo(99, "RimWorldWin64", OwnersGameImage, f.Clock.UtcNow));
            f.Prefs.Values[Width] = 1424;
        });

        ReplayTwice.Run(f.Context, Request()).Should().Be(2);

        f.Game("a")!.Killed.Should().BeTrue();
        f.Game("b")!.Killed.Should().BeTrue();
        f.Prefs.Values[Width].Should().Be(3440);
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt"))
            .Should().Contain("registry=restored 1 values; the owner's game ran during the run")
            .And.NotContain("not restored");
        var verdict = Verdict();
        verdict.GetProperty("result").GetString().Should().Be("inconclusive");
        verdict.GetProperty("reason").GetString().Should().Be("owners-game");
        verdict.GetProperty("detail").GetString().Should().Be($"the owner's game runs: {OwnersGameImage}");
        f.Clock.Sleeps.Should().BeLessThan(100);
    }
}

using System.Text.Json;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The rig and the run verb with the economy additions (economy plan Task 10): the fail result, the debug profile and
/// the facts of a seed on the rig's plans.
[TestFixture]
public class EconRigTest
{
    private RigFixture f = null!;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        f = new RigFixture();
        f.Plays("a");
        f.Plays("b");
    }

    [TearDown]
    public void TearDown()
    {
        f.Dispose();
        ServerLog.info = null;
        ServerLog.error = null;
    }

    private JsonElement Verdict()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(f.RunDir, "verdict.json")));
        return doc.RootElement.Clone();
    }

    private string Text(params string[] args)
    {
        var output = new StringWriter();
        lastCode = RunCommand.Execute(HarnessArgs.Parse(args.Append("--root").Append(f.Root).ToArray()), output);
        return output.ToString();
    }

    private int lastCode;

    private void PairRunEnds(Action? beforeEnd = null)
    {
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            beforeEnd?.Invoke();
            f.Write("a", "mark name=end timer=18000");
            f.Write("b", "mark name=end timer=18000");
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");
    }

    private static RunRequest Request(bool debug = false) => new("pair-run", "plain", 18000, 3,
        StandaloneDesyncCheck.Report, LaunchMode.Batch, LaunchMode.Batch, false, DebugMode: debug);

    [Test]
    public void ARunThatEndsWithAFailedCheck_IsFail_Exit5()
    {
        PairRunEnds(() =>
            f.Write("b", "check verb=expect-allowed ok=false text=thing 5 expected allowed, found not allowed"));

        f.Run().Should().Be(5);

        Verdict().GetProperty("result").GetString().Should().Be("fail");
        Verdict().GetProperty("reason").GetString().Should().Be("check");
        Verdict().GetProperty("detail").GetString().Should().Be("b: thing 5 expected allowed, found not allowed");
        Verdict().GetProperty("checks").GetProperty("b").GetProperty("failed").GetArrayLength().Should().Be(1);
        f.Out.ToString().Should().Contain("verdict fail check (exit 5)");
    }

    // expect-no-error unknown: the rig writes the known patterns of each instance's mode beside its plan (batch here:
    // the batch and any entries, never a server one).
    [Test]
    public void TheRig_WritesTheKnownPatternsOfTheInstancesModeBesideItsPlan()
    {
        PairRunEnds();

        f.Run().Should().Be(0);

        foreach (var role in new[] { "a", "b" })
        {
            var text = File.ReadAllText(Path.Combine(f.RunDir, role, "harness", KnownErrorLines.FileName));
            var expected = KnownErrors.Load(Path.Combine(f.ExeDir, KnownErrors.FileName)).PatternsFor(ErrorScope.Batch);
            text.Should().Be(KnownErrorLines.Format(expected), role);
            text.Should().Contain("Verse\\.Text").And.NotContain("SendRaw").And.NotContain("ShirtBasic_Child");
        }
    }

    [Test]
    public void ARunWithPassingChecks_Passes()
    {
        PairRunEnds(() => f.Write("a", "check verb=expect-allowed ok=true text=fine"));

        f.Run().Should().Be(0);

        Verdict().GetProperty("checks").GetProperty("a").GetProperty("count").GetInt32().Should().Be(1);
    }

    [Test]
    public void DebugMode_ReachesTheServerSettingsAndTheProfile()
    {
        PairRunEnds();

        f.Run(Request(debug: true)).Should().Be(0);

        var toml = File.ReadAllText(Path.Combine(f.RunDir, "server", "settings.toml"));
        toml.Should().Contain("debugMode = true").And.Contain("devModeScope = \"Everyone\"");
        Verdict().GetProperty("profile").GetProperty("debugMode").GetBoolean().Should().BeTrue();
    }

    [Test]
    public void WithoutDebugMode_TheSettingsAndTheProfileStayOff()
    {
        PairRunEnds();

        f.Run(Request()).Should().Be(0);

        File.ReadAllText(Path.Combine(f.RunDir, "server", "settings.toml"))
            .Should().Contain("debugMode = false").And.NotContain("devModeScope");
        Verdict().GetProperty("profile").GetProperty("debugMode").GetBoolean().Should().BeFalse();
    }

    [Test]
    public void RunCommand_CheckpointsAndDevMode_AreRefusedForTheEconomyScenarios()
    {
        Text("run", "pods-usable", "--checkpoints", "3000").Should()
            .Contain("--checkpoints does not apply to pods-usable");
        lastCode.Should().Be(3);
        Text("run", "pods-usable", "--devmode", "a").Should().Contain("--devmode does not apply to pods-usable");
        lastCode.Should().Be(3);
    }

    [Test]
    public void RunCommand_RoutesTheDebugFlagToTheRigRequest()
    {
        static bool Routed(params string[] args) =>
            RunCommand.RigDebugMode(HarnessArgs.Parse(args), args[1] == "hosted");

        Routed("run", "pods-usable", "--debugmode").Should().BeTrue();
        Routed("run", "econ-seed-b", "--debugmode").Should().BeTrue();
        Routed("run", "pods-usable").Should().BeFalse();
        Routed("run", "hosted", "--debugmode").Should().BeFalse();
    }

    [Test]
    public void RunCommand_DebugMode_IsForHostedAndTheEconomyScenarios()
    {
        Text("run", "pair-run", "--debugmode").Should()
            .Contain("--debugmode applies to hosted and the economy scenarios");
        lastCode.Should().Be(3);
        Text("run", "replay-twice", "--debugmode").Should().Contain("--debugmode applies to hosted and the economy");
        lastCode.Should().Be(3);
        Text("run", "econ-seed-b", "--debugmode").Should().NotContain("--debugmode applies");
        Text("run", "hosted", "--debugmode").Should().NotContain("--debugmode applies");
    }

    [Test]
    public void RunCommand_RefusesTheScenariosThatBuildWithoutDebugMode()
    {
        var text = Text("run", "econ-seed-b", "--seed", "plain");
        lastCode.Should().Be(3);
        text.Should().Contain("econ-seed-b needs --debugmode");

        text = Text("run", "stock-read", "--seed", "plain");
        lastCode.Should().Be(3);
        text.Should().Contain("stock-read needs --debugmode");
    }

    [Test]
    public void RunCommand_KnowsTheEconomyScenarios()
    {
        var text = Text("run", "pods-usable", "--seed", "plain");

        lastCode.Should().Be(3);
        text.Should().NotContain("unknown scenario");
        text.Should().Contain("pods-usable needs a seed with multifaction");
        Text("run", "bogus").Should().Contain("unknown scenario").And.Contain("econ-seed-b").And.Contain("pods-usable");
    }

    [Test]
    public void RunCommand_RefusesASeedWithoutTheFactsTheScenarioReads()
    {
        f.WriteSeed("trade", true, 16, 0, 1);

        var text = Text("run", "pods-usable", "--seed", "trade");

        lastCode.Should().Be(3);
        text.Should().Contain("seed trade has no fact ").And.Contain("run facts");
        Directory.Exists(Path.Combine(f.Root, "runs")).Should().BeFalse();
    }

    [Test]
    public void RunCommand_RefusesTooFewTicks()
    {
        f.WriteSeed("trade", true, 16, 0, 1);

        var text = Text("run", "pods-usable", "--seed", "trade", "--ticks", "3000");

        lastCode.Should().Be(3);
        text.Should().Contain("at least");
    }

    [Test]
    public void RunCommand_EconSeedB_RefusesToReplaceItsOutputWithoutForce()
    {
        f.WriteSeed("econ-a", true, 16, 0);
        f.WriteSeed("econ-ab", true, 16, 0, 1);

        var text = Text("run", "econ-seed-b", "--seed", "econ-a", "--debugmode");

        lastCode.Should().Be(3);
        text.Should().Contain("seed econ-ab exists");
    }

    [Test]
    public void TheRig_WritesTheFactsIntoThePlansOfAnEconomyScenario()
    {
        f.WriteSeed("trade", true, 16, 0, 1);
        var facts = new Dictionary<string, string>
        {
            ["aFaction"] = "16", ["bFaction"] = "17", ["aMap"] = "0", ["bMap"] = "1", ["aTile"] = "7", ["bTile"] = "9",
            ["aLandX"] = "40", ["aLandZ"] = "50", ["yardX"] = "60", ["yardZ"] = "61", ["pod1"] = "501",
            ["pod2"] = "502", ["pod1Allowed"] = "511", ["pod1Forbidden"] = "512", ["pod2Item"] = "513"
        };
        new SeedFacts(facts).Write(f.Layout.SeedFacts("trade"));
        PairRunEnds();

        f.Run(new RunRequest("pods-usable", "trade", 18000, 3, StandaloneDesyncCheck.Report, LaunchMode.Batch,
            LaunchMode.Batch, false));

        var plan = File.ReadAllText(Path.Combine(f.RunDir, "a", "harness", "plan.txt"));
        plan.Should().Contain("do launch-pods 501 7 0 40,50").And.NotContain("$pod1 ");
        File.ReadAllText(Path.Combine(f.RunDir, "server", "settings.toml")).Should().Contain("autosaveInterval = 1.0");
    }
}

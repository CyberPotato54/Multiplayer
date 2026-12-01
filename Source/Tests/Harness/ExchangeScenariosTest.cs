using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The economy scenarios of stage 1 (economy plan Task 10): their plans, the frame and the seed chain.
[TestFixture]
public partial class ExchangeScenariosTest
{
    private const string RunDir = "/runs/r";

    private static readonly SeedInfo Trade = new("two-colony-trade", true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(17, 1)]);

    private static readonly SeedInfo TradeSync = new("two-colony-trade-sync", true, false, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(17, 1)]);

    private static readonly SeedInfo EconA = new("econ-a", true, true, 16, [0]);

    internal static SeedFacts AllFacts()
    {
        var values = new Dictionary<string, string>
        {
            ["aFaction"] = "16", ["bFaction"] = "17", ["aSettlement"] = "5", ["bSettlement"] = "6", ["aMap"] = "0",
            ["bMap"] = "1", ["aTile"] = "7", ["bTile"] = "9", ["aLandX"] = "40", ["aLandZ"] = "50", ["yardX"] = "60",
            ["yardZ"] = "61", ["pod1"] = "501", ["pod2"] = "502", ["pod1Allowed"] = "511", ["pod1Forbidden"] = "512",
            ["pod2Item"] = "513", ["caravan"] = "21", ["aBeacon"] = "7002", ["beaconPowered"] = "true",
            ["caravanPawns"] = "2",
            // The facts of the DLC seed (A234 L7).
            ["child"] = "901", ["animal"] = "902", ["fishZone"] = "77", ["monolith"] = "903"
        };
        for (var k = 1; k <= 5; k++)
            values["aWall" + k] = $"{10 + k},{20 + k}";
        return new SeedFacts(values);
    }

    private static ScenarioPlan Build(string name, SeedInfo? seed = null, SeedFacts? facts = null, int? ticks = null,
        LaunchMode modeA = LaunchMode.Batch, bool debug = false) =>
        ExchangeScenarios.Build(new ScenarioOptions(name, seed ?? Trade, RunDir,
            Ticks: ticks ?? ExchangeScenarios.DefaultTicks(name), Facts: facts ?? AllFacts(), ModeA: modeA,
            DebugMode: debug));

    private static string[] Lines(Plan plan) =>
        plan.Steps.Select(s =>
            $"when {s.Condition} do {s.Verb}{(s.Args.Count > 0 ? " " + string.Join(" ", s.Args) : "")}")
            .ToArray();

    [Test]
    public void EveryPlan_ParsesBack()
    {
        ExchangeScenarios.Names.Should().Equal("stock-read", "pods-usable", "econ-seed-b", "econ-seed-c",
            "stock-paused", "leave-split", "quit-window-spike", "split-owner");
        foreach (var name in ExchangeScenarios.Names)
        {
            var plan = Build(name, debug: name == "stock-paused");

            foreach (var side in new[] { plan.PlanA, plan.PlanB })
            {
                var text = PlanText.Format(side);
                var back = PlanParser.Parse(text);
                PlanText.Format(back).Should().Be(text, name);
                back.Steps.Select(s => s.Verb).Should().Equal(side.Steps.Select(s => s.Verb), name);
                back.DigestPath.Should().NotBeNull(name);
                back.Sample.Should().Be(600, name);
            }
        }
    }

    [Test]
    public void EveryPlan_ParsesBack_OnASeedWithAsyncTimeOff()
    {
        foreach (var name in ExchangeScenarios.Names.Where(n => n != "stock-paused"))
            foreach (var side in new[] { Build(name, TradeSync).PlanA, Build(name, TradeSync).PlanB })
                PlanParser.Parse(PlanText.Format(side)).Steps.Should().HaveCount(side.Steps.Count, name);
    }

    [Test]
    public void NoDigest_LeavesTheHeadersOut()
    {
        var plan = ExchangeScenarios.Build(new ScenarioOptions("pods-usable", Trade, RunDir, Facts: AllFacts(),
            Digest: false));

        plan.PlanA.DigestPath.Should().BeNull();
        plan.PlanB.DigestPath.Should().BeNull();
    }

    [Test]
    public void MissingFact_IsNamed()
    {
        var facts = AllFacts();
        var without = new SeedFacts(facts.Values.Where(p => p.Key != "pod2").ToDictionary(p => p.Key, p => p.Value));

        var act = () => Build("pods-usable", facts: without);

        act.Should().Throw<ArgumentException>().WithMessage("*pod2*");
        ExchangeScenarios.MissingFact("pods-usable", without).Should().Be("pod2");
        ExchangeScenarios.MissingFact("pods-usable", AllFacts()).Should().BeNull();
    }

    [TestCase("stock-read")]
    [TestCase("econ-seed-c")]
    public void CheckpointsAndDevMode_AreRefused(string name)
    {
        var checkpoints = () => ExchangeScenarios.Build(new ScenarioOptions(name, Trade, RunDir,
            Ticks: ExchangeScenarios.DefaultTicks(name), Facts: AllFacts(), Checkpoints: 3000));
        var devMode = () => ExchangeScenarios.Build(new ScenarioOptions(name, Trade, RunDir,
            Ticks: ExchangeScenarios.DefaultTicks(name), Facts: AllFacts(), DevMode: "a"));

        checkpoints.Should().Throw<ArgumentException>().WithMessage("--checkpoints does not apply to " + name + "*");
        devMode.Should().Throw<ArgumentException>().WithMessage("--devmode does not apply to " + name + "*");
    }

    [Test]
    public void NoFactsAtAll_NamesTheFirstFactTheScenarioReads()
    {
        var act = () => ExchangeScenarios.Build(new ScenarioOptions("stock-read", Trade, RunDir));

        act.Should().Throw<ArgumentException>()
            .WithMessage("*" + ExchangeScenarios.MissingFact("stock-read", null) + "*");
        ExchangeScenarios.MissingFact("stock-read", null).Should().NotBeNull();
        ExchangeScenarios.MissingFact("econ-seed-b", null).Should().BeNull();
    }

    [Test]
    public void PodsUsable_Steps()
    {
        var p = Build("pods-usable");

        var a = Lines(p.PlanA);
        a.Should().Contain("when timer >= 1200 do launch-pods 501 7 0 40,50");
        a.Should().Contain("when timer >= 1200 do wait-thing 0 511 landed1");
        a.Should().Contain("when timer >= 1500 do launch-pods 502 9 1 60,61");
        a.Should().Contain("when timer >= 1500 do wait-thing 1 513 landed2");
        var one = Array.IndexOf(a, "when event landed1 do expect-allowed 0 16 yes 511");
        one.Should().BeGreaterThanOrEqualTo(0);
        a.Skip(one).Take(4).Should().Equal("when event landed1 do expect-allowed 0 16 yes 511",
            "when event landed1 do expect-allowed 0 17 no 511", "when event landed1 do expect-allowed 0 16 no 512",
            "when event landed1 do expect-allowed 0 17 no 512");
        a.Skip(one + 4).Take(2).Should().Equal("when event landed2 do expect-allowed 1 17 yes 513",
            "when event landed2 do expect-allowed 1 16 no 513");
        a.Count(l => l.Contains("expect-allowed")).Should().Be(6);
        a.Should().Contain("when timer >= 18000 do mark end");
        Lines(p.PlanB).Take(2).Should().Equal("when playing do join-faction 17", "when playing do speed 3");
        p.Actions.Should().Contain(new ConsoleAt(6000, "joinpoint"));
    }

    [Test]
    public void PodsUsable_LaunchesBeforeItWaitsForTheLanding()
    {
        var a = Lines(Build("pods-usable").PlanA);

        a.ToList().IndexOf("when timer >= 1200 do launch-pods 501 7 0 40,50")
            .Should().BeLessThan(a.ToList().IndexOf("when timer >= 1200 do wait-thing 0 511 landed1"));
        a.ToList().IndexOf("when timer >= 1500 do launch-pods 502 9 1 60,61")
            .Should().BeLessThan(a.ToList().IndexOf("when timer >= 1500 do wait-thing 1 513 landed2"));
    }

    [Test]
    public void StockRead_Steps()
    {
        var p = Build("stock-read");

        var a = Lines(p.PlanA);
        a.Where(l => l.Contains(" do build ")).Should().Equal(
            "when timer >= 3000 do build 0 Wall Steel 11,21", "when timer >= 6000 do build 0 Wall Steel 12,22",
            "when timer >= 9000 do build 0 Wall Steel 13,23", "when timer >= 12000 do build 0 Wall Steel 14,24",
            "when timer >= 15000 do build 0 Wall Steel 15,25");
        a.Should().Contain("when playing do god-mode on");
        a.Should().NotContain(l => l.Contains("stock-open"));
        var b = Lines(p.PlanB);
        b.ToList().IndexOf("when playing do join-faction 17")
            .Should().BeLessThan(b.ToList().IndexOf("when playing do stock-read 16 1"));
        b.Should().Contain("when timer >= 4500 do speed 2");
        p.Actions.Should().Contain(new ConsoleAt(4500, "joinpoint"));
    }

    [Test]
    public void StockRead_Mixed_OpensTheWindowOnA()
    {
        var mixed = Lines(Build("stock-read", modeA: LaunchMode.Windowed).PlanA);

        mixed.Should().Contain("when playing do stock-open 16");
        Lines(Build("stock-read").PlanA).Should().NotContain("when playing do stock-open 16");
    }

    [TestCase("stock-read")]
    [TestCase("pods-usable")]
    public void TheFrame_AutosavesEveryMinute_AndJoinsBOnce(string name)
    {
        var p = Build(name, debug: true);

        p.Settings.AutosaveInterval.Should().Be(1f);
        p.Settings.AutosaveUnit.Should().Be(AutosaveUnit.Minutes);
        p.Settings.Multifaction.Should().BeTrue();
        p.Settings.AsyncTime.Should().BeTrue();
        p.Settings.DebugMode.Should().BeTrue();
        p.Settings.Mode.Should().Be(StandaloneDesyncCheck.Report);
        Lines(p.PlanB).Count(l => l.Contains("do rejoin")).Should().Be(1);
        Lines(p.PlanB).Should().Contain("when timer >= 9000 do rejoin");
        Lines(p.PlanB).Count(l => l.Contains("join-faction")).Should().Be(1);
        p.Actions.OfType<ConsoleAt>().Should().ContainSingle();
        p.Actions.Should().NotContain(a => a is RestartInstanceAfterQuit);
        Build(name).Settings.DebugMode.Should().BeFalse();
    }

    [TestCase("stock-read")]
    [TestCase("pods-usable")]
    public void Rejoin_SendsTheSpeedsAfterPlaying(string name)
    {
        var async = Lines(Build(name).PlanB);
        var at = Array.IndexOf(async, "when timer >= 9000 do rejoin");
        at.Should().BeGreaterThanOrEqualTo(0);
        async.Skip(at + 1).Take(3).Should().Equal("when playing do speed 3", "when playing do speed 3 0",
            "when playing do speed 3 1");
        async[at + 4].Should().Be("when timer >= 18000 do mark end");

        var sync = Lines(Build(name, TradeSync).PlanB);
        var st = Array.IndexOf(sync, "when timer >= 9000 do rejoin");
        sync[st + 1].Should().Be("when playing do speed 3");
        sync[st + 2].Should().Be("when timer >= 18000 do mark end");
    }

    [Test]
    public void ReturnSpeeds_HoldTheHeldMapAtZero()
    {
        string[] Text(IReadOnlyList<PlanStep> steps) =>
            steps.Select(s => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}").ToArray();

        Text(ExchangeScenarios.ReturnSpeeds(Trade, 3, null)).Should().Equal("playing speed 3", "playing speed 3 0",
            "playing speed 3 1");
        Text(ExchangeScenarios.ReturnSpeeds(Trade, 2, 1)).Should().Equal("playing speed 2", "playing speed 2 0",
            "playing speed 0 1");
        Text(ExchangeScenarios.ReturnSpeeds(TradeSync, 3, 1)).Should().Equal("playing speed 3");
        ExchangeScenarios.ReturnSpeeds(Trade, 3, 5).Should().HaveCount(3);
    }

    [Test]
    public void SeedChain_Plans()
    {
        var b = Build("econ-seed-b", EconA, new SeedFacts(new Dictionary<string, string>()), ticks: 9000, debug: true);

        var lines = Lines(b.PlanB);
        lines.Take(2).Should()
            .Equal("when playing do select-tile 2 3",
                "when playing do create-faction HarnessColonyB MealSurvivalPack:40");
        ExchangeScenarios.SeedTileBand.Should().Be((2, 3));
        lines.Skip(2).Should().Equal("when playing do speed 3", "when playing do speed 3 0",
            "when playing do speed 3 colony", "when playing do bind-colony b", "when playing do bind-spectators",
            "when playing do unforbid $bMap MealSurvivalPack,MedicineIndustrial",
            "when playing do god-mode on", "when playing do yard-build $bMap Wall Steel",
            "when playing do god-mode off", "when timer >= 12000 do mark end", "when event end do quit");
        Lines(b.PlanA).Should().Equal("when playing do speed 3", "when playing do speed 3 0",
            "when playing do resume-paused all 3", "when timer >= 12000 do mark end", "when event end do quit");
        b.Actions.Should().Equal(new ConsoleAfterEvent("b", "yard", 2, "joinpoint"), new ConsoleAt(9000, "joinpoint"));
        b.Output.Should().Be(new SeedOutput("econ-ab", "econ-a"));
        b.Timings!.Hang.Should().Be(TimeSpan.FromSeconds(180));
        b.Timings.Paused.Should().Be(TimeSpan.FromSeconds(180));
        b.Settings.DebugMode.Should().BeTrue();
        b.EndTick.Should().Be(9000);

        var c = Build("econ-seed-c", new SeedInfo("econ-ab", true, true, 16, [0, 1],
            [new SeedColony(16, 0), new SeedColony(17, 1)]));

        c.EndTick.Should().Be(36000);
        ExchangeScenarios.CaravanRunTicks.Should().Be(36000);
        var a = Lines(c.PlanA);
        var go = a.ToList().IndexOf("when playing do caravan-goto 21 9");
        go.Should().BeGreaterThanOrEqualTo(0);
        a[go + 1].Should().Be("when playing do wait-caravan 21 9 arrived");
        c.Actions.Should().Equal(new ConsoleAfterEvent("a", "caravan", 2, "joinpoint"),
            new ConsoleAt(36000, "joinpoint"));
        c.Output.Should().BeNull();
        Lines(c.PlanB).Should().Contain("when playing do join-faction 17");
        Lines(c.PlanB).Should().Contain("when playing do speed 3 1");
        Lines(c.PlanA).Should().Contain("when timer >= 39000 do mark end");
    }

    [Test]
    public void SeedB_AllowsItsMealsBeforeTheYard_AndTheTopUpMatchesTheBudget()
    {
        var lines = Lines(Build("econ-seed-b", EconA, new SeedFacts(new Dictionary<string, string>())).PlanB).ToList();
        // The kit's meals and medicine (ruling A96 c).
        var kit = string.Join(",", ColonyFood.KitDefs);

        // 3 colonists over 1,000,000 ticks need 89 meals; the kit's 57 leave 32, which is 4 stacks of 10.
        ExchangeScenarios.SeedBTopUp.Should().Be("MealSurvivalPack:40");
        lines.IndexOf("when playing do bind-spectators").Should()
            .BeLessThan(lines.IndexOf("when playing do unforbid $bMap " + kit));
        lines.IndexOf("when playing do unforbid $bMap " + kit).Should()
            .BeLessThan(lines.IndexOf("when playing do god-mode on"));
        lines.IndexOf("when playing do unforbid $bMap " + kit).Should()
            .BeLessThan(lines.FindIndex(l => l.Contains("do yard-build")));
        lines.Count(l => l.Contains("do unforbid")).Should().Be(1);
    }

    [Test]
    public void SeedC_IsUnchangedByTheFood()
    {
        var a = Lines(Build("econ-seed-c").PlanA).Concat(Lines(Build("econ-seed-c").PlanB));

        a.Should().NotContain(l => l.Contains("unforbid") || l.Contains("create-faction"));
    }

    private static SeedFacts WithCaravanPawns(string? pawns)
    {
        var values = AllFacts().Values.Where(p => p.Key != "caravanPawns").ToDictionary(p => p.Key, p => p.Value);
        if (pawns != null) values["caravanPawns"] = pawns;
        return new SeedFacts(values);
    }

    // A caravan of fewer than two pawns is refused before the caravan run starts (ledger ruling A93 c).

    [Test]
    public void TheCaravanRun_RequiresCaravanPawns()
    {
        ExchangeScenarios.MissingFact("econ-seed-c", WithCaravanPawns(null)).Should().Be("caravanPawns");
        ExchangeScenarios.MissingFact("econ-seed-c", AllFacts()).Should().BeNull();
        ExchangeScenarios.MissingFact("stock-read", WithCaravanPawns(null)).Should().BeNull();
    }

    [TestCase("1")]
    [TestCase("0")]
    public void ACaravanOfFewerThanTwoPawns_RefusesTheRunBeforeItStarts(string pawns)
    {
        var act = () => Build("econ-seed-c", facts: WithCaravanPawns(pawns));

        act.Should().Throw<ArgumentException>().WithMessage("*caravan 21*").WithMessage("*two-colony-trade*");
        Scenarios.FactsRefusal("econ-seed-c", Trade, WithCaravanPawns(pawns)).Should().Contain("caravan 21");
        Scenarios.FactsRefusal("econ-seed-c", Trade, WithCaravanPawns("2")).Should().BeNull();
    }

    [Test]
    public void ACaravanOfOnePawn_DoesNotRefuseARunThatNeverSendsIt()
    {
        Scenarios.FactsRefusal("stock-read", Trade, WithCaravanPawns("1")).Should().BeNull();
        Scenarios.FactsRefusal("pods-usable", Trade, WithCaravanPawns("1")).Should().BeNull();
    }

    [Test]
    public void SeedChain_TheSyncSeedMakesTheSyncOutput()
    {
        var sync = new SeedInfo("econ-a-sync", true, false, 16, [0]);

        var b = Build("econ-seed-b", sync, new SeedFacts(new Dictionary<string, string>()));

        b.Output.Should().Be(new SeedOutput("econ-ab-sync", "econ-a-sync"));
        Lines(b.PlanB).Should().NotContain("when playing do speed 3 0");
    }

    [Test]
    public void TheNamesThatStayInThePlan_AreTheOnesTheRunnerBinds()
    {
        var lines = Lines(Build("pods-usable").PlanA).Concat(Lines(Build("stock-read").PlanB))
            .Concat(Lines(Build("econ-seed-b", EconA, new SeedFacts(new Dictionary<string, string>())).PlanB));

        lines.Where(l => l.Contains('$')).Should().OnlyContain(l => l.Contains("$bMap"));
    }

    [Test]
    public void DefaultTicksAndPlannedMinutes()
    {
        ExchangeScenarios.DefaultTicks("econ-seed-b").Should().Be(9000);
        ExchangeScenarios.DefaultTicks("econ-seed-c").Should().Be(36000);
        ExchangeScenarios.DefaultTicks("pods-usable").Should().Be(18000);
        ExchangeScenarios.DefaultTicks("stock-read").Should().Be(18000);
        Scenarios.DefaultTicks("econ-seed-c").Should().Be(36000);
        // The seed-making runs play the grace after their last timer, for the join point that stores the seed.
        Scenarios.PlannedMinutes("econ-seed-b", 9000).Should()
            .Be(Guard.PlannedMinutes(9000 + SeedGeneration.JoinPointGrace) + 3);
        Scenarios.PlannedMinutes("econ-seed-c", 36000).Should().Be(15);
        Scenarios.PlannedMinutes("pods-usable", 18000).Should().Be(Guard.PlannedMinutes(18000));
    }

    [Test]
    public void Refusals_NameWhatTheScenarioNeeds()
    {
        var plain = new SeedInfo("plain", false, false, 16, [0]);

        Scenarios.Refusal("pods-usable", plain).Should().Be("pods-usable needs a seed with multifaction");
        Scenarios.Refusal("econ-seed-b", EconA).Should().BeNull();
        Scenarios.FactsRefusal("pods-usable", Trade, null)
            .Should().StartWith("seed two-colony-trade has no fact ").And.Contain("run facts");
        Scenarios.FactsRefusal("pods-usable", Trade, AllFacts()).Should().BeNull();
        Scenarios.FactsRefusal("pair-run", Trade, null).Should().BeNull();
        Scenarios.TicksRefusal("pods-usable", 3000).Should().Contain("at least");
        Scenarios.TicksRefusal("stock-read", 18000).Should().BeNull();
        Scenarios.TicksRefusal("pair-run", 10).Should().BeNull();
        Build("stock-read", ticks: 18000).Should().NotBeNull();
        var tooShort = () => Build("stock-read", ticks: 3000);
        tooShort.Should().Throw<ArgumentException>().WithMessage("*at least*");
    }

    private static SeedFacts WithBeacon(string? powered)
    {
        var values = AllFacts().Values.Where(p => p.Key != "beaconPowered").ToDictionary(p => p.Key, p => p.Value);
        if (powered != null) values["beaconPowered"] = powered;
        return new SeedFacts(values);
    }

    // A dark beacon is refused before a run that reads stock or uses the beacon starts (ledger ruling A93 b).

    [TestCase("stock-read")]
    [TestCase("econ-seed-c")]
    public void TheScenariosThatUseTheBeacon_RequireBeaconPowered(string name)
    {
        ExchangeScenarios.MissingFact(name, WithBeacon(null)).Should().Be("beaconPowered");
        ExchangeScenarios.MissingFact(name, AllFacts()).Should().BeNull();
        var act = () => Build(name, facts: WithBeacon(null));
        act.Should().Throw<ArgumentException>().WithMessage("*beaconPowered*");
    }

    [TestCase("pods-usable")]
    [TestCase("econ-seed-b")]
    public void TheScenariosThatNeverTouchTheBeacon_NeedNoBeaconPowered(string name)
    {
        ExchangeScenarios.MissingFact(name, WithBeacon(null)).Should().BeNull();
        Build(name, facts: WithBeacon("false")).Should().NotBeNull();
    }

    [TestCase("stock-read")]
    [TestCase("econ-seed-c")]
    public void ADarkBeacon_RefusesTheRunBeforeItStarts(string name)
    {
        var act = () => Build(name, facts: WithBeacon("false"));

        act.Should().Throw<ArgumentException>()
            .WithMessage("*OrbitalTradeBeacon7002*").WithMessage("*map 0*").WithMessage("*two-colony-trade*");
        Scenarios.FactsRefusal(name, Trade, WithBeacon("false")).Should().Contain("OrbitalTradeBeacon7002");
        Scenarios.FactsRefusal(name, Trade, WithBeacon(null)).Should().Contain("beaconPowered");
        Scenarios.FactsRefusal(name, Trade, AllFacts()).Should().BeNull();
    }

    [Test]
    public void ADarkBeacon_DoesNotRefuseARunThatNeverTouchesIt()
    {
        Scenarios.FactsRefusal("pods-usable", Trade, WithBeacon("false")).Should().BeNull();
    }

    [Test]
    public void DebugModeIsRequiredByTheScenariosThatBuild()
    {
        ExchangeScenarios.NeedsDebugMode("stock-read").Should().BeTrue();
        ExchangeScenarios.NeedsDebugMode("econ-seed-b").Should().BeTrue();
        ExchangeScenarios.NeedsDebugMode("pods-usable").Should().BeFalse();
        ExchangeScenarios.NeedsDebugMode("econ-seed-c").Should().BeFalse();
    }
}

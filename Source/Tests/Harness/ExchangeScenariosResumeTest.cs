using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The letter pause (ledger ruling A88): a map that a pausing letter stops stays stopped until a player presses play.
/// Role A's plans of the economy runs carry resume-paused for every map, whatever its age.
public partial class ExchangeScenariosTest
{
    private static string[] Resumes(Plan plan) =>
        Lines(plan).Where(l => l.Contains("do resume-paused")).ToArray();

    // B never carries a watcher, in its first plan or in a plan it restarts with.
    private static void AssertBHasNoResume(ScenarioPlan p, string because = "")
    {
        Resumes(p.PlanB).Should().BeEmpty(because);
        foreach (var restart in p.Actions.OfType<RestartInstanceAfterQuit>())
            Resumes(restart.Plan).Should().BeEmpty(because);
    }

    [Test]
    public void SeedC_RoleARunsOneResumePerMapAfterTheSpeedSteps()
    {
        var p = Build("econ-seed-c");

        var a = Lines(p.PlanA);
        a.Take(5).Should().Equal("when playing do speed 3", "when playing do speed 3 0", "when playing do speed 3 1",
            "when playing do resume-paused 0 3", "when playing do resume-paused 1 3");
        a[5].Should().Be("when playing do caravan-goto 21 9");
        AssertBHasNoResume(p);
    }

    [Test]
    public void SeedC_OnASeedWithoutAsyncTime_ResumesTheWorld()
    {
        var p = Build("econ-seed-c", TradeSync);

        Lines(p.PlanA).Take(3).Should().Equal("when playing do speed 3", "when playing do resume-paused world 3",
            "when playing do caravan-goto 21 9");
        Resumes(p.PlanA).Should().ContainSingle();
        AssertBHasNoResume(p);
    }

    [Test]
    public void SeedC_ResumesAtThePlanSpeed()
    {
        var p = ExchangeScenarios.Build(new ScenarioOptions("econ-seed-c", Trade, RunDir, Speed: 2,
            Facts: AllFacts()));

        Resumes(p.PlanA).Should().Equal("when playing do resume-paused 0 2", "when playing do resume-paused 1 2");
    }

    // Any pausing letter can come at any map age, and econ-seed-b makes colony B's map during the run: a ThreatBig
    // "Ancient danger" letter paused that map at map tick 12,042 (ledger ruling A91). A's one watcher covers every map,
    // the ones that open later too. B keeps none.
    [Test]
    public void SeedB_ResumesEveryMapOfAnAsyncSeed_ThoseMadeDuringTheRunToo()
    {
        var p = Build("econ-seed-b", EconA, new SeedFacts(new Dictionary<string, string>()));

        Lines(p.PlanA).Take(3).Should().Equal("when playing do speed 3", "when playing do speed 3 0",
            "when playing do resume-paused all 3");
        Resumes(p.PlanA).Should().Equal("when playing do resume-paused all 3");
        AssertBHasNoResume(p);
    }

    [Test]
    public void SeedB_OnASeedWithoutAsyncTime_ResumesTheWorld()
    {
        var sync = new SeedInfo("econ-a-sync", true, false, 16, [0]);

        var p = Build("econ-seed-b", sync, new SeedFacts(new Dictionary<string, string>()));

        Lines(p.PlanA).Take(2).Should().Equal("when playing do speed 3", "when playing do resume-paused world 3");
        Resumes(p.PlanA).Should().Equal("when playing do resume-paused world 3");
        AssertBHasNoResume(p);
    }

    [Test]
    public void SeedB_ResumesAtThePlanSpeed()
    {
        var p = ExchangeScenarios.Build(new ScenarioOptions("econ-seed-b", EconA, RunDir, Speed: 2,
            Facts: new SeedFacts(new Dictionary<string, string>())));

        Resumes(p.PlanA).Should().Equal("when playing do resume-paused all 2");
    }

    // Every economy scenario's role A watches every map of its seed, whatever age the maps have: by the all form, or
    // one step per map (caravan-delivery starts the held map's step when B lets it go).
    [Test]
    public void EveryEconomyScenario_ResumesEveryMapOfItsSeed()
    {
        foreach (var name in ExchangeScenarios.Names)
        {
            var p = Build(name, Trade, debug: name is "stock-read" or "late-join-order" or "exchange-putback" or
                "econ-seed-b" or "stock-paused");
            var targets = Resumes(p.PlanA).Select(l => l.Split(' ')[^2]).ToArray();

            if (targets.Contains("all")) continue;
            foreach (var map in Trade.MapIds)
                if (name == "stock-paused" && map == 1)
                    targets.Should().NotContain("1", "stock-paused holds B's map at speed 0 and does not resume it");
                else
                    targets.Should().Contain(map.ToString(), name);
        }
    }

    // A map may open at any age and a pausing letter can come at any map tick (the intro threat at 204,000 and the intro
    // raid at 324,000 are examples). Every economy run but the seed-b run carries
    // one watcher per seed map; the seed-b run carries the all form, which also covers the map it makes.
    private static readonly string[] ResumingScenarios =
    [
        "stock-read", "pods-usable", "econ-seed-c", "leave-split", "quit-window-spike", "split-owner"
    ];

    [Test]
    public void EveryEconomyRunButSeedB_ResumesPausedMaps_OnAnAsyncSeed()
    {
        ResumingScenarios.Concat(["econ-seed-b", "stock-paused"]).Order().Should().Equal(ExchangeScenarios.Names.Order());
        foreach (var name in ResumingScenarios)
        {
            var p = Build(name, debug: name is "stock-read");
            var lines = Lines(p.PlanA);

            // Right after the speed steps, before anything else the plan does.
            lines.Take(3).Should().Equal("when playing do speed 3", "when playing do speed 3 0",
                "when playing do speed 3 1");
            lines[3].Should().Be("when playing do resume-paused 0 3", name);
            var resumes = Resumes(p.PlanA);
            resumes.Should().Contain("when playing do resume-paused 0 3", name);
            AssertBHasNoResume(p, name);
        }
    }

    [Test]
    public void EveryEconomyRunButSeedB_ResumesTheWorld_OnASyncSeed()
    {
        foreach (var name in ResumingScenarios)
        {
            var p = Build(name, TradeSync, debug: name is "stock-read");

            Lines(p.PlanA).Take(2).Should().Equal("when playing do speed 3", "when playing do resume-paused world 3");
            Resumes(p.PlanA).Should().Equal("when playing do resume-paused world 3");
            AssertBHasNoResume(p, name);
        }
    }

    [Test]
    public void TheSeedsOfAnAsyncRun_ResumeEveryMapOnce()
    {
        var three = new SeedInfo("t3", true, true, 16, [0, 1, 4], [new SeedColony(16, 0), new SeedColony(17, 1)]);

        var p = Build("pods-usable", three);

        Resumes(p.PlanA).Should().Equal("when playing do resume-paused 0 3", "when playing do resume-paused 1 3",
            "when playing do resume-paused 4 3");
    }

    [Test]
    public void EveryPlanWithResumes_ParsesBackAndKeepsItsStepOrder()
    {
        foreach (var seed in new[] { Trade, TradeSync })
            foreach (var name in ResumingScenarios)
            {
                var plan = Build(name, seed).PlanA;
                var back = PlanParser.Parse(PlanText.Format(plan));

                back.Steps.Select(s => s.Verb).Should().Equal(plan.Steps.Select(s => s.Verb), name);
            }
    }

    [TestCase("joinpoint")]
    [TestCase("autosave")]
    [TestCase("fault-count")]
    public void TheCountedScenariosOnATwoColonySeed_ResumePausedMaps(string name)
    {
        var p = Scenarios.Build(new ScenarioOptions(name, Trade, RunDir));

        Lines(p.PlanA).Take(5).Should().Equal("when playing do speed 3", "when playing do speed 3 0",
            "when playing do speed 3 1", "when playing do resume-paused 0 3", "when playing do resume-paused 1 3");
        AssertBHasNoResume(p);

        var sync = Scenarios.Build(new ScenarioOptions(name, TradeSync, RunDir));
        Resumes(sync.PlanA).Should().Equal("when playing do resume-paused world 3");
    }

    [TestCase("joinpoint")]
    [TestCase("autosave")]
    [TestCase("fault-count")]
    [TestCase("pair-run")]
    public void AScenarioOnAOneColonySeed_HasNoResume(string name)
    {
        var p = Scenarios.Build(new ScenarioOptions(name, new SeedInfo("mf", true, true, 11, [0]), RunDir));

        Resumes(p.PlanA).Should().BeEmpty();
        AssertBHasNoResume(p);
    }
}

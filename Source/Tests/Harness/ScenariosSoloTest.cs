using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The hold and pair scenarios of the solo sessions plan, Task 11 (section 3 of the plan). Timers count from the
/// seed's start, which is 0 on these seeds unless a test says so.
public partial class ScenariosTest
{
    private static readonly SeedInfo TwoColony = new("two-colony", true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(18, 1)]);

    private static readonly string[] SoloScenarioNames =
        ["offline-hold", "hold-refuse-restart", "solo-cycles", "pair-speeds", "pair-churn", "pair-lag", "pair-long"];

    private static ScenarioPlan SoloBuild(string name, SoloOptions? solo = null, int? ticks = null,
        SeedInfo? seed = null, int checkpoints = 0) =>
        Scenarios.Build(new ScenarioOptions(name, seed ?? TwoColony, RunDir,
            Ticks: ticks ?? Scenarios.DefaultTicks(name), Solo: solo, Checkpoints: checkpoints));

    /// The plan of each role's process in order: the first plan, then the plan of each instance restart.
    private static IEnumerable<(string Role, Plan Plan)> ProcessPlans(ScenarioPlan p)
    {
        yield return ("a", p.PlanA);
        yield return ("b", p.PlanB);
        foreach (var restart in p.Actions.OfType<RestartInstanceAfterQuit>())
            yield return (restart.Role, restart.Plan);
    }

    private static RestartInstanceAfterQuit[] Restarts(ScenarioPlan p, string role) =>
        p.Actions.OfType<RestartInstanceAfterQuit>().Where(r => r.Role == role).ToArray();

    private static string[] SaveHashLines(Plan plan) => Lines(plan).Where(l => l.Contains("do savehash")).ToArray();

    [TestCase("offline-hold")]
    [TestCase("hold-refuse-restart")]
    [TestCase("solo-cycles")]
    [TestCase("pair-speeds")]
    [TestCase("pair-churn")]
    [TestCase("pair-lag")]
    [TestCase("pair-long")]
    public void SoloSettings(string name)
    {
        var p = SoloBuild(name);

        p.Settings.ExtraToml.Should().Be(Scenarios.SoloToml());
        p.Settings.Multifaction.Should().BeTrue();
        p.Settings.AsyncTime.Should().BeTrue();
        p.Settings.DebugMode.Should().BeFalse();
        p.Settings.Mode.Should().Be(StandaloneDesyncCheck.Report);
        p.Settings.AutosaveInterval.Should().Be(name == "pair-churn" ? 0f : 1f);
        p.Settings.AutosaveUnit.Should().Be(AutosaveUnit.Days);
        p.ClientSaveOnQuit.Should().Be("WhenLast");
        p.Actions[0].Should().Be(new ConsoleAt(0, "faction add HarnessA 16"));
        p.OwnMaps!["a"].Should().Equal(0);
        p.OwnMaps["b"].Should().Equal(1);
    }

    [Test]
    public void SoloToml_IsTheSS5Block()
    {
        Scenarios.SoloToml().Should().Be("[identity]\nfactions = \"Remember\"\n[lag]\nwaitSeconds = 20\n" +
                                         "[offline]\nholdMaps = true\nmapSpeed = \"Owners\"\n");
        Scenarios.SoloToml("Owned", false).Should().Contain("factions = \"Owned\"")
            .And.Contain("holdMaps = false");
    }

    [Test]
    public void SoloOptions_ChangeTheSettings()
    {
        var owned = SoloBuild("offline-hold", new SoloOptions(Factions: "Owned"));
        owned.Settings.ExtraToml.Should().Be(Scenarios.SoloToml("Owned"));

        var holdOff = SoloBuild("offline-hold", new SoloOptions(Hold: false));
        holdOff.Settings.ExtraToml.Should().Be(Scenarios.SoloToml(hold: false)).And.Contain("holdMaps = false");

        var autosaveOff = SoloBuild("offline-hold", new SoloOptions(Autosave: "off"));
        autosaveOff.Settings.AutosaveInterval.Should().Be(0f);
        autosaveOff.Settings.AutosaveUnit.Should().Be(AutosaveUnit.Days);

        var minutes = SoloBuild("offline-hold", new SoloOptions(Autosave: "7"));
        minutes.Settings.AutosaveInterval.Should().Be(7f);
        minutes.Settings.AutosaveUnit.Should().Be(AutosaveUnit.Minutes);

        var churnOn = SoloBuild("pair-churn", new SoloOptions(Autosave: "day"));
        churnOn.Settings.AutosaveInterval.Should().Be(1f);
        churnOn.Settings.AutosaveUnit.Should().Be(AutosaveUnit.Days);
    }

    [Test]
    public void FactionAdd_NamesTheSeedsFirstColony()
    {
        var other = TwoColony with { Colonies = [new SeedColony(21, 0), new SeedColony(22, 1)] };

        SoloBuild("offline-hold", seed: other).Actions[0].Should().Be(new ConsoleAt(0, "faction add HarnessA 21"));
    }

    private static IEnumerable<(string Name, ScenarioPlan Plan)> EverySoloPlan()
    {
        foreach (var name in SoloScenarioNames)
            yield return (name, SoloBuild(name));
        yield return ("solo-cycles soak", SoloBuild("solo-cycles", new SoloOptions(Cycles: 28, Stretch: 18000,
            RestartEvery: 4, KillEvery: 8, IdleGaps: [new IdleGap(60, 14)])));
        yield return ("pods-usable --solo", PodsSolo(new SoloOptions(SpeedB: 1)));
    }

    [Test]
    public void OwnMapWatchersOnly()
    {
        foreach (var (name, p) in EverySoloPlan())
        {
            foreach (var (role, plan) in ProcessPlans(p))
            {
                var own = role == "a" ? "0" : "1";
                var other = role == "a" ? "1" : "0";
                var watchers = plan.Steps.Where(s => s.Verb == "resume-paused").Select(s => s.Args[0]).ToList();
                watchers.Should().OnlyContain(w => w == own, $"{name} {role}");
                // S2's steps 2 and 4 are the only speeds a plan sends to the other role's map.
                var foreign = plan.Steps.Count(s => s.Verb == "speed" && s.Args.Count == 2 && s.Args[1] == other);
                foreign.Should().Be(name == "hold-refuse-restart" && role == "b" && plan == p.PlanB ? 2 : 0,
                    $"{name} {role}");
            }

            // Each role's first process watches its own map.
            p.PlanA.Steps.Should().Contain(s => s.Verb == "resume-paused" && s.Args[0] == "0", name);
            p.PlanB.Steps.Should().Contain(s => s.Verb == "resume-paused" && s.Args[0] == "1", name);
        }
    }

    [Test]
    public void HoldRefuseRestart_SendsTheOtherMapsSpeedOnlyInSteps2And4()
    {
        var p = SoloBuild("hold-refuse-restart");

        Lines(p.PlanB).Where(l => l.Contains("do speed") && l.EndsWith(" 0")).Should()
            .Equal("when timer >= 3000 do speed 3 0", "when timer >= 7800 do speed 1 0");
        Lines(p.PlanA).Should().NotContain(l => l.Contains("do speed") && l.EndsWith(" 1"));
    }

    [Test]
    public void SpeedSteps_RetargetTheWatcher()
    {
        foreach (var (name, p) in EverySoloPlan())
            foreach (var (role, plan) in ProcessPlans(p))
                for (var i = 0; i < plan.Steps.Count; i++)
                {
                    var step = plan.Steps[i];
                    if (step.Verb != "speed" || step.Args.Count != 2 || step.Args[0] == "0") continue;
                    var map = step.Args[1];
                    // S2's refused speeds go to the other role's map, which this role never watches (K8).
                    if (map != (role == "a" ? "0" : "1")) continue;
                    var found = false;
                    for (var j = i + 1; j < plan.Steps.Count; j++)
                    {
                        var next = plan.Steps[j];
                        if (next.Verb == "speed" && next.Args.Count == 2 && next.Args[1] == map) break;
                        if (next.Verb == "resume-paused" && next.Args[0] == map && next.Args[1] == step.Args[0])
                        {
                            found = true;
                            break;
                        }
                    }

                    found.Should().BeTrue($"{name} {role}: step {i + 1} (speed {step.Args[0]} {map}) has no watcher after it");
                }
    }

    [Test]
    public void OfflineHold_Plan()
    {
        var p = SoloBuild("offline-hold");

        Lines(p.PlanA).Should().Equal(
            "when playing do join-faction 16", "when playing do speed 3", "when playing do speed 3 0",
            "when playing do resume-paused 0 3", "when timer >= 1200 do yard-build 0 Wall Steel nowait",
            "when tick == 7200 do savehash xml", "when timer >= 9000 do chat /offline",
            "when tick == 9600 do savehash xml", "when timer >= 18000 do mark end", "when event end do quit");
        Lines(p.PlanB).Should().Equal(
            "when playing do join-faction 18", "when playing do speed 3", "when playing do speed 3 1",
            "when playing do resume-paused 1 3", "when timer += 600 do yard-build 1 Wall Steel nowait",
            "when timer >= 6000 do quit-save", "when menu do quit");

        var restart = Restarts(p, "b").Should().ContainSingle().Subject;
        restart.DelaySeconds.Should().Be(60);
        restart.AfterExitOf.Should().BeNull();
        restart.AfterPlayingOf.Should().BeNull();
        Lines(restart.Plan).Should().Equal(
            "when playing do join-faction 18", "when timer += 600 do speed 3 1", "when playing do speed 3",
            "when playing do resume-paused 1 3", "when playing do chat /offline", "when timer >= 18000 do mark end",
            "when event end do quit");

        p.Actions.OfType<ConsoleAt>().Select(c => (c.Tick, c.Command)).Should().Equal(
            (0, "faction add HarnessA 16"), (6600, "joinpoint"), (8400, "joinpoint"));
        p.HeldHashes.Should().Equal(new HeldHash("a", 1, 7200, 9600));
        p.EndTick.Should().Be(18000);
        Scenarios.PlannedMinutes("offline-hold", 18000).Should().Be(10);
    }

    [Test]
    public void OfflineHold_MovesByTheSeedStart()
    {
        var p = SoloBuild("offline-hold", seed: TwoColony with { StartTimer = 9119 });

        p.HeldHashes.Should().Equal(new HeldHash("a", 1, 16319, 18719));
        p.Actions.OfType<ConsoleAt>().Select(c => c.Tick).Should().Equal(9119, 15719, 17519);
        Lines(p.PlanA).Should().Contain("when tick == 16319 do savehash xml")
            .And.Contain("when timer >= 10319 do yard-build 0 Wall Steel nowait");
        Lines(p.PlanB).Should().Contain("when timer >= 15119 do quit-save");
        Lines(Restarts(p, "b")[0].Plan).Should().Contain("when timer >= 27119 do mark end");
    }

    [Test]
    public void HoldRefuseRestart_Plan()
    {
        var p = SoloBuild("hold-refuse-restart");

        Lines(p.PlanA).Should().Equal(
            "when playing do join-faction 16", "when playing do speed 3", "when playing do speed 3 0",
            "when playing do resume-paused 0 3", "when timer >= 1200 do yard-build 0 Wall Steel nowait",
            "when timer >= 6000 do quit-save", "when menu do quit");
        Lines(p.PlanB).Should().Equal(
            "when playing do join-faction 18", "when playing do speed 3", "when playing do speed 3 1",
            "when playing do resume-paused 1 3", "when timer += 600 do yard-build 1 Wall Steel nowait",
            "when timer >= 3000 do speed 3 0", "when timer >= 3000 do chat /pause", "when timer >= 7800 do speed 1 0",
            "when timer >= 9000 do quit-save", "when menu do quit");

        var a = Restarts(p, "a").Should().ContainSingle().Subject;
        a.AfterExitOf.Should().Be("b");
        a.AfterPlayingOf.Should().BeNull();
        a.DelaySeconds.Should().Be(30);
        Lines(a.Plan).Should().Equal(
            "when playing do join-faction 16", "when timer += 600 do speed 3 0", "when playing do speed 3",
            "when playing do resume-paused 0 3", "when timer += 1800 do chat /offline",
            "when timer >= 24000 do mark end", "when event end do quit");
        var b = Restarts(p, "b").Should().ContainSingle().Subject;
        b.AfterPlayingOf.Should().Be("a");
        b.AfterExitOf.Should().BeNull();
        b.DelaySeconds.Should().Be(90);
        Lines(b.Plan).Should().Equal(
            "when playing do join-faction 18", "when timer += 600 do speed 3 1", "when playing do speed 3",
            "when playing do resume-paused 1 3", "when timer >= 24000 do mark end", "when event end do quit");

        p.Actions.OfType<RestartServerInGap>().Should().Equal(new RestartServerInGap(1));
        p.Actions[0].Should().Be(new ConsoleAt(0, "faction add HarnessA 16"));
        p.EndTick.Should().Be(24000);
        Scenarios.PlannedMinutes("hold-refuse-restart", 24000).Should().Be(14);
    }

    [Test]
    public void PairSpeeds_Plan()
    {
        var p = SoloBuild("pair-speeds", checkpoints: 6000);

        Lines(p.PlanA).Should().Equal(
            "when playing do join-faction 16", "when playing do speed 3", "when playing do speed 2 0",
            "when playing do resume-paused 0 2", "when timer >= 1200 do yard-build 0 Wall Steel nowait",
            "when timer >= 6000 do speed 0 0", "when tick == 6000 do savehash",
            "when timer >= 12000 do speed 3 0", "when timer >= 12000 do resume-paused 0 3",
            "when tick == 12000 do savehash", "when timer >= 18000 do mark end", "when event end do quit");
        Lines(p.PlanB).Should().Equal(
            "when playing do join-faction 18", "when playing do speed 3", "when playing do speed 1 1",
            "when playing do resume-paused 1 1", "when timer += 600 do yard-build 1 Wall Steel nowait",
            "when timer >= 6000 do speed 2 1", "when timer >= 6000 do resume-paused 1 2", "when tick == 6000 do savehash",
            "when timer >= 12000 do speed 1 1", "when timer >= 12000 do resume-paused 1 1",
            "when tick == 12000 do savehash", "when timer >= 18000 do mark end", "when event end do quit");
        p.Actions.Should().Equal(new ConsoleAt(0, "faction add HarnessA 16"));
        Scenarios.PlannedMinutes("pair-speeds", 18000).Should().Be(9);
    }

    [Test]
    public void PairChurn_Plan()
    {
        var p = SoloBuild("pair-churn");

        Lines(p.PlanA).Should().Equal(
            "when playing do join-faction 16", "when playing do speed 3", "when playing do speed 3 0",
            "when playing do resume-paused 0 3", "when timer >= 1200 do yard-build 0 Wall Steel nowait",
            "when tick == 3000 do savehash", "when timer >= 4000 do world-view on", "when timer >= 4300 do world-view off",
            "when tick == 13500 do savehash", "when tick == 16500 do savehash", "when timer >= 18000 do quit");
        Lines(p.PlanB).Should().Equal(
            "when playing do join-faction 18", "when playing do speed 2", "when playing do speed 2 1",
            "when playing do resume-paused 1 2", "when timer += 600 do yard-build 1 Wall Steel nowait",
            "when tick == 3000 do savehash", "when timer >= 6000 do quit-save", "when menu do quit");

        var b = Restarts(p, "b").Should().ContainSingle().Subject;
        b.DelaySeconds.Should().Be(45);
        Lines(b.Plan).Should().Equal(
            "when playing do join-faction 18", "when timer += 600 do speed 2 1", "when playing do speed 2",
            "when playing do resume-paused 1 2", "when tick == 13500 do savehash", "when timer >= 14000 do rejoin",
            "when timer += 600 do speed 2 1", "when playing do resume-paused 1 2", "when tick == 16500 do savehash",
            "when tick == 25000 do savehash", "when timer >= 26000 do mark end", "when event end do quit");
        var a = Restarts(p, "a").Should().ContainSingle().Subject;
        a.DelaySeconds.Should().Be(30);
        Lines(a.Plan).Should().Equal(
            "when playing do join-faction 16", "when timer += 600 do speed 3 0", "when playing do speed 3",
            "when playing do resume-paused 0 3", "when tick == 25000 do savehash", "when timer >= 26000 do mark end",
            "when event end do quit");

        p.Actions.OfType<ConsoleAt>().Select(c => (c.Tick, c.Command)).Should().Equal(
            (0, "faction add HarnessA 16"), (12000, "joinpoint"));
        p.CheckpointTicks.Should().Equal(3000, 13500, 16500, 25000);
        p.EndTick.Should().Be(26000);
        p.Settings.AutosaveInterval.Should().Be(0f);
        Scenarios.PlannedMinutes("pair-churn", 26000).Should().Be(13);
    }

    [Test]
    public void PairLag_Plan()
    {
        var p = SoloBuild("pair-lag");

        Lines(p.PlanB).Should().Equal(
            "when playing do join-faction 18", "when playing do speed 1", "when playing do speed 1 1",
            "when playing do resume-paused 1 1", "when timer += 600 do yard-build 1 Wall Steel nowait",
            "when timer >= 6000 do stall 40", "when timer >= 12000 do throttle 40 120",
            "when timer >= 18000 do mark end", "when event end do quit");
        Lines(p.PlanA).Should().Contain("when playing do speed 3 0").And.Contain("when playing do resume-paused 0 3");
        Scenarios.PlannedMinutes("pair-lag", 18000).Should().Be(9);
    }

    [Test]
    public void PairLong_Plan()
    {
        var p = SoloBuild("pair-long", checkpoints: 30000);

        p.EndTick.Should().Be(240000);
        // The first yard of each role must find a square; the seven after it are optional (Night 1 row 17: the 120 by
        // 120 map of the two-colony seed holds fewer than eight yards).
        const string Opt = " nowait optional";
        Lines(p.PlanA).Where(l => l.Contains("do yard-build")).Should().Equal(
            "when timer >= 1200 do yard-build 0 Wall Steel nowait",
            "when timer >= 30000 do yard-build 0 Wall Steel" + Opt,
            "when timer >= 60000 do yard-build 0 Wall Steel" + Opt,
            "when timer >= 90000 do yard-build 0 Wall Steel" + Opt,
            "when timer >= 120000 do yard-build 0 Wall Steel" + Opt,
            "when timer >= 150000 do yard-build 0 Wall Steel" + Opt,
            "when timer >= 180000 do yard-build 0 Wall Steel" + Opt,
            "when timer >= 210000 do yard-build 0 Wall Steel" + Opt);
        Lines(p.PlanB).Where(l => l.Contains("do yard-build")).Should().HaveCount(8)
            .And.OnlyContain(l => l.EndsWith(" nowait") || l.EndsWith(Opt));
        Lines(p.PlanB).Where(l => l.Contains("do yard-build") && l.EndsWith(Opt)).Should().HaveCount(7);
        Lines(p.PlanA).Should().Contain("when playing do speed 3 0");
        Lines(p.PlanB).Should().Contain("when playing do speed 2 1").And.Contain("when playing do resume-paused 1 2");
        p.Actions.OfType<ConsoleAt>().Select(c => (c.Tick, c.Command)).Should().Equal(
            (0, "faction add HarnessA 16"), (60000, "joinpoint"), (120000, "joinpoint"), (180000, "joinpoint"));
        SaveHashLines(p.PlanA).Should().HaveCount(7).And.Contain("when tick == 210000 do savehash");
        SaveHashLines(p.PlanB).Should().HaveCount(7);
        p.Actions.Should().NotContain(a => a is RestartInstanceAfterQuit || a is RestartServerInGap);
        Scenarios.PlannedMinutes("pair-long", 240000).Should().Be(83);
    }

    // Night 1 row 17 ran without --checkpoints, so "checkpoints equal" and the checkpoint part of M9 went unmeasured.
    [Test]
    public void PairLong_CheckpointsEveryThirtyThousandTicksByDefault()
    {
        Scenarios.DefaultCheckpoints("pair-long").Should().Be(30000);
        foreach (var other in Scenarios.Names.Where(n => n != "pair-long"))
            Scenarios.DefaultCheckpoints(other).Should().Be(0, other);
        Scenarios.CheckpointTimers("pair-long", TwoColony, Scenarios.DefaultCheckpoints("pair-long"), 240000)
            .Should().Equal(30000, 60000, 90000, 120000, 150000, 180000, 210000);
    }

    [Test]
    public void PlannedMinutes_FollowTheTable()
    {
        Scenarios.PlannedMinutes("solo-cycles", 32400).Should().Be(22);
        Scenarios.PlannedMinutes("pods-usable", 18000, new SoloOptions()).Should().Be(Guard.PlannedMinutes(18000));
        Scenarios.PlannedMinutes("pair-run", 18000).Should().Be(8);
    }

    [Test]
    public void DefaultTicks_OfTheNewScenarios()
    {
        Scenarios.DefaultTicks("offline-hold").Should().Be(18000);
        Scenarios.DefaultTicks("hold-refuse-restart").Should().Be(24000);
        Scenarios.DefaultTicks("pair-speeds").Should().Be(18000);
        Scenarios.DefaultTicks("pair-churn").Should().Be(26000);
        Scenarios.DefaultTicks("pair-lag").Should().Be(18000);
        Scenarios.DefaultTicks("pair-long").Should().Be(240000);
        Scenarios.DefaultTicks("solo-cycles").Should().Be(32400);
    }

    [Test]
    public void TicksRefusal_ForTheFixedFrames()
    {
        Scenarios.TicksRefusal("offline-hold", 9000).Should().Be("offline-hold needs --ticks of at least 18000");
        Scenarios.TicksRefusal("pair-churn", 25999).Should().Be("pair-churn needs --ticks of at least 26000");
        Scenarios.TicksRefusal("offline-hold", 18000).Should().BeNull();
        Scenarios.TicksRefusal("pair-long", 6000).Should().BeNull();
    }

    [Test]
    public void Refusal_NeedsAsyncTimeMultifactionAndTwoColonies()
    {
        var oneColony = new SeedInfo("mf", true, true, 11, [0], [new SeedColony(11, 0)]);
        var noAsync = TwoColony with { AsyncTime = false };
        var plain = new SeedInfo("plain", false, false, 0, [0]);

        foreach (var name in SoloScenarioNames)
        {
            var text = $"{name} needs a seed with async time, multifaction and two colonies";
            Scenarios.Refusal(name, oneColony).Should().Be(text);
            Scenarios.Refusal(name, noAsync).Should().Be(text);
            Scenarios.Refusal(name, plain).Should().Be(text);
            Scenarios.Refusal(name, TwoColony).Should().BeNull();
        }

        var act = () => SoloBuild("offline-hold", seed: oneColony);
        act.Should().Throw<ArgumentException>().WithMessage("offline-hold needs a seed with async time*");
    }

    [Test]
    public void NewScenarios_AreInTheNamesList()
    {
        foreach (var name in SoloScenarioNames)
        {
            Scenarios.Names.Should().Contain(name);
            Scenarios.AllNames.Should().Contain(name);
        }
    }

    [Test]
    public void CheckpointsFlag_AddsSavehashStepsToBothRoles()
    {
        var p = SoloBuild("pair-lag", checkpoints: 6000);

        SaveHashLines(p.PlanA).Should().Equal("when tick == 6000 do savehash", "when tick == 12000 do savehash");
        SaveHashLines(p.PlanB).Should().Equal("when tick == 6000 do savehash", "when tick == 12000 do savehash");
    }

    private static SeedFacts PodsFacts() => new(new Dictionary<string, string>
    {
        ["aFaction"] = "16", ["bFaction"] = "17", ["aSettlement"] = "5", ["bSettlement"] = "6", ["aMap"] = "0",
        ["bMap"] = "1", ["aTile"] = "7", ["bTile"] = "9", ["aLandX"] = "40", ["aLandZ"] = "50", ["yardX"] = "60",
        ["yardZ"] = "61", ["pod1"] = "501", ["pod2"] = "502", ["pod1Allowed"] = "511", ["pod1Forbidden"] = "512",
        ["pod2Item"] = "513"
    });

    private static readonly SeedInfo TradeSeed = new("two-colony-trade", true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(17, 1)]);

    private static ScenarioPlan PodsSolo(SoloOptions solo) =>
        Scenarios.Build(new ScenarioOptions("pods-usable", TradeSeed, RunDir, Facts: PodsFacts(), Solo: solo));

    [Test]
    public void PodsUsableSolo_Plan()
    {
        var p = PodsSolo(new SoloOptions(SpeedB: 1));

        p.Settings.ExtraToml.Should().Be(Scenarios.SoloToml());
        p.Settings.AutosaveInterval.Should().Be(1f);
        p.Settings.AutosaveUnit.Should().Be(AutosaveUnit.Days);
        p.Settings.DebugMode.Should().BeFalse();
        p.ClientSaveOnQuit.Should().Be("WhenLast");
        p.CheckpointTicks.Should().Equal(3000, 7500, 12000, 16500);
        p.OwnMaps!["a"].Should().Equal(0);
        p.OwnMaps["b"].Should().Equal(1);
        p.Actions.OfType<ConsoleAt>().Select(c => (c.Tick, c.Command)).Should().Equal(
            (0, "faction add HarnessA 16"), (6000, "joinpoint"));

        var a = Lines(p.PlanA);
        a.Take(4).Should().Equal("when playing do speed 3", "when playing do speed 3 0",
            "when playing do resume-paused 0 3", "when timer >= 1200 do launch-pods 501 7 0 40,50");
        a.Should().Contain("when timer >= 1200 do wait-thing 0 511 landed1")
            .And.NotContain(l => l.StartsWith("when playing do join-faction"));
        a.Should().Contain("when tick == 3000 do savehash").And.Contain("when tick == 16500 do savehash");

        var b = Lines(p.PlanB);
        b.Should().Equal(
            "when playing do join-faction 17", "when playing do speed 1", "when playing do speed 1 1",
            "when playing do resume-paused 1 1", "when tick == 3000 do savehash", "when tick == 7500 do savehash",
            "when timer >= 9000 do rejoin", "when timer += 600 do speed 1 1", "when playing do resume-paused 1 1",
            "when tick == 12000 do savehash", "when tick == 16500 do savehash", "when timer >= 18000 do mark end",
            "when event end do quit");
    }

    [Test]
    public void PodsUsableSolo_LaunchesTheSecondPodsAfterBIsOnline()
    {
        var p = PodsSolo(new SoloOptions());
        var a = Lines(p.PlanA);

        a.Should().Contain("when timer >= 2700 do launch-pods 502 9 1 60,61")
            .And.Contain("when timer >= 2700 do wait-thing 1 513 landed2");
        a.Should().Contain("when timer >= 1200 do launch-pods 501 7 0 40,50");
        Lines(p.PlanB).Should().Contain("when playing do speed 3 1");
    }

    [Test]
    public void PodsUsableWithoutSolo_IsUnchanged()
    {
        var p = Scenarios.Build(new ScenarioOptions("pods-usable", TradeSeed, RunDir, Facts: PodsFacts()));

        p.OwnMaps.Should().BeNull();
        p.CheckpointTicks.Should().BeNull();
        p.ClientSaveOnQuit.Should().Be("Never");
        p.Settings.ExtraToml.Should().BeNull();
        p.Actions.Should().Equal(new ConsoleAt(6000, "joinpoint"));
    }

    [Test]
    public void PodsUsableSolo_NeedsTwoColonies()
    {
        var act = () => Scenarios.Build(new ScenarioOptions("pods-usable",
            TradeSeed with { Colonies = [new SeedColony(16, 0)] }, RunDir, Facts: PodsFacts(), Solo: new SoloOptions()));

        act.Should().Throw<ArgumentException>().WithMessage("pods-usable --solo needs a seed with async time*");
    }

    [Test]
    public void PodsUsableSolo_MovesByTheSeedStart()
    {
        var p = Scenarios.Build(new ScenarioOptions("pods-usable", TradeSeed with { StartTimer = 39000 }, RunDir,
            Facts: PodsFacts(), Solo: new SoloOptions()));

        p.CheckpointTicks.Should().Equal(42000, 46500, 51000, 55500);
        p.Actions.OfType<ConsoleAt>().Select(c => c.Tick).Should().Equal(39000, 45000);
        Lines(p.PlanB).Should().Contain("when tick == 42000 do savehash").And.Contain("when timer >= 48000 do rejoin");
    }

    [Test]
    public void EveryNewPlan_ParsesBack()
    {
        foreach (var (name, p) in EverySoloPlan())
            foreach (var (role, plan) in ProcessPlans(p))
            {
                var text = PlanText.Format(plan);
                var back = PlanParser.Parse(text);
                PlanText.Format(back).Should().Be(text, $"{name} {role}");
                back.Steps.Select(s => s.Verb).Should().Equal(plan.Steps.Select(s => s.Verb), $"{name} {role}");
            }
    }
}

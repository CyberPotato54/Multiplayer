using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The scenarios of the visit link (plan visit-link, Tasks 26a and 26b). Every number of a row is an offset from the
/// lead-in L, so the tests write `L + n`.
[TestFixture]
public class VisitScenariosTest
{
    private const string RunDir = "/runs/r";
    private const int Fa = 16, Fb = 18, AMap = 0, BMap = 1;
    private const int L = VisitScenarios.LeadIn;

    private static readonly string[] Gate =
        ["vl1", "vl1b", "vl1s", "vl2", "vl3", "vl4", "vl5", "vl6", "vl14", "vl14v"];

    private static readonly string[] Rest =
    [
        "vl7", "vl7r", "vl8", "vl9", "vl10", "vl11", "vl12", "vl13", "vl15", "vl16", "vl17", "vl18", "vl19"
    ];

    private static readonly string[] All = Gate.Concat(Rest).ToArray();

    private static readonly SeedInfo Two = new("two-colony", true, true, Fa, [AMap, BMap],
        [new SeedColony(Fa, AMap), new SeedColony(Fb, BMap)]);

    private static readonly SeedInfo TwoLw = Two with { Name = "two-colony-lw" };

    private static SeedInfo SeedFor(string name) => name is "vl14v" or "vl16" ? TwoLw : Two;

    // vl12 runs with A windowed and B batch (`--mixed`).
    private static ScenarioPlan Build(string name, SeedInfo? seed = null) =>
        Scenarios.Build(new ScenarioOptions(name, seed ?? SeedFor(name), RunDir, Ticks: Scenarios.DefaultTicks(name),
            ModeA: name == "vl12" ? LaunchMode.Windowed : LaunchMode.Batch));

    private static string Line(PlanStep s) =>
        $"{s.Condition} {s.Verb}{(s.Args.Count > 0 ? " " + string.Join(" ", s.Args) : "")}";

    private static string[] Lines(Plan plan) => plan.Steps.Select(Line).ToArray();

    private static string At(int offset) => $"timer >= {L + offset}";

    private static string Tick(int offset) => $"tick == {L + offset}";

    private static IEnumerable<(string Role, Plan Plan)> ProcessPlans(ScenarioPlan p)
    {
        yield return ("a", p.PlanA);
        yield return ("b", p.PlanB);
        foreach (var restart in p.Actions.OfType<RestartInstanceAfterQuit>())
            yield return (restart.Role, restart.Plan);
    }

    private static IEnumerable<RestartInstanceAfterQuit> Restarts(ScenarioPlan p) =>
        p.Actions.OfType<RestartInstanceAfterQuit>();

    private static LinkExpect Expect(ScenarioPlan p, string name, string? role = null) =>
        p.LinkExpects!.Single(x => x.Name == name && x.Role == role);

    private static IEnumerable<PlanStep> Steps(ScenarioPlan p) => ProcessPlans(p).SelectMany(x => x.Plan.Steps);

    [Test]
    public void Names_HaveTheGateScenarios()
    {
        VisitScenarios.Names.Should().BeEquivalentTo(All);
        foreach (var name in All)
        {
            Scenarios.AllNames.Should().Contain(name);
            Scenarios.Names.Should().NotContain(name);
            Build(name).Name.Should().Be(name);
        }
    }

    [Test]
    public void DefaultTicks_IsLeadInPlusN()
    {
        Scenarios.DefaultTicks("vl1").Should().Be(6600);
        Scenarios.DefaultTicks("vl5").Should().Be(12900);
        foreach (var name in All)
            Scenarios.DefaultTicks(name).Should().BeGreaterThan(L).And.NotBe(18000);
        Scenarios.DefaultTicks("vl7").Should().Be(L + 12000);
        Scenarios.DefaultTicks("vl19").Should().Be(L + 7200);
        Build("vl5").EndTick.Should().Be(12900);
    }

    [Test]
    public void EveryVl_NeedsDebugModeAndTwoColonies()
    {
        var oneColony = new SeedInfo("mf", true, true, 11, [0], [new SeedColony(11, 0)]);
        var noAsync = Two with { AsyncTime = false };
        var noMulti = Two with { Multifaction = false };
        var plain = new SeedInfo("plain", false, false, 0, [0]);
        foreach (var name in All)
        {
            var text = $"{name} needs a seed with async time, multifaction and two colonies";
            foreach (var bad in new[] { oneColony, noAsync, noMulti, plain })
            {
                Scenarios.Refusal(name, bad).Should().Be(text);
                var act = () => Build(name, bad);
                act.Should().Throw<ArgumentException>().WithMessage(text + "*");
            }

            Scenarios.NeedsDebugMode(name).Should().BeTrue();
        }

        Scenarios.NeedsDebugMode("pair-run").Should().BeFalse();
        Scenarios.NeedsDebugMode("stock-read").Should().BeTrue();
    }

    [Test]
    public void LwRows_RefuseASeedThatIsNotTwoColonyLw()
    {
        foreach (var lw in new[] { "vl14v", "vl16" })
        {
            Scenarios.Refusal(lw, Two).Should().Be($"{lw} needs the seed two-colony-lw");
            Scenarios.Refusal(lw, TwoLw).Should().BeNull();
            var act = () => Build(lw, Two);
            act.Should().Throw<ArgumentException>().WithMessage($"{lw} needs the seed two-colony-lw*");
        }

        foreach (var name in All.Where(n => n is not ("vl14v" or "vl16")))
            Scenarios.Refusal(name, Two).Should().BeNull();
    }

    [Test]
    public void Settings_AreTheCommonHead()
    {
        foreach (var name in All)
        {
            var s = Build(name).Settings;
            var everyone = name is "vl14" or "vl14v";
            var toml = everyone
                ? VisitScenarios.VisitToml.Replace("mapSpeed = \"Owners\"", "mapSpeed = \"Everyone\"")
                : VisitScenarios.VisitToml;
            if (name == "vl17") toml = toml.Replace("holdMaps = true", "holdMaps = false");
            s.ExtraToml.Should().Be(toml, name);
            s.DebugMode.Should().BeTrue();
            s.AutosaveInterval.Should().Be(0f, name);
            s.TimeControl.Should().Be(name is "vl14v" or "vl16" ? "LowestWins" : null);
        }

        VisitScenarios.VisitToml.Should().Be("[identity]\nfactions = \"Remember\"\n[lag]\nwaitSeconds = 20\n" +
                                             "[offline]\nholdMaps = true\nmapSpeed = \"Owners\"\n");
        Build("vl6").Settings.ExtraToml.Should().Contain("holdMaps = true");
        Multiplayer.Harness.ServerSettingsWriter.Toml(Build("vl14v").Settings).Should()
            .Contain("timeControl = \"LowestWins\"");
    }

    [Test]
    public void TheFactionAddAction_IsTheFirstAction()
    {
        foreach (var name in All)
            Build(name).Actions[0].Should().Be(new ConsoleAt(0, $"faction add HarnessA {Fa}"));
    }

    [Test]
    public void WatcherRows_AreExactlyTheListedRows()
    {
        var watchers = new Dictionary<string, (bool A, bool B)>
        {
            ["vl1"] = (true, true), ["vl1s"] = (true, false), ["vl3"] = (true, true), ["vl4"] = (true, true),
            ["vl10"] = (true, true), ["vl11"] = (true, true), ["vl12"] = (true, true), ["vl13"] = (true, true),
            ["vl15"] = (true, true), ["vl17"] = (true, true), ["vl18"] = (true, true), ["vl19"] = (true, true)
        };
        var baseline = new Dictionary<string, (int A, int B)> { ["vl1"] = (2, 1), ["vl1b"] = (0, 1), ["vl1s"] = (2, 1),
            ["vl3"] = (1, 2), ["vl7"] = (4, 0), ["vl7r"] = (0, 4), ["vl12"] = (2, 1) };
        foreach (var name in All)
        {
            var p = Build(name);
            var (wa, wb) = watchers.GetValueOrDefault(name);
            var (ba, bb) = baseline.GetValueOrDefault(name, (1, 1));
            foreach (var (role, plan) in ProcessPlans(p))
            {
                var count = plan.Steps.Count(s => s.Verb == "resume-paused");
                var wants = plan == p.PlanA ? wa : plan == p.PlanB && wb;
                count.Should().Be(wants ? 1 : 0, $"{name} {role}");
                if (!wants) continue;
                var own = role == "a" ? AMap : BMap;
                var speed = role == "a" ? ba : bb;
                var lines = Lines(plan);
                var at = Array.IndexOf(lines, $"timer += 0 resume-paused {own} {speed}");
                at.Should().BeGreaterThan(0);
                lines[at - 1].Should().Be($"timer += 600 speed {speed} {own}");
            }
        }
    }

    [Test]
    public void EveryRole_StartsRelativeToItsOwnPlaying()
    {
        foreach (var name in All)
        {
            var p = Build(name);
            foreach (var (role, plan) in ProcessPlans(p))
            {
                var own = role == "a" ? Fa : Fb;
                var start = plan.Steps.TakeWhile(s => s.Condition.Kind is ConditionKind.Playing
                    or ConditionKind.TimerAfter).Select(Line).ToList();
                var head = name == "vl1s" && role == "b"
                    ? new[] { "playing devmode 1", "playing bind-spectators", "playing join-faction $spectators" }
                    : ["playing devmode 1", $"playing join-faction {own}"];
                if (name == "vl13") head = [.. head, "playing visit-limit 600"];
                start.Take(head.Length).Should().Equal(head, $"{name} {role}");
                var delay = ReferenceEquals(plan, p.PlanA) || ReferenceEquals(plan, p.PlanB) ? 600 : 300;
                if (start.Count > head.Length)
                    start[head.Length].Should().MatchRegex($@"^timer \+= {delay} (speed|vote) ");
            }
        }
    }

    [Test]
    public void EveryRole_HasABaselineSpeedStep()
    {
        var baseline = new Dictionary<string, (int? A, int? B)>
        {
            ["vl1"] = (2, 1), ["vl1b"] = (0, 1), ["vl1s"] = (2, null), ["vl3"] = (1, 2), ["vl7"] = (4, 0),
            ["vl7r"] = (0, 4), ["vl12"] = (2, 1)
        };
        foreach (var name in All)
        {
            var p = Build(name);
            var (ba, bb) = baseline.GetValueOrDefault(name, (1, 1));
            var at = name == "vl13" ? 3 : 2;
            Lines(p.PlanA)[at].Should().Be($"timer += 600 speed {ba} {AMap}");
            if (bb is { } b)
                Lines(p.PlanB)[at].Should().Be($"timer += 600 speed {b} {BMap}");
            else
                p.PlanB.Steps.Any(s => s.Verb == "speed").Should().BeFalse();
            foreach (var restart in Restarts(p))
            {
                var map = restart.Role == "a" ? AMap : BMap;
                Lines(restart.Plan)[2].Should().Be(name == "vl16"
                    ? $"timer += 300 vote 1 {map}"
                    : $"timer += 300 speed 1 {map}");
            }
        }
    }

    [Test]
    public void EveryScenarioStep_IsAtOrAfterTheLeadIn()
    {
        foreach (var name in All)
        {
            var p = Build(name);
            foreach (var (role, plan) in ProcessPlans(p))
                foreach (var s in plan.Steps.Where(s => s.Condition.Kind is ConditionKind.TimerAtLeast
                             or ConditionKind.TickEquals))
                {
                    s.Condition.Number.Should().BeGreaterThanOrEqualTo(L, $"{name} {role} {Line(s)}");
                    if (s.Verb == "mark" && s.Args[0] == "end") continue;
                    s.Condition.Number.Should().BeLessThan(p.EndTick, $"{name} {role} {Line(s)}");
                }

            p.EndTick.Should().Be(Scenarios.DefaultTicks(name));
            foreach (var c in p.Actions.OfType<ConsoleAt>().Skip(1))
                c.Tick.Should().BeGreaterThanOrEqualTo(L).And.BeLessThan(p.EndTick);
        }
    }

    [Test]
    public void EveryRow_ReadsReadyAtTheLeadOnBothRoles()
    {
        foreach (var name in All)
        {
            var p = Build(name);
            Lines(p.PlanA).Should().Contain(Tick(0) + " link-read ready");
            Lines(p.PlanB).Should().Contain(Tick(0) + " link-read ready");
            var ready = Expect(p, "ready");
            ready.Edges.Should().Be(0);
            ready.Held.Should().BeEmpty();
            ready.Declined.Should().Be(0);
            ready.Dismissed.Should().Be(0);
        }
    }

    [TestCase("vl1", 2, 1)]
    [TestCase("vl1b", 0, 1)]
    [TestCase("vl1s", 2, -1)]
    [TestCase("vl2", 1, 1)]
    [TestCase("vl3", 1, 2)]
    [TestCase("vl4", 1, 1)]
    [TestCase("vl5", 1, 1)]
    [TestCase("vl6", 1, 1)]
    [TestCase("vl14", 1, 1)]
    [TestCase("vl14v", 1, 1)]
    public void GateRow_LeadInHolds(string name, int a, int b)
    {
        var p = Build(name);
        var aSteps = p.PlanA.Steps.Where(s => s.Condition.Kind is ConditionKind.TimerAtLeast or ConditionKind.TickEquals);
        aSteps.Should().OnlyContain(s => s.Condition.Number >= L);
        var bSteps = p.PlanB.Steps.Where(s => s.Condition.Kind is ConditionKind.TimerAtLeast or ConditionKind.TickEquals);
        bSteps.Should().OnlyContain(s => s.Condition.Number >= L);
        Lines(p.PlanA)[2].Should().Be($"timer += 600 speed {a} {AMap}");
        if (b >= 0) Lines(p.PlanB)[2].Should().Be($"timer += 600 speed {b} {BMap}");
        var speeds = Expect(p, "ready").Speeds!;
        speeds.Should().Contain((AMap, a));
        if (b >= 0) speeds.Should().Contain((BMap, b));
        else speeds.Should().HaveCount(1);
    }

    [Test]
    public void Vl14_NoDoubleRunsWhileBIsAway()
    {
        var p = Build("vl14");
        var quit = p.PlanB.Steps.Single(s => s.Verb == "quit").Condition.Number;
        quit.Should().Be(L + 3600);
        var doubles = p.PlanA.Steps.Where(s => s.Verb == "double").ToList();
        doubles.Should().HaveCount(5);
        doubles.Should().OnlyContain(s => s.Condition.Number < quit);
    }

    [Test]
    public void RestartRows_PlaceReadingsFourThousandFiveHundredAfterTheQuit()
    {
        foreach (var name in new[] { "vl5", "vl14", "vl8", "vl9", "vl16", "vl17" })
        {
            var p = Build(name);
            var restart = Restarts(p).Single();
            var quit = (restart.Role == "a" ? p.PlanA : p.PlanB).Steps
                .Single(s => s.Verb == "quit" && s.Condition.Kind == ConditionKind.TimerAtLeast).Condition.Number;
            var reads = restart.Plan.Steps.Where(s => s.Verb == "link-read").ToList();
            reads.Should().NotBeEmpty();
            reads.Should().OnlyContain(s => s.Condition.Number >= quit + 4500, name);
            p.EndTick.Should().BeGreaterThanOrEqualTo(reads.Max(s => s.Condition.Number) + 600);
        }

        Build("vl5").PlanB.Steps.Single(s => s.Verb == "quit").Condition.Number.Should().Be(L + 4200);
        Build("vl17").PlanB.Steps.Single(s => s.Verb == "quit").Condition.Number.Should().Be(L + 1800);
        Build("vl17").EndTick.Should().Be(L + 7500);
    }

    [Test]
    public void RestartRows_Plan2StartsRelativeToItsReturn()
    {
        foreach (var name in new[] { "vl5", "vl14", "vl8", "vl9", "vl16", "vl17" })
        {
            var p = Build(name);
            var restart = Restarts(p).Single();
            restart.Role.Should().Be(name == "vl9" ? "a" : "b");
            restart.DelaySeconds.Should().Be(20);
            var lines = Lines(restart.Plan);
            var own = restart.Role == "a" ? Fa : Fb;
            var map = restart.Role == "a" ? AMap : BMap;
            lines.Take(3).Should().Equal("playing devmode 1", $"playing join-faction {own}",
                name == "vl16" ? $"timer += 300 vote 1 {map}" : $"timer += 300 speed 1 {map}");
            restart.Plan.Steps.Where(s => s.Condition.Kind == ConditionKind.TimerAtLeast)
                .Should().ContainSingle().Which.Verb.Should().Be("mark");
            lines.Should().NotContain(l => l.Contains("resume-paused"));
            lines.Should().Contain($"event end quit");
        }
    }

    [Test]
    public void LowestWinsRows_UseTheLwSeedAndMode()
    {
        foreach (var name in All)
        {
            var p = Build(name);
            if (name is "vl14v" or "vl16") p.LinkExpects!.Should().OnlyContain(x => x.Mode == "LowestWins");
            else p.LinkExpects!.Should().OnlyContain(x => x.Mode == null);
        }
    }

    [Test]
    public void Vl1_PlansAndExpects()
    {
        var p = Build("vl1");
        var a = Lines(p.PlanA);
        a.Should().Contain($"timer += 600 speed 2 {AMap}");
        a.Should().Contain(At(900) + $" visit {Fa} {BMap} 2");
        a.Should().Contain(At(2700) + " save-replay vl1.zip");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var lines = Lines(plan);
            lines.Should().Contain(Tick(0) + " link-read ready");
            lines.Should().Contain(Tick(1140) + " link-read linked");
            lines.Should().Contain(Tick(1800) + " link-read steady");
        }

        p.LinkExpects!.Select(x => x.Name).Distinct().Should().BeEquivalentTo("ready", "linked", "steady");
        Expect(p, "ready").Speeds.Should().BeEquivalentTo(new[] { (AMap, 2), (BMap, 1) });
        var linked = Expect(p, "linked");
        linked.Edges.Should().Be(1);
        linked.Group.Should().BeEquivalentTo(new[] { AMap, BMap });
        linked.Speeds.Should().BeEquivalentTo(new[] { (AMap, 1), (BMap, 1) });
        linked.Started.Should().Be(1);
        Expect(p, "steady").RunningFrom.Should().NotBeNull();
        p.EndTick.Should().Be(L + 3000);
    }

    [Test]
    public void Vl1_PinsTheSteadyFigures()
    {
        Expect(Build("vl1"), "steady").RunningFrom.Should().Be(new LinkRunningFrom("linked", 600, 720));
        Expect(Build("vl1b"), "steady").RunningFrom.Should().BeNull();
        Expect(Build("vl1s"), "steady").RunningFrom.Should().BeNull();
        foreach (var row in new[] { "vl1", "vl1b", "vl1s" })
            foreach (var name in new[] { "linked", "steady" })
                Expect(Build(row), name).Started.Should().Be(1, $"{row} {name}");
        Expect(Build("vl1"), "steady").Edges.Should().Be(1);
        Expect(Build("vl1"), "steady").Group.Should().BeEquivalentTo(new[] { AMap, BMap });
        var ready = Expect(Build("vl1"), "ready");
        ready.Edges.Should().Be(0);
        ready.Held.Should().BeEmpty();
        ready.Declined.Should().Be(0);
        ready.Dismissed.Should().Be(0);
    }

    [Test]
    public void EveryPlan_ParsesBackToItself()
    {
        foreach (var name in All)
            foreach (var (role, plan) in ProcessPlans(Build(name)))
            {
                var text = PlanText.Format(plan);
                var back = PlanParser.Parse(text);
                back.Steps.Should().HaveCount(plan.Steps.Count, $"{name} {role}");
                PlanText.Format(back).Should().Be(text, $"{name} {role}");
            }
    }

    [Test]
    public void Vl1b_PausesTheLinkedGroup()
    {
        var p = Build("vl1b");
        Lines(p.PlanA).Should().Contain($"timer += 600 speed 0 {AMap}");
        Lines(p.PlanA).Should().Contain(At(900) + $" visit {Fa} {BMap} 2");
        Expect(p, "ready").Speeds.Should().BeEquivalentTo(new[] { (AMap, 0), (BMap, 1) });
        var linked = Expect(p, "linked");
        linked.Edges.Should().Be(1);
        linked.Speeds.Should().BeEquivalentTo(new[] { (AMap, 0), (BMap, 0) });
    }

    [Test]
    public void Vl1s_BIsASpectator()
    {
        var p = Build("vl1s");
        var b = Lines(p.PlanB);
        b.Should().Contain("playing bind-spectators");
        b.Should().Contain("playing join-faction $spectators");
        p.PlanB.Steps.Should().NotContain(s => s.Verb == "speed");
        p.PlanB.Steps.Should().NotContain(s => s.Verb == "resume-paused");
        b.Should().Contain(Tick(0) + " link-read ready");
        b.Should().Contain(Tick(1140) + " link-read linked");
        Expect(p, "linked").Speeds.Should().BeNull();
        Expect(p, "linked").Group.Should().BeEquivalentTo(new[] { AMap, BMap });
        Expect(p, "ready").Speeds.Should().BeEquivalentTo(new[] { (AMap, 2) });
    }

    [Test]
    public void Vl2_HasNoWatcher_AndTheFourCommands()
    {
        var p = Build("vl2");
        p.AbsentServerLines.Should().Equal("Time control: dropped ");
        foreach (var row in new[] { "vl1", "vl1b", "vl1s", "vl3", "vl4" })
            Build(row).AbsentServerLines.Should().BeNull(row);
        Steps(p).Should().NotContain(s => s.Verb == "resume-paused");
        var a = Lines(p.PlanA);
        a.Should().Contain(At(1200) + $" speed 2 {AMap}");
        a.Should().Contain(At(1800) + $" speed 0 {AMap}");
        var b = Lines(p.PlanB);
        b.Should().Contain(At(1500) + $" speed 1 {BMap}");
        b.Should().Contain(At(2100) + $" speed 1 {BMap}");
        var ticks = new[] { (1320, "c1"), (1620, "c2"), (1920, "c3"), (2220, "c4") };
        foreach (var (t, name) in ticks)
        {
            a.Should().Contain(Tick(t) + " link-read " + name);
            b.Should().Contain(Tick(t) + " link-read " + name);
            Expect(p, name, "a").Route.Should().Be(AMap);
            Expect(p, name, "b").Route.Should().Be(BMap);
        }

        p.LinkExpects!.Where(x => x.Name == "c1").Should().HaveCount(2);
        var speeds = new[] { 2, 1, 0, 1 };
        for (var i = 0; i < 4; i++)
            Expect(p, ticks[i].Item2, "a").Speeds.Should().BeEquivalentTo(new[] { (AMap, speeds[i]), (BMap, speeds[i]) });
        p.LinkSeries!.Ticks.Should().ContainSingle().Which.Maps.Should().BeEquivalentTo(new[] { AMap, BMap });
        p.LinkSeries.Ticks![0].FromTimer.Should().Be(L + 2400);
        p.LinkSeries.Ticks[0].ToTimer.Should().Be(L + 3000);
        p.LinkSeries.Ticks[0].MinRise.Should().Be(300);
    }

    [Test]
    public void Vl3_ForcesAndClears()
    {
        var p = Build("vl3");
        Lines(p.PlanB).Should().Contain(At(1500) + $" force-normal {BMap}");
        Lines(p.PlanB).Should().Contain(At(2100) + $" hostile-clear {BMap}");
        Lines(p.PlanA).Should().Contain(At(1200) + $" speed 2 {AMap}");
        Expect(p, "ready").Speeds.Should().BeEquivalentTo(new[] { (AMap, 1), (BMap, 2) });
        foreach (var name in new[] { "forced", "cleared" })
            Expect(p, name).Speeds.Should().BeEquivalentTo(new[] { (AMap, 2), (BMap, 2) });
        p.LinkSeries!.Rates.Should().HaveCount(2);
        // The beats fall on multiples of 600 and the slowdown ends at offset 2900 or later: every beat within 300 of
        // a series timer lies inside its window.
        p.LinkSeries.Rates![0].Timer.Should().Be(StartShift.StartOf("vl3", Two) + L + 2100);
        p.LinkSeries.Rates[0].Rate.Should().Be(1.0);
        p.LinkSeries.Rates[1].Timer.Should().Be(StartShift.StartOf("vl3", Two) + L + 3300);
        p.LinkSeries.Rates[1].Rate.Should().Be(3.0);
    }

    [Test]
    public void Vl4_LinksEndsAndSplits()
    {
        var p = Build("vl4");
        Lines(p.PlanA).Should().Contain(At(1500) + $" visit-leave {Fa} {BMap}");
        Lines(p.PlanA).Should().Contain(At(2200) + $" speed 0 {AMap}");
        var ended = Expect(p, "ended");
        ended.Edges.Should().Be(0);
        ended.Ended.Should().Be(1);
        ended.Reason.Should().Be("visitors_left");
        Expect(p, "apart").Speeds.Should().BeEquivalentTo(new[] { (AMap, 0), (BMap, 1) });
        Expect(p, "linked").Edges.Should().Be(1);
        foreach (var (t, name) in new[] { (1200, "linked"), (2100, "ended"), (2500, "apart") })
            foreach (var plan in new[] { p.PlanA, p.PlanB })
                Lines(plan).Should().Contain(Tick(t) + " link-read " + name);
    }

    [Test]
    public void Vl5_HasTheJoinPointTheRejoinAndTheRestart()
    {
        var p = Build("vl5");
        p.Actions.Should().Contain(new ConsoleAt(L + 1500, "joinpoint"));
        Restarts(p).Should().ContainSingle().Which.DelaySeconds.Should().Be(20);
        var b = Lines(p.PlanB);
        b.Should().Contain(At(2400) + " rejoin");
        b.Should().Contain(At(4200) + " quit");
        b.Should().Contain($"timer += 300 speed 1 {BMap}");
        Array.IndexOf(b, $"timer += 300 speed 1 {BMap}").Should().BeGreaterThan(Array.IndexOf(b, At(2400) + " rejoin"));
        Lines(p.PlanA).Should().Contain(At(1800) + $" speed 3 {AMap}");
        b.Should().Contain(At(2100) + $" speed 1 {BMap}");
        foreach (var (t, name) in new[] { (1400, "before-jp"), (1700, "after-jp"), (2900, "after-rejoin") })
        {
            Lines(p.PlanA).Should().Contain(Tick(t) + " link-read " + name);
            b.Should().Contain(Tick(t) + " link-read " + name);
        }

        Lines(p.PlanA).Should().Contain(Tick(8700) + " link-read after-restart");
        Lines(Restarts(p).Single().Plan).Should().Contain(Tick(8700) + " link-read after-restart");
        Expect(p, "after-rejoin").RunningFrom.Should().Be(new LinkRunningFrom("after-jp", 1100, 1300));
        var after = Expect(p, "after-restart");
        after.Suspended.Should().Be(0);
        after.Held.Should().BeEmpty();
        after.Speeds.Should().BeNull();
    }

    [Test]
    public void Vl6_HoldsRestartsTheServerAndReconnects()
    {
        var p = Build("vl6");
        p.Settings.ExtraToml.Should().Contain("holdMaps = true");
        p.Actions.Should().Contain(new RestartServerAfterMark("restart"));
        var reconnect = "event reconnect connect 127.0.0.1:30512";
        foreach (var (plan, visitOrRejoin, speed) in new[]
                 {
                     (p.PlanA, At(900) + $" visit {Fa} {BMap} 2", At(4200) + $" speed 1 {AMap}"),
                     (p.PlanB, At(1800) + " rejoin", At(4500) + $" speed 1 {BMap}")
                 })
        {
            var lines = Lines(plan);
            lines.Should().Contain(Tick(3000) + " mark restart");
            lines.Count(l => l == reconnect).Should().Be(1);
            var i = Array.IndexOf(lines, reconnect);
            Array.IndexOf(lines, visitOrRejoin).Should().BeLessThan(i);
            i.Should().BeLessThan(Array.IndexOf(lines, speed));
            foreach (var (t, name) in new[]
                         { (1700, "before-rejoin"), (2500, "after-rejoin"), (2990, "before-restart"), (3900, "held"),
                           (5100, "resumed") })
                lines.Should().Contain(Tick(t) + " link-read " + name);
        }

        var held = Expect(p, "held");
        held.Suspended.Should().Be(1);
        held.Started.Should().Be(1);
        held.Held.Should().BeEquivalentTo(new[] { AMap, BMap });
        held.Speeds.Should().BeEquivalentTo(new[] { (AMap, 0), (BMap, 0) });
        held.RunningFrom.Should().Be(new LinkRunningFrom("before-restart", 0, 600));
        Expect(p, "after-rejoin").RunningFrom.Should().Be(new LinkRunningFrom("before-rejoin", 700, 900));
        Expect(p, "resumed").Speeds.Should().BeNull();
        Expect(p, "resumed").Suspended.Should().Be(0);
        Expect(p, "resumed").Held.Should().BeEmpty();
    }

    [Test]
    public void Vl14_HasTheResyncAndTheRestart()
    {
        var p = Build("vl14");
        p.Actions.Should().Contain(new ConsoleAt(L + 3000, "resync HarnessB"));
        Restarts(p).Should().ContainSingle();
        var doubles = p.PlanA.Steps.Where(s => s.Verb == "double").Select(Line).ToArray();
        doubles.Should().Equal(
            At(1500) + $" double speed {AMap} 0 {BMap} 1", At(1800) + $" double speed {BMap} 2 {AMap} 3",
            At(2100) + $" double speed {AMap} 1 {BMap} 3", At(2400) + $" double speed {BMap} 2 {AMap} 0",
            At(3200) + $" double speed {AMap} 3 {BMap} 2");
        p.LinkSeries!.Double!.K.Should().Be(2);
        p.LinkSeries.Double.Follows.Select(f => (f.Index, f.Reading, f.Speed)).Should().Equal(
            (0, "d1", 0), (1, "d2", 2), (2, "d3", 1), (3, "d4", 0), (4, "d5", 2));
        Expect(p, "d6").Speeds.Should().BeNull();
        Expect(p, "d6").Suspended.Should().Be(0);
        foreach (var (t, name) in new[] { (1600, "d1"), (1900, "d2"), (2200, "d3"), (2500, "d4"), (3300, "d5"),
                     (8100, "d6") })
            Lines(p.PlanA).Should().Contain(Tick(t) + " link-read " + name);
    }

    [Test]
    public void Vl14v_VotesInTheLowestWinsSeed()
    {
        var p = Build("vl14v");
        Lines(p.PlanA).Should().Contain(At(1500) + $" double vote {AMap} 2 {BMap} 1");
        Lines(p.PlanA).Should().Contain(At(1800) + $" double vote {BMap} 3 {AMap} 2");
        Lines(p.PlanA).Should().Contain(At(2100) + $" double vote {AMap} 0 {BMap} 2");
        Lines(p.PlanB).Should().Contain(At(1500) + $" vote 2 {BMap}");
        p.LinkSeries!.Double!.K.Should().Be(2);
        p.LinkSeries.Double.Follows.Select(f => f.Speed).Should().Equal(1, 2, 0);
        p.Restarts().Should().BeEmpty();
        p.PlanB.Steps.Should().NotContain(s => s.Verb == "quit" && s.Condition.Kind == ConditionKind.TimerAtLeast);
    }

    [Test]
    public void Vl16_HasAnEdgeWhileBIsHeld()
    {
        var p = Build("vl16");
        var a = Lines(p.PlanA);
        var b = Lines(p.PlanB);
        a.Should().Contain(At(900) + $" visit {Fa} {BMap} 1");
        a.Should().Contain(At(1500) + $" vote 0 {AMap}");
        a.Should().Contain(At(2100) + $" visit-leave {Fa} {BMap}");
        a.Should().Contain(At(3300) + $" vote 2 {AMap}");
        a.Should().Contain(At(3600) + $" visit {Fa} {BMap} 1");
        b.Should().Contain(At(2700) + $" vote 1 {BMap}");
        b.Should().Contain(At(3000) + " quit");
        p.Settings.TimeControl.Should().Be("LowestWins");
        p.Settings.ExtraToml.Should().Contain("mapSpeed = \"Owners\"");
        p.EndTick.Should().Be(L + 9000);
        a.Should().Contain(Tick(3900) + " link-read held");
        a.Should().Contain(Tick(7500) + " link-read resumed");
        b.Should().NotContain(Tick(3900) + " link-read held");
        Lines(Restarts(p).Single().Plan).Should().Contain(Tick(7500) + " link-read resumed");
        foreach (var plan in new[] { a, b })
        {
            plan.Should().Contain(Tick(1800) + " link-read paused");
            plan.Should().Contain(Tick(2900) + " link-read apart");
        }

        var held = Expect(p, "held");
        held.Edges.Should().Be(1);
        held.Suspended.Should().Be(1);
        held.Held.Should().BeEquivalentTo(new[] { BMap });
        held.RunningFrom.Should().BeNull();
        var resumed = Expect(p, "resumed");
        resumed.Suspended.Should().Be(0);
        resumed.Held.Should().BeEmpty();
        resumed.Speeds.Should().BeNull();
        resumed.RunningFrom.Should().BeNull();
        Expect(p, "paused").Speeds.Should().BeEquivalentTo(new[] { (AMap, 0), (BMap, 0) });
        Expect(p, "paused").Edges.Should().Be(1);
        Expect(p, "apart").Edges.Should().Be(0);
        Expect(p, "apart").Speeds.Should().BeEquivalentTo(new[] { (AMap, 0), (BMap, 1) });
        p.PlanA.Steps.Should().NotContain(s => s.Verb == "resume-paused");
        p.PlanB.Steps.Should().NotContain(s => s.Verb == "resume-paused");
    }

    [Test]
    public void Vl19_RemovesAtANonCensusTimer()
    {
        foreach (var start in new[] { 0, 39000, 39037 })
        {
            var seed = Two with { StartTimer = start };
            var p = Scenarios.Build(new ScenarioOptions("vl19", seed, RunDir, Ticks: Scenarios.DefaultTicks("vl19")));
            var remove = p.PlanA.Steps.Single(s => s.Verb == "remove-map");
            remove.Condition.Kind.Should().Be(ConditionKind.TimerAtLeast);
            (remove.Condition.Number % 60).Should().Be(17, $"start {start}");
            remove.Condition.Number.Should().BeGreaterThanOrEqualTo(start + L + 4097);
            remove.Condition.Number.Should().BeLessThan(start + L + 4097 + 60);
            remove.Args.Should().Equal("$newHome");
            var found = p.PlanA.Steps.Single(s => s.Verb == "found-home");
            found.Condition.Number.Should().Be(start + L + 2000);
        }
    }

    [Test]
    public void Vl19_ExpectsOneHomeAfterTheRemoval()
    {
        var p = Build("vl19");
        var removed = Expect(p, "removed");
        removed.Edges.Should().Be(1);
        removed.HomeCount.Should().Be(1);
        removed.Speeds.Should().BeEquivalentTo(new[] { (AMap, 1), (BMap, 1) });
        Expect(p, "founded").Speeds.Should().BeEquivalentTo(new[] { (AMap, 1), (BMap, 1) });
    }

    [Test]
    public void Vl13_LimitIsAPlayingStep()
    {
        var p = Build("vl13");
        foreach (var (role, plan) in new[] { ("a", p.PlanA), ("b", p.PlanB) })
        {
            var lines = Lines(plan);
            var limit = Array.IndexOf(lines, "playing visit-limit 600");
            limit.Should().Be(2, role);
            lines[1].Should().StartWith("playing join-faction");
            lines[3].Should().StartWith("timer += 600 speed 1");
            plan.Steps.Where(s => s.Verb == "visit-limit").Should().ContainSingle()
                .Which.Condition.Kind.Should().Be(ConditionKind.Playing);
        }

        var a = Lines(p.PlanA);
        a.Should().Contain(At(900) + $" visit {Fa} {BMap} 2");
        a.Should().Contain(At(2400) + $" visit-leave {Fa} {BMap}");
        a.Should().Contain(At(3000) + $" visit {Fa} {BMap} 2");
        Expect(p, "ready").Limit.Should().Be(600);
        var expired = Expect(p, "expired");
        expired.Edges.Should().Be(0);
        expired.Dismissed.Should().Be(1);
        expired.Ended.Should().Be(1);
        expired.Reason.Should().Be("time_limit");
        expired.Limit.Should().Be(600);
        Expect(p, "still-out").Edges.Should().Be(0);
        Expect(p, "cleared").Dismissed.Should().Be(0);
        Expect(p, "relinked").Edges.Should().Be(1);
        foreach (var (t, name) in new[] { (1800, "expired"), (2300, "still-out"), (2900, "cleared"),
                     (3400, "relinked") })
            foreach (var lines in new[] { a, Lines(p.PlanB) })
                lines.Should().Contain(Tick(t) + " link-read " + name);
    }

    [Test]
    public void Vl17_RestartsBAndReadsBack()
    {
        var p = Build("vl17");
        p.Settings.ExtraToml.Should().Contain("holdMaps = false").And.NotContain("holdMaps = true");
        Lines(p.PlanB).Should().Contain(At(1800) + " quit");
        var restart = Restarts(p).Single();
        restart.Role.Should().Be("b");
        restart.DelaySeconds.Should().Be(20);
        var plan2 = Lines(restart.Plan);
        plan2.Take(3).Should().Equal("playing devmode 1", $"playing join-faction {Fb}", $"timer += 300 speed 1 {BMap}");
        plan2.Should().Contain(Tick(6300) + " link-read back");
        Lines(p.PlanA).Should().Contain(Tick(3000) + " link-read active");
        Lines(p.PlanA).Should().Contain(Tick(6300) + " link-read back");
        Lines(p.PlanB).Should().NotContain(Tick(3000) + " link-read active");
        Lines(p.PlanA).Should().Contain(At(900) + $" visit {Fa} {BMap} 2");
        foreach (var plan in new[] { p.PlanA, restart.Plan })
            plan.Steps.Should().Contain(s => s.Verb == "mark" && s.Args[0] == "end");
        p.EndTick.Should().Be(L + 7500);
        Scenarios.DefaultTicks("vl17").Should().Be(11100);
        var active = Expect(p, "active", "a");
        active.Suspended.Should().Be(0);
        active.Held.Should().BeEmpty();
        var back = Expect(p, "back");
        back.Edges.Should().Be(1);
        back.Suspended.Should().Be(0);
        back.Held.Should().BeEmpty();
        back.Speeds.Should().BeNull();
        var (names, _) = VisitLinkCheck.PlannedNames(p);
        names.Should().Contain(new[] { "ready", "active", "back" });
        VisitLinkCheck.PlannedNames(p).B.Should().Contain("back").And.NotContain("active");
    }

    [TestCase("vl18")]
    [TestCase("vl19")]
    public void Vl18Vl19_RunUnder180SecondTimings(string name)
    {
        var timings = Build(name).Timings;
        timings.Should().Be(RigTimings.Default with
        {
            Hang = TimeSpan.FromSeconds(180), Paused = TimeSpan.FromSeconds(180)
        });
        foreach (var other in All.Where(n => n is not ("vl18" or "vl19")))
            Build(other).Timings.Should().BeNull(other);
    }

    [Test]
    public void Vl18_FoundsASecondHomeMap()
    {
        var p = Build("vl18");
        var a = Lines(p.PlanA);
        a.Should().Contain(At(900) + $" visit {Fa} {BMap} 2");
        a.Should().Contain(At(2000) + " found-home 0");
        p.PlanA.Steps.Should().Contain(s => s.Verb == "resume-paused");
        p.PlanB.Steps.Should().Contain(s => s.Verb == "resume-paused");
        Expect(p, "linked").Edges.Should().Be(1);
        Expect(p, "linked").HomeCount.Should().Be(1);
        Expect(p, "founded").HomeCount.Should().Be(2);
        Expect(p, "steady").HomeCount.Should().Be(2);
        var both = new[] { (AMap, 1), (BMap, 1) };
        Expect(p, "founded").Speeds.Should().BeEquivalentTo(both);
        Expect(p, "steady").Speeds.Should().BeEquivalentTo(both);
        p.PlanA.Steps.Should().NotContain(s => s.Verb == "remove-map");
    }

    [Test]
    public void Vl8Vl9_BAbsentRowsPlanTheRestartRelative()
    {
        foreach (var (name, quitter, own, ownFaction, held, heldRole) in new[]
                 {
                     ("vl8", "b", BMap, Fb, "held", "a"), ("vl9", "a", AMap, Fa, "held", "b")
                 })
        {
            var p = Build(name);
            var restart = Restarts(p).Single();
            restart.Role.Should().Be(quitter);
            restart.DelaySeconds.Should().Be(20);
            var plan2 = Lines(restart.Plan);
            plan2.Take(3).Should().Equal("playing devmode 1", $"playing join-faction {ownFaction}",
                $"timer += 300 speed 1 {own}");
            plan2.Should().Contain(Tick(6300) + " link-read back");
            var first = quitter == "a" ? p.PlanA : p.PlanB;
            first.Steps.Single(s => s.Verb == "quit" && s.Condition.Kind == ConditionKind.TimerAtLeast)
                .Condition.Number.Should().Be(L + 1800);
            Lines(first).Should().NotContain(l => l.Contains(" link-read held") || l.Contains(" link-read back"));
            var stay = quitter == "a" ? p.PlanB : p.PlanA;
            Lines(stay).Should().Contain(Tick(3300) + " link-read held");
            Lines(stay).Should().Contain(Tick(6300) + " link-read back");
            Lines(p.PlanA).Should().Contain(At(900) + $" visit {Fa} {BMap} 2");
            p.EndTick.Should().Be(L + 7500);
            p.PlanA.Steps.Concat(p.PlanB.Steps).Should().NotContain(s => s.Verb == "resume-paused");
            var heldExpect = Expect(p, held, heldRole);
            heldExpect.Edges.Should().Be(1);
            heldExpect.Suspended.Should().Be(1);
            var back = Expect(p, "back");
            back.Edges.Should().Be(1);
            back.Suspended.Should().Be(0);
            back.Held.Should().BeEmpty();
            back.Speeds.Should().BeNull();
        }

        var vl8 = Expect(Build("vl8"), "held", "a");
        vl8.Held.Should().BeEquivalentTo(new[] { BMap });
        vl8.StatsSuspended.Should().Be(1);
        vl8.Speeds.Should().BeEquivalentTo(new[] { (AMap, 1) });
        var vl9 = Expect(Build("vl9"), "held", "b");
        vl9.Held.Should().BeEquivalentTo(new[] { AMap });
        vl9.Speeds.Should().BeEquivalentTo(new[] { (BMap, 1) });
    }

    [TestCase("vl7", 4, 0, "a", AMap, BMap)]
    [TestCase("vl7r", 0, 4, "b", BMap, AMap)]
    public void Vl7_ProbesAndSendsPods(string name, int aSpeed, int bSpeed, string sender, int from, int to)
    {
        var p = Build(name);
        Steps(p).Should().NotContain(s => s.Verb == "resume-paused");
        Scenarios.DefaultTicks(name).Should().Be(L + 12000);
        var ready = Expect(p, "ready");
        ready.Speeds.Should().BeEquivalentTo(new[] { (AMap, aSpeed), (BMap, bSpeed) });
        p.LinkExpects.Should().ContainSingle();
        var senderPlan = Lines(sender == "a" ? p.PlanA : p.PlanB);
        var pods = senderPlan.Single(l => l.Contains(" visit-pods "));
        pods.Should().EndWith($"visit-pods {from} {to} 2");
        var probes = p.PlanA.Steps.Concat(p.PlanB.Steps).Where(s => s.Verb == "probe").ToList();
        probes.Should().NotBeEmpty();
        probes.Where(s => s.Args[0] == "before").Should().OnlyContain(s => s.Args[1] == Num(from));
        var arrive = (sender == "a" ? p.PlanA : p.PlanB).Steps.Where(s => s.Verb == "probe" && s.Args[0] == "arrive")
            .ToList();
        arrive.Should().HaveCount(2);
        arrive.Should().OnlyContain(s => s.Args[1] == Num(to));
        (arrive[1].Condition.Number - arrive[0].Condition.Number).Should().Be(600);
        var podsAt = (sender == "a" ? p.PlanA : p.PlanB).Steps.Single(s => s.Verb == "visit-pods").Condition.Number;
        var before = (sender == "a" ? p.PlanA : p.PlanB).Steps.First(s => s.Verb == "probe" && s.Args[0] == "before");
        before.Condition.Number.Should().BeLessThan(podsAt);
        arrive[0].Condition.Number.Should().BeGreaterThan(podsAt);
        // The old map is 100,000 ticks ahead before the pods go: the lead reaches 100,000 near offset 5,300 at 12 map ticks
        // a timer tick (bMap runs Superfast until B's baseline, A's Ultrafast starts near offset 613).
        podsAt.Should().BeGreaterThanOrEqualTo(L + 5300);
        p.LinkSeries.Should().BeNull();
    }

    private static string Num(int v) => v.ToString();

    [Test]
    public void Vl10_DeclinesDismissesKeepsAndLinksAgain()
    {
        var p = Build("vl10");
        var a = Lines(p.PlanA);
        var b = Lines(p.PlanB);
        foreach (var line in new[]
                 {
                     At(900) + $" visit {Fa} {BMap} 1", At(1800) + $" visit-leave {Fa} {BMap}",
                     At(2400) + $" visit {Fa} {BMap} 1", At(3400) + $" keep-link {BMap} {Fa}",
                     At(3600) + $" end-link {BMap} {Fa}", At(4000) + $" visit-leave {Fa} {BMap}",
                     At(4100) + $" visit {Fa} {BMap} 1", At(5000) + $" visit-leave {Fa} {BMap}",
                     At(5500) + $" visit {Fa} {BMap} 1"
                 })
            a.Should().Contain(line);
        foreach (var line in new[]
                 {
                     At(1500) + $" end-link {BMap} {Fa}", At(3000) + $" link-again {BMap} {Fa}",
                     At(3300) + $" keep-link {BMap} {Fa}"
                 })
            b.Should().Contain(line);
        var names = new[]
        {
            (1700, "declined"), (2900, "still-declined"), (3250, "relinked"), (3380, "kept-b"), (3500, "kept-a"),
            (3800, "dismissed"), (4700, "still-dismissed"), (6000, "relinked-again")
        };
        foreach (var (t, name) in names)
            foreach (var lines in new[] { a, b })
                lines.Should().Contain(Tick(t) + " link-read " + name);
        p.EndTick.Should().Be(L + 6600);
        Expect(p, "declined").Edges.Should().Be(0);
        Expect(p, "declined").Declined.Should().Be(1);
        Expect(p, "still-declined").Edges.Should().Be(0);
        Expect(p, "still-declined").Declined.Should().Be(1);
        Expect(p, "relinked").Declined.Should().Be(0);
        Expect(p, "relinked").Edges.Should().Be(1);
        Expect(p, "kept-b").Running.Should().Be(new LinkRange(0, 120));
        var keptA = Expect(p, "kept-a");
        keptA.RunningFrom.Should().Be(new LinkRunningFrom("kept-b", 60, 180));
        keptA.Refused.Should().Be(1);
        Expect(p, "dismissed").Edges.Should().Be(0);
        Expect(p, "dismissed").Dismissed.Should().Be(1);
        Expect(p, "still-dismissed").Dismissed.Should().Be(1);
        Expect(p, "still-dismissed").Edges.Should().Be(0);
        Expect(p, "relinked-again").Edges.Should().Be(1);
        Expect(p, "relinked-again").Dismissed.Should().Be(0);
    }

    [Test]
    public void Vl11_MutualVisitsMakeTwoEdgesInOneGroup()
    {
        var p = Build("vl11");
        Lines(p.PlanA).Should().Contain(At(900) + $" visit {Fa} {BMap} 1");
        Lines(p.PlanB).Should().Contain(At(1200) + $" visit {Fb} {AMap} 1");
        Lines(p.PlanA).Should().Contain(At(3000) + $" end-link {BMap} {Fa}");
        var two = Expect(p, "linked");
        two.Edges.Should().Be(2);
        two.Group.Should().BeEquivalentTo(new[] { AMap, BMap });
        var one = Expect(p, "after-end");
        one.Edges.Should().Be(1);
        one.Group.Should().BeEquivalentTo(new[] { AMap, BMap });
        p.EndTick.Should().Be(L + 6000);
    }

    [Test]
    public void Vl12_WindowedAHasTheStripDrawn()
    {
        var p = Build("vl12");
        Lines(p.PlanA).Should().Contain(At(900) + $" visit {Fa} {BMap} 2");
        Lines(p.PlanA).Should().Contain(At(2000) + $" visit-leave {Fa} {BMap}");
        foreach (var (t, name) in new[] { (1140, "linked"), (1260, "drawn"), (1800, "steady"), (2500, "ended"),
                     (2700, "after-leave") })
            foreach (var plan in new[] { p.PlanA, p.PlanB })
                Lines(plan).Should().Contain(Tick(t) + " link-read " + name);
        Expect(p, "linked").Started.Should().Be(1);
        Expect(p, "drawn", "a").DrawsFrom.Should().NotBeNull();
        Expect(p, "drawn", "a").DrawsFrom!.Name.Should().Be("linked");
        Expect(p, "drawn", "a").DrawsFrom!.MinDelta.Should().BeGreaterThan(0);
        Expect(p, "drawn", "a").Messages.Should().Be(1);
        Expect(p, "steady", "a").DrawsFrom!.Name.Should().Be("drawn");
        Expect(p, "steady", "a").DrawsFrom!.MinDelta.Should().BeGreaterThan(0);
        Expect(p, "after-leave", "a").DrawsFrom.Should().Be(new LinkRunningFrom("ended", 0, 0));
        Expect(p, "after-leave", "a").Messages.Should().Be(2);
        foreach (var name in new[] { "drawn", "steady", "after-leave" })
            Expect(p, name, "b").Draws.Should().Be(0);
        p.EndTick.Should().Be(L + 3000);
    }

    [Test]
    public void Vl12_NeedsAWindowedAAndABatchB()
    {
        VisitScenarios.ModeRefusal("vl12", LaunchMode.Batch, LaunchMode.Batch).Should()
            .Be("vl12 needs a windowed A and a batch B: run it with --mixed");
        VisitScenarios.ModeRefusal("vl12", LaunchMode.Windowed, LaunchMode.Windowed).Should().NotBeNull();
        VisitScenarios.ModeRefusal("vl12", LaunchMode.Windowed, LaunchMode.Batch).Should().BeNull();
        VisitScenarios.ModeRefusal("vl1", LaunchMode.Batch, LaunchMode.Batch).Should().BeNull();
    }

    [Test]
    public void Vl15_WarEndsTheLinkAndPeaceWaitsForTheLinger()
    {
        var p = Build("vl15");
        var a = Lines(p.PlanA);
        a.Should().Contain(At(900) + $" visit {Fa} {BMap} 2");
        a.Should().Contain(At(1800) + $" set-relation {Fb} hostile");
        a.Should().Contain(At(2700) + $" set-relation {Fb} neutral");
        a.Should().Contain(At(3000) + $" visit-leave {Fa} {BMap}");
        a.Should().Contain(At(3600) + $" visit {Fa} {BMap} 2");
        Expect(p, "linked").Edges.Should().Be(1);
        var war = Expect(p, "war");
        war.Edges.Should().Be(0);
        war.Dismissed.Should().Be(1);
        war.Reason.Should().Be("colonies_at_war");
        Expect(p, "stay").Edges.Should().Be(0);
        Expect(p, "stay").Dismissed.Should().Be(1);
        Expect(p, "neutral-stay").Edges.Should().Be(0);
        Expect(p, "neutral-stay").Dismissed.Should().Be(1);
        Expect(p, "calm").Dismissed.Should().Be(0);
        Expect(p, "calm").Edges.Should().Be(0);
        Expect(p, "relinked").Edges.Should().Be(1);
        p.EndTick.Should().Be(L + 5400);
        foreach (var name in new[] { "linked", "war", "stay", "neutral-stay", "calm", "relinked" })
            Lines(p.PlanB).Should().Contain(l => l.EndsWith(" link-read " + name));
    }

    [Test]
    public void EveryLinkReadName_IsPlannedForTheRolesThatMustWriteIt()
    {
        foreach (var name in All)
        {
            var p = Build(name);
            var (a, b) = VisitLinkCheck.PlannedNames(p);
            a.Should().Contain("ready");
            b.Should().Contain("ready");
            foreach (var x in p.LinkExpects!)
            {
                if (x.Role == null) (a.Contains(x.Name) || b.Contains(x.Name)).Should().BeTrue($"{name} {x.Name}");
                else (x.Role == "a" ? a : b).Should().Contain(x.Name, $"{name} {x.Name}");
            }
        }
    }

    [Test]
    public void EveryTickStep_LiesBelowN()
    {
        foreach (var name in All)
        {
            var p = Build(name);
            foreach (var (role, plan) in ProcessPlans(p))
                plan.Steps.Where(s => s.Condition.Kind == ConditionKind.TickEquals).Should()
                    .OnlyContain(s => s.Condition.Number < p.EndTick, $"{name} {role}");
        }
    }

    [Test]
    public void StartShift_MovesStepsAndSeries()
    {
        var shifted = Scenarios.Build(new ScenarioOptions("vl2", Two with { StartTimer = 9119 }, RunDir,
            Ticks: Scenarios.DefaultTicks("vl2")));
        Lines(shifted.PlanA).Should().Contain($"timer >= {9119 + L + 900} visit {Fa} {BMap} 2");
        shifted.LinkSeries!.Ticks![0].FromTimer.Should().Be(9119 + L + 2400);
    }

    [Test]
    public void PlannedMinutes_ArePinned()
    {
        var minutes = new Dictionary<string, int>
        {
            ["vl1"] = 6, ["vl1b"] = 6, ["vl1s"] = 6, ["vl4"] = 6, ["vl2"] = 7, ["vl3"] = 7, ["vl14v"] = 7, ["vl5"] = 13,
            ["vl6"] = 10, ["vl14"] = 11, ["vl7"] = 11, ["vl7r"] = 11, ["vl8"] = 11, ["vl9"] = 11, ["vl10"] = 9,
            ["vl11"] = 7, ["vl12"] = 7, ["vl13"] = 7, ["vl15"] = 7, ["vl16"] = 11, ["vl17"] = 11, ["vl18"] = 11,
            ["vl19"] = 11
        };
        foreach (var (name, want) in minutes)
            Scenarios.PlannedMinutes(name, Scenarios.DefaultTicks(name)).Should().Be(want, name);
    }

    [Test]
    public void PlannedMinutes_FollowTheTicksOfTheRun()
    {
        var more = Scenarios.DefaultTicks("vl1") + 6000;
        Scenarios.PlannedMinutes("vl1", more).Should().Be(8);
    }

    [Test]
    public void Ticks_BelowTheRowAreRefused()
    {
        Scenarios.TicksRefusal("vl1", 6000).Should().Be("vl1 needs --ticks of at least 6600");
        Scenarios.TicksRefusal("vl1", 6600).Should().BeNull();
    }
}

internal static class VisitScenariosTestExtensions
{
    public static IEnumerable<RestartInstanceAfterQuit> Restarts(this ScenarioPlan p) =>
        p.Actions.OfType<RestartInstanceAfterQuit>();
}

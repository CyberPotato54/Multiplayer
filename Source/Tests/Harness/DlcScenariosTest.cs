using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The DLC seeds and rows of release 5708 (A234 L7, plan Task 7, design-dlc-pack section 11): which seed each row
/// runs on, the frame every row follows and the row checks the plan names.
[TestFixture]
public class DlcScenariosTest
{
    private const string RunDir = "/runs/r";
    private const int Start = 39000;
    private const string Forged = "dlc-unsafe-forged", Reload = "dlc-unsafe-reload";

    private static SeedInfo SeedNamed(string name) => new(name, true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542);

    private static Dictionary<string, string> FactValues() => new()
    {
        ["aFaction"] = "16", ["bFaction"] = "18", ["aMap"] = "0", ["bMap"] = "1", ["aLandX"] = "40",
        ["aLandZ"] = "50", ["child"] = "901", ["animal"] = "902", ["fishZone"] = "77", ["monolith"] = "903",
    };

    private static readonly SeedInfo Mf = new("mf", true, false, 0, [0]);

    // The rows besides the second-colony variant, which takes second-colony's frame.
    private static IEnumerable<string> Rows => DlcScenarios.Names.Where(n => n != DlcScenarios.Save1);

    private static SeedInfo SeedFor(string row) =>
        row == DlcScenarios.Save1 ? Mf : SeedNamed(DlcScenarios.SeedOf(row)!);

    private static ScenarioPlan Build(string name, SeedInfo? seed = null, Dictionary<string, string>? facts = null) =>
        Scenarios.Build(new ScenarioOptions(name, seed ?? SeedFor(name), RunDir, Scenarios.DefaultTicks(name),
            Facts: new SeedFacts(facts ?? FactValues()), DebugMode: true));

    private static IEnumerable<Plan> ProcessPlans(ScenarioPlan p)
    {
        yield return p.PlanA;
        yield return p.PlanB;
        foreach (var restart in p.Actions.OfType<RestartInstanceAfterQuit>())
            yield return restart.Plan;
    }

    private static bool IsWorldScope(PlanStep s) => s.Verb == "devaction" && s.Args.Contains("world");

    [Test]
    public void Names_AreRegistered()
    {
        DlcScenarios.Names.Should().HaveCount(26).And.OnlyHaveUniqueItems();
        foreach (var name in DlcScenarios.Names)
            Scenarios.AllNames.Should().Contain(name);
    }

    [Test]
    public void EveryRow_BuildsOnItsSeed_AndIsRefusedOnAnother()
    {
        foreach (var name in DlcScenarios.Names)
        {
            Build(name).Name.Should().Be(name);
            var other = name == DlcScenarios.Save1 ? new SeedInfo("plain", false, false, 0, [0]) : SeedNamed("other");
            var act = () => Build(name, other);
            act.Should().Throw<ArgumentException>(name);
        }
        DlcScenarios.SeedOf(DlcScenarios.SeedMaker).Should().Be("two-colony-trade");
        DlcScenarios.SeedOf(DlcScenarios.Day6Maker).Should().Be("dlc-two-colony");
        DlcScenarios.SeedOf("dlc-quest1").Should().Be("dlc-day6");
        DlcScenarios.SeedOf("dlc-bio1").Should().Be("dlc-two-colony");
    }

    [Test]
    public void EveryRow_NeedsDebugMode()
    {
        foreach (var name in DlcScenarios.Names)
            Scenarios.NeedsDebugMode(name).Should().BeTrue(name);
    }

    [Test]
    public void NeedsUnsafeActions_OnlyForGuardOnMonoEndAndTheReloadRow() =>
        DlcScenarios.Names.Where(DlcScenarios.NeedsUnsafeActions).Should()
            .BeEquivalentTo("dlc-guard-on", "dlc-mono-end", Reload);

    // I-1: the server of dlc-guard-on, dlc-mono-end and dlc-unsafe-reload starts with allowUnsafeActions; every other
    // row's settings.toml leaves the key out, so the server keeps its default (off).
    [Test]
    public void OnlyTheUnsafeRows_WriteAllowUnsafeActionsIntoTheServerSettings()
    {
        foreach (var name in DlcScenarios.Names)
        {
            var toml = ServerSettingsWriter.Toml(Build(name).Settings);
            if (name is "dlc-guard-on" or "dlc-mono-end" or Reload)
                toml.Should().Contain("allowUnsafeActions = true\n", name);
            else
                toml.Should().NotContain("allowUnsafeActions", name);
        }
    }

    [Test]
    public void EveryDevAction_FollowsAMatchingViewOnEveryRole()
    {
        foreach (var name in Rows)
        {
            var p = Build(name);
            var devactions = ProcessPlans(p).SelectMany(plan => plan.Steps).Where(s => s.Verb == "devaction").ToList();
            if (devactions.Count == 0)
                continue;
            devactions.Select(IsWorldScope).Distinct().Should().ContainSingle($"{name} mixes map and world scopes");
            var mode = IsWorldScope(devactions[0]) ? "nomap" : "off";
            foreach (var plan in new[] { p.PlanA, p.PlanB })
            {
                var steps = plan.Steps.ToList();
                var view = steps.FindIndex(s => s.Verb == "world-view" && s.Args[0] == mode);
                view.Should().BeGreaterThan(-1, $"{name} role {plan.Role} takes world-view {mode}");
                steps.Take(view).Should().NotContain(s => s.Verb == "devaction", $"{name} role {plan.Role}");
                if (mode == "off")
                    steps.Skip(view).TakeWhile(s => s.Verb != "devaction").Should()
                        .Contain(s => s.Verb == "view-map", $"{name} role {plan.Role} views its map");
                steps.Take(view).Should().NotContain(s => s.Verb == "world-view" && s.Args[0] != mode, name);
            }
        }
    }

    [Test]
    public void EveryRow_EndsWithExpectNoErrorBeforeTheEnd()
    {
        foreach (var name in Rows)
            foreach (var plan in ProcessPlans(Build(name)).Where(pl => pl.Steps.Any(s => s.Verb == "mark" && s.Args[0] == "end")))
            {
                var last = plan.Steps.TakeLast(3).Select(s => s.Verb).ToList();
                last.Should().Equal(new[] { "expect-no-error", "mark", "quit" }, $"{name} role {plan.Role}");
                // The error check counts from the last mark step, else from the process start: every plan, the one a
                // role runs after its return too, marks start once it plays, so load-time errors stay out.
                plan.Steps.Take(plan.Steps.Count - 3).Should()
                    .Contain(s => s.Verb == "mark" && s.Args[0] == "start", $"{name} role {plan.Role}");
            }
    }

    [Test]
    public void TheSeedRecipe_BindsChildAnimalFishZoneMonolith_AndEndsWithAJoinPoint()
    {
        // two-colony-trade holds none of the DLC facts: the recipe binds them during the run.
        var tradeFacts = FactValues().Where(kv => kv.Key is not ("child" or "animal" or "fishZone" or "monolith"))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        var p = Build(DlcScenarios.SeedMaker, facts: tradeFacts);
        var a = p.PlanA.Steps;
        a.Where(s => s.Verb == "bind-thing").Select(s => s.Args[0]).Should().Equal("child", "animal", "monolith");
        a.Should().Contain(s => s.Verb == "fish-zone" && s.Args[0] == "0");
        a.Should().Contain(s => s.Verb == "devaction" && s.Args[0] == "spawnpawnwithlifestage..." &&
                                s.Args.Contains("HumanlikePreTeenager") && s.Args.Contains("40,50"));
        a.Should().Contain(s => s.Verb == "devaction" && s.Args[0] == "trainanimal" && s.Args.Contains("$animal"));
        a.Should().Contain(s => s.Verb == "wait-read" && s.Args.Last() == "arrived");
        p.Actions.OfType<ConsoleAfterEvent>().Should()
            .ContainSingle(c => c.Role == "a" && c.Event == "readmatch" && c.Command == "joinpoint");
        var day6 = Build(DlcScenarios.Day6Maker);
        day6.PlanA.Steps.Should().Contain(s => s.Verb == "wait-read" && s.Args[0] == "quests" &&
                                               s.Args[1] == "MechanoidSignal" && s.Args.Last() == "arrived");
        day6.EndTick.Should().Be(160000);
    }

    [Test]
    public void Quest1_ChecksEachColonyHasExactlyOne()
    {
        var p = Build("dlc-quest1");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var checks = plan.Steps.Where(s => s.Verb == "expect-quest").Select(s => string.Join(" ", s.Args)).ToList();
            checks.Should().Equal("MechanoidSignal 16 1 1", "MechanoidSignal 18 1 1");
        }
    }

    [Test]
    public void Hold2_HoldsB_ChecksTheQuestMapIsA_AndHashesBsMap()
    {
        var p = Build("dlc-hold2");
        p.HeldHashes.Should().ContainSingle().Which.Should().Be(new HeldHash("a", 1, 7200 + Start, 9600 + Start));
        p.PlanA.Steps.Should().Contain(s => s.Verb == "expect-quest" && s.Args.Last() == "map:0");
        p.PlanA.Steps.Should().Contain(s => IsWorldScope(s) && s.Args[0] == "generatequest...");
        p.PlanB.Steps.Select(s => s.Verb).Should().ContainInOrder("quit-save", "quit");
        p.Settings.ExtraToml.Should().Contain("holdMaps = true");
        p.Actions.OfType<RestartInstanceAfterQuit>().Should().ContainSingle(r => r.Role == "b");
    }

    [Test]
    public void Hold3_WatchesTheClockOnA_AndRestartsTheServerWhileBIsAway()
    {
        var p = Build("dlc-hold3");
        p.PlanA.Steps.Should().Contain(s => s.Verb == "quest-clock" && s.Args[1] == "1");
        p.PlanB.Steps.Should().Contain(s => s.Verb == "devaction" && s.Args[0] == "generatequest..." && !IsWorldScope(s));
        p.Actions.Should().Contain(new RestartServerAfterMark("restart"));
        foreach (var plan in new[] { p.PlanA, p.PlanB })
            plan.Steps.Should().Contain(s => s.Verb == "mark" && s.Args[0] == "restart", plan.Role);
    }

    [Test]
    public void Save1_IsSecondColonyWithoutItsConsoleJoinPoints()
    {
        var p = Build(DlcScenarios.Save1);
        p.Name.Should().Be(DlcScenarios.Save1);
        p.Actions.OfType<ConsoleAfterEvent>().Should().NotContain(a => a.Command == "joinpoint");
        p.PlanB.Steps.Should().Contain(s => s.Verb == "create-faction");
        p.Output.Should().BeNull();
    }

    // ---- plan U Task 6: the forged unsafe actions (S-design section 7, rows 1 and 2) ----

    private static string Text(PlanStep s) => string.Join(" ", new[] { s.Verb }.Concat(s.Args));

    private static List<string> Texts(Plan plan) => plan.Steps.Select(Text).ToList();

    // The steps that prove a cancel on one role. On the cancel signal itself: the line was logged once, no pawn holds
    // the job and no confirmation dialog is open. Under the C6 backstop (same line) the job would have run: its first
    // toil opens the void awakening confirmation and the pawn is still in the last 360-tick wait when the line comes, so
    // these reads tell the command-time cancel from C6. 600 timers later the job and the line count are read again, and
    // the monolith stays at Waking.
    private static void ShowsTheCancel(Plan plan, string id, string job)
    {
        var texts = Texts(plan);
        var signal = id.ToLowerInvariant() + "-cancelled";
        texts.Should().Contain($"wait-read cancels {id} 1 {signal}", plan.Role);
        var steps = plan.Steps.ToList();
        var at = steps.FindIndex(s => s.Condition.Kind == ConditionKind.Event && s.Condition.Name == signal);
        at.Should().BeGreaterThan(-1, plan.Role);
        steps.Skip(at).Take(5).Select(s => (s.Condition.Kind, s.Condition.Number, Text(s))).Should().Equal(
            new[]
            {
                (ConditionKind.Event, 0, $"expect-read cancels {id} 1"),
                (ConditionKind.Playing, 0, $"expect-read job-count {job} 0"),
                (ConditionKind.Playing, 0, "expect-read window Dialog_MessageBox 0"),
                (ConditionKind.TimerAfter, 600, $"expect-read job-count {job} 0"),
                (ConditionKind.Playing, 0, $"expect-read cancels {id} 1"),
            }, plan.Role);
        texts.Skip(at).Should().Contain("expect-read anomaly-level - Waking", plan.Role);
    }

    [Test]
    public void UnsafeRows_AreRegistered_OnTheDlcSeed_AndReadTheMonolith()
    {
        foreach (var row in new[] { Forged, Reload })
        {
            DlcScenarios.Names.Should().Contain(row);
            DlcScenarios.Required[row].Should().Equal("aFaction", "bFaction", "aMap", "bMap", "monolith");
            DlcScenarios.SeedOf(row).Should().Be(DlcScenarios.DlcSeed);
            DlcScenarios.DefaultTicks(row).Should().Be(12000);
        }
    }

    // The client's cancel (UnsafeActions.Cancel) logs this line on every PC; the read key `cancels` counts it.
    [Test]
    public void TheCancelLine_IsTheClientsLine() =>
        DlcChecks.CancelLine("MONO-AWAKEN").Should()
            .Be("Unsafe action MONO-AWAKEN was cancelled: the server does not allow it.");

    [Test]
    public void Forged_StartsOff_AForgesTheActivationAtWaking_AndBothRolesSeeTheCancel()
    {
        var p = Build(Forged);
        p.Settings.AllowUnsafeActions.Should().BeFalse();
        var a = Texts(p.PlanA);
        a.Should().ContainInOrder("devaction setanomalylevel... Waking", "expect-read unsafe-actions - off",
            "forge-activate $colonist 903");
        a.Should().Contain("bind-thing colonist Human 0 oldest");
        // dlc-two-colony holds no pilot console, so the row forges only what the seed has.
        a.Should().NotContain(t => t.StartsWith("forge-pilot", StringComparison.Ordinal));
        p.PlanB.Steps.Should().NotContain(s => s.Verb.StartsWith("forge-", StringComparison.Ordinal));
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            ShowsTheCancel(plan, "MONO-AWAKEN", "ActivateMonolith");
            Texts(plan).Should().NotContain(t => t.Contains("GRAV-PILOT"), plan.Role);
        }
    }

    [Test]
    public void Forged_WithAPilotConsoleFact_AlsoForgesThePilotJob()
    {
        var facts = FactValues();
        facts["pilotConsole"] = "904";
        var p = Build(Forged, facts: facts);
        Texts(p.PlanA).Should().ContainInOrder("forge-activate $colonist 903", "forge-pilot $colonist 904");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            ShowsTheCancel(plan, "MONO-AWAKEN", "ActivateMonolith");
            ShowsTheCancel(plan, "GRAV-PILOT", "PilotConsole");
        }
    }

    [Test]
    public void Reload_StartsOn_TheRigReloadsItOffAtTheMark_ThenAForgesTheActivation()
    {
        var p = Build(Reload);
        p.Settings.AllowUnsafeActions.Should().BeTrue();
        p.Actions.Should().Contain(new ReloadSettingsAfterMark("unsafe-off", AllowUnsafeActions: false));

        var a = Texts(p.PlanA);
        a.Should().ContainInOrder("devaction setanomalylevel... Waking", "expect-read unsafe-actions - on",
            "mark unsafe-off", "wait-read unsafe-actions - off flag-off", "expect-gizmo 903 Activate disabled",
            "forge-activate $colonist 903");
        var forge = p.PlanA.Steps.Single(s => s.Verb == "forge-activate");
        p.PlanA.Steps.Take(p.PlanA.Steps.ToList().IndexOf(forge)).Should()
            .Contain(s => s.Condition.Kind == ConditionKind.Event && s.Condition.Name == "flag-off",
                "A forges only once its own flag reads off");
        Texts(p.PlanB).Should().ContainInOrder("mark unsafe-off", "wait-read unsafe-actions - off flag-off");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
            ShowsTheCancel(plan, "MONO-AWAKEN", "ActivateMonolith");
    }

    [Test]
    public void Reload_TakesAJoinPointAfterTheCancel_AndBRejoinsFromIt()
    {
        var p = Build(Reload);
        var markTimer = p.PlanA.Steps.Single(s => Text(s) == "mark unsafe-off").Condition.Number;
        var joinPoint = p.Actions.OfType<ConsoleAt>().Should().ContainSingle(c => c.Command == "joinpoint").Subject;
        joinPoint.Tick.Should().BeGreaterThan(markTimer + 1800);
        var rejoin = p.PlanB.Steps.Single(s => s.Verb == "rejoin");
        rejoin.Condition.Number.Should().BeGreaterThan(joinPoint.Tick);

        // After the join point (and B's rejoin from it) each role marks again, so the error check leaves the reload's
        // known lines out, and the flag and the single cancel line still hold.
        foreach (var plan in new[] { p.PlanA, p.PlanB })
            Texts(plan).Should().ContainInOrder("mark settled", "expect-read unsafe-actions - off",
                "expect-read cancels MONO-AWAKEN 1", "expect-no-error");
        Texts(p.PlanB).Should().ContainInOrder("rejoin", "mark settled");
    }

    // The end's expect-no-error counts only from the mark settled. A second one, after the cancel and before the join
    // point (A) or the rejoin (B), counts from the mark unsafe-off, so the reload, the forge and the cancel are covered.
    [Test]
    public void Reload_ChecksForErrorsFromTheReloadMark_BeforeTheJoinPointAndTheRejoin()
    {
        var p = Build(Reload);
        foreach (var (plan, next) in new[] { (p.PlanA, "mark settled"), (p.PlanB, "rejoin") })
        {
            var texts = Texts(plan);
            var off = texts.IndexOf("mark unsafe-off");
            var check = texts.IndexOf("expect-no-error");
            check.Should().BeGreaterThan(texts.LastIndexOf("expect-read window Dialog_MessageBox 0"), plan.Role);
            texts.Skip(off + 1).Take(check - off - 1).Should().NotContain(t => t.StartsWith("mark ", StringComparison.Ordinal),
                plan.Role);
            texts[check + 1].Should().Be(next, plan.Role);
        }
    }

    [Test]
    public void EveryPlan_Parses()
    {
        foreach (var name in DlcScenarios.Names)
            foreach (var plan in ProcessPlans(Build(name)))
            {
                var text = PlanText.Format(plan);
                PlanText.Format(PlanParser.Parse(text)).Should().Be(text, name);
            }
    }
}

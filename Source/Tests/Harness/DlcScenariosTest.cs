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
        DlcScenarios.Names.Should().HaveCount(31).And.OnlyHaveUniqueItems();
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
        DlcScenarios.SeedOf("dlc-ri2").Should().Be("dlc-two-colony-ri2");
    }

    // Q5708 ops: the growth window opens only at the letter's timeout, so R-BIO2 reads it past the timeout on both roles
    // and runs past the read.
    [Test]
    public void Bio2_ReadsTheWindowPastTheLettersTimeout_OnBothRoles()
    {
        var p = Build("dlc-bio2");
        var birthday = p.PlanA.Steps.Single(s => s.Verb == "devaction" && s.Args[0] == "forcebirthday");
        var aRead = p.PlanA.Steps.Single(s => s.Verb == "expect-read" && s.Args[0] == "window");
        var bRead = p.PlanB.Steps.Single(s => s.Verb == "expect-read" && s.Args[0] == "window");
        var aEnd = p.PlanA.Steps.Single(s => s.Verb == "expect-no-error");
        aRead.Condition.Kind.Should().Be(ConditionKind.TimerAtLeast);
        bRead.Condition.Should().Be(aRead.Condition);
        (aRead.Condition.Number - birthday.Condition.Number).Should().BeGreaterThan(DlcScenarios.GrowthLetterTimeout);
        aRead.Args.Should().Equal("window", DlcScenarios.GrowthWindow, "1");
        bRead.Args.Should().Equal("window", DlcScenarios.GrowthWindow, "0");
        aEnd.Condition.Number.Should().BeGreaterThan(aRead.Condition.Number);
        Scenarios.DefaultTicks("dlc-bio2").Should().BeGreaterThan(DlcScenarios.BioTwoCheckAt);
    }

    // R-MONO2: the reveal letter goes to A's archive, which B's History view never lists, so both roles wait for it in
    // A's archive as their own PC holds it; 600 timers after `revealed` both check A's archive holds it and record the
    // count, and A also checks its own History view.
    // R-BIO2's machine check comes at the session's start (`grown`): the colonist bar's window option reads 1 on A and
    // 0 on B, at the signal and 600 timers later (ctl-a, without BIO-2, offers it to B). A's resume watchers cover both
    // maps, so a letter pause no longer stops the clocks before the timeout.
    [Test]
    public void Bio2_ReadsTheWindowOptionAtTheSessionsStart_AndResumesPauses()
    {
        var p = Build("dlc-bio2");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var expected = plan.Role == "a" ? "1" : "0";
            var texts = Texts(plan);
            var wait = texts.IndexOf("wait-read growth-session 901 1 grown");
            wait.Should().BeGreaterThan(-1, plan.Role);
            texts[wait + 1].Should().Be("expect-read growth-option 901 " + expected, plan.Role);
            plan.Steps[wait + 1].Condition.Should().Be(new PlanCondition(ConditionKind.Event, 0, "grown"));
            texts[wait + 2].Should().Be("expect-read growth-option 901 " + expected, plan.Role);
            plan.Steps[wait + 2].Condition.Should().Be(new PlanCondition(ConditionKind.TimerAfter, 600));
        }
        var a = Texts(p.PlanA);
        a.Should().Contain("resume-paused 0 3").And.Contain("resume-paused 1 3");
        a.IndexOf("resume-paused 0 3").Should().BeLessThan(a.IndexOf("mark start"));
        Texts(p.PlanB).Should().NotContain(t => t.StartsWith("resume-paused"));
    }

    [Test]
    public void MonoTwo_WaitsForTheRevealLetterInAsArchive_OnBothRoles()
    {
        var p = Build("dlc-mono2");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var steps = plan.Steps.ToList();
            var texts = Texts(plan);
            var start = texts.IndexOf("mark start");
            var wait = texts.IndexOf("wait-read archive-letters 16:ThreatBig 1 revealed");
            wait.Should().BeGreaterThan(start, plan.Role);
            steps[wait + 1].Condition.Should().Be(new PlanCondition(ConditionKind.Event, 0, "revealed"), plan.Role);
            texts[wait + 2].Should().Be("expect-archive 16 letter any 1 def:ThreatBig", plan.Role);
            steps[wait + 2].Condition.Should().Be(new PlanCondition(ConditionKind.TimerAfter, 600));
            texts[wait + 3].Should().Be("expect-read archive-letters 16:ThreatBig *", plan.Role);
            texts.Should().NotContain(t => t.StartsWith("wait-read history-letters"), plan.Role);
        }
        var a = Texts(p.PlanA);
        a.Should().ContainInOrder("expect-read archive-letters 16:ThreatBig *", "expect-news view letter def:ThreatBig 1",
            "expect-read history-letters ThreatBig *");
        Texts(p.PlanB).Should().NotContain(t => t.StartsWith("expect-news") || t.StartsWith("expect-read history"));
        Scenarios.DefaultTicks("dlc-mono2").Should().Be(36000);
    }

    [Test]
    public void RiTwo_RunsOnTheDerivedSeed_AndCountsTheFestivalLetterInAsArchiveOnly()
    {
        DlcScenarios.SeedOf("dlc-ri2").Should().Be("dlc-two-colony-ri2");
        var p = Build("dlc-ri2");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            Texts(plan).Should().NotContain(t => t.StartsWith("devaction"), "the derived seed needs no time jump");
            var checks = plan.Steps.Where(s => s.Verb == "expect-archive").ToList();
            checks.Should().HaveCount(2);
            checks[0].Args.Take(5).Should().Equal("16", "letter", "any", "1", "def:NeutralEvent");
            checks[1].Args.Take(6).Should().Equal("18", "letter", "any", "0", "0", "def:NeutralEvent");
            foreach (var check in checks)
                check.Args.TakeLast(2).Should().Equal("label:" + DlcScenarios.FestivalLabelWord, "since:218542");
            var at = plan.Steps.ToList().IndexOf(checks[0]);
            plan.Steps[at].Condition.Should().Be(new PlanCondition(ConditionKind.TimerAtLeast, Start + DlcScenarios.RiTwoCheckAt));
            plan.Steps[at + 1].Should().Be(checks[1]);
        }
        Scenarios.DefaultTicks("dlc-ri2").Should().BeGreaterThan(DlcScenarios.RiTwoCheckAt);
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

    // R-ANO4: A views the corpse's cell and the debug teleport moves it; both roles read its cell four times. The
    // check is the first read after the click: A's read of `thing-cell $corpse` at ActAt + 2,400 (k = 2), which must
    // differ from the cell kept before the click. B never views A's map.
    [Test]
    public void AnoFour_TeleportsTheCorpseWhileAViewsIt()
    {
        var p = Build("dlc-ano4");
        var a = Texts(p.PlanA);
        var keep = a.IndexOf("expect-read thing-cell $corpse *>corpseCell");
        var view = a.IndexOf("view-map 0 $corpseCell");
        var click = a.IndexOf("gizmo-click $corpse Teleport");
        keep.Should().BeGreaterThan(a.IndexOf("bind-thing corpse " + DlcScenarios.CorpseDef + " 0 newest"));
        view.Should().BeGreaterThan(keep);
        click.Should().BeGreaterThan(view);
        // "DEV: Teleport" needs god mode (DebugSettings.ShowDevGizmos): A turns it on right before the click at
        // ActAt + 1,500 and off right after it. B never turns it on.
        a[click - 1].Should().Be("god-mode on");
        a[click + 1].Should().Be("god-mode off");
        var godOn = p.PlanA.Steps[click - 1];
        p.PlanA.Steps[click].Condition.Kind.Should().Be(ConditionKind.Playing);
        p.PlanA.Steps[click + 1].Condition.Kind.Should().Be(ConditionKind.Playing);
        p.PlanB.Steps.Should().NotContain(s => s.Verb == "god-mode");
        var clickStep = godOn;
        var kept = p.PlanA.Steps.Single(s => s.Verb == "devaction");
        (clickStep.Condition.Number - kept.Condition.Number).Should().Be(1500);
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var reads = plan.Steps.Where(s => s.Verb == "expect-read" && s.Args[2] == "*").ToList();
            reads.Select(r => r.Condition.Number - kept.Condition.Number).Should().Equal(1200, 2400, 3600, 4800);
            reads.Should().OnlyContain(r => r.Args[0] == "thing-cell" && r.Args[1] == "$corpse");
        }
        var afterClick = p.PlanA.Steps.Where(s => s.Verb == "expect-read" && s.Args[2] == "*")
            .First(r => r.Condition.Number > clickStep.Condition.Number);
        (afterClick.Condition.Number - kept.Condition.Number).Should().Be(2400);
        // The machine check: right after A's k = 2 reading, A reads the cell again and it must differ from the kept one.
        var differs = p.PlanA.Steps.Single(s => s.Args.Count == 3 && s.Args[2] == "!$corpseCell");
        differs.Verb.Should().Be("expect-read");
        differs.Condition.Should().Be(afterClick.Condition);
        p.PlanB.Steps.Should().NotContain(s => s.Args.Count == 3 && s.Args[2].StartsWith("!"));
        p.PlanB.Steps.Where(s => s.Verb == "view-map").Select(s => s.Args[0]).Should().OnlyContain(m => m == "1");
        p.PlanB.Steps.Should().NotContain(s => s.Verb == "gizmo-click");
        // ctl-a reads A's camera, and a batch camera's view rect holds no cell: run refuses a batch A.
        DlcScenarios.ModeRefusal("dlc-ano4", LaunchMode.Batch, LaunchMode.Batch).Should().Contain("--mixed");
        DlcScenarios.ModeRefusal("dlc-ano4", LaunchMode.Windowed, LaunchMode.Batch).Should().BeNull();
    }

    // R4: the four monolith gizmo rows read or click the Activate command, which vanilla's gizmo code cannot draw in a
    // batch instance (null terrain texture), so a batch A is refused.
    [Test]
    public void ModeRefusal_TheGizmoRowsNeedAWindowedA()
    {
        foreach (var row in new[] { "dlc-guard-off", "dlc-guard-on", "dlc-mono-end", DlcScenarios.UnsafeReload })
        {
            DlcScenarios.ModeRefusal(row, LaunchMode.Batch, LaunchMode.Batch).Should().Contain("--mixed", row);
            DlcScenarios.ModeRefusal(row, LaunchMode.Windowed, LaunchMode.Batch).Should().BeNull(row);
            DlcScenarios.ModeRefusal(row, LaunchMode.Windowed, LaunchMode.Windowed).Should().BeNull(row);
        }
        DlcScenarios.ModeRefusal("dlc-bio1", LaunchMode.Batch, LaunchMode.Batch).Should().BeNull();
    }

    // Rig sweep 1205 (P77): animal-column opens the Animals tab and draws its table, and a batch A throws in Verse.Text.
    [Test]
    public void ModeRefusal_TheAnimalRowNeedsAWindowedA()
    {
        DlcScenarios.ModeRefusal("dlc-anim", LaunchMode.Batch, LaunchMode.Batch).Should().Contain("--mixed");
        DlcScenarios.ModeRefusal("dlc-anim", LaunchMode.Windowed, LaunchMode.Batch).Should().BeNull();
    }

    // R4: the level set to Waking logs the known 6da804d6 error after the start mark, so these rows count only the
    // unknown errors at their end (Stirring rows, as R-MONO2, keep the counting check).
    [Test]
    public void TheLevelWakingRows_EndWithTheUnknownErrorCheck()
    {
        foreach (var name in new[] { "dlc-guard-off", "dlc-guard-on", "dlc-mono3", "dlc-mono-end", Forged })
            foreach (var plan in ProcessPlans(Build(name)))
                plan.Steps.Last(s => s.Verb == "expect-no-error").Args.Should().Equal(["unknown"], $"{name} {plan.Role}");
    }

    [Test]
    public void TheOtherPlainRows_KeepTheCountingEndCheck()
    {
        foreach (var name in new[] { "dlc-bio1", "dlc-mono2", "dlc-ano4" })
            foreach (var plan in ProcessPlans(Build(name)))
                plan.Steps.Last(s => s.Verb == "expect-no-error").Args.Should().BeEmpty($"{name} {plan.Role}");
    }

    // R-MONO3: A sets level Waking, fires the pit gate and begins its collapse (PitGate.BeginCollapsing, synced and
    // debug only). The collapse lasts 25,000 to 27,500 ticks and stage 2 holds the last 3,600, so the row runs past
    // the latest collapse tick. A and B stay on their own maps. Every wait of the plan is bounded by a timer, so a B
    // that cannot see A's collapse (it joined after A's gate was gone: rig round 9) ends inconclusive, never hangs.
    [Test]
    public void MonoThree_CollapsesTheGateWhileAViewsIt_AndEveryWaitIsBounded()
    {
        var p = Build("dlc-mono3");
        var a = Texts(p.PlanA);
        a.Should().ContainInOrder("devaction setanomalylevel... Waking", "devaction doincident PitGate",
            "wait-read thing-count 0:PitGate >=1 emerged", "bind-thing pitgate PitGate 0 oldest", "pit-collapse $pitgate");
        p.PlanB.Steps.Should().NotContain(s => s.Verb == "pit-collapse");
        var emerge = $"signal-after {DlcScenarios.PitEmergeBound} emerged";
        var stage = $"signal-after {DlcScenarios.PitStageBound} stage2";
        DlcScenarios.PitEmergeBound.Should().BeGreaterThan(DlcScenarios.PitEmergeMaxTicks);
        DlcScenarios.PitStageBound.Should().BeGreaterThan(DlcScenarios.PitCollapseMaxTicks);
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var texts = Texts(plan);
            var wait = texts.IndexOf("wait-read thing-count 0:PitGate >=1 emerged");
            wait.Should().BeGreaterThan(texts.IndexOf("mark start"), plan.Role);
            texts[wait + 1].Should().Be(emerge, plan.Role);
            // A holds its gate or fails (an error: the incident always makes one); B binds softly, so a B without a gate reads `gone` below.
            var soft = plan.Role == "b" ? " soft" : "";
            texts[wait + 2].Should().Be("bind-thing pitgate PitGate 0 oldest" + soft, plan.Role);
            plan.Steps[wait + 2].Condition.Should().Be(new PlanCondition(ConditionKind.Event, 0, "emerged"), plan.Role);
            texts[wait + (plan.Role == "a" ? 4 : 3)].Should().Be("cancel-read emerged", plan.Role);
            texts.IndexOf("wait-read pit-stage $pitgate 2 stage2").Should().BeGreaterThan(wait + 3, plan.Role);
        }
        var bindIndex = Texts(p.PlanA).IndexOf("bind-thing pitgate PitGate 0 oldest");
        Texts(p.PlanA)[bindIndex + 1].Should().Be("pit-collapse $pitgate", "the collapse follows the bind at once");
        // The pass read of both roles: wait for stage 2, then read 2 again on the same signal. A read 300 timers later
        // raced the collapse (rig round 2, row A1: the stage read 2 on the signal and `gone` five seconds later).
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var texts = Texts(plan);
            var wait = texts.IndexOf("wait-read pit-stage $pitgate 2 stage2");
            wait.Should().BeGreaterThan(-1, plan.Role);
            // Three ways to the same signal: stage 2 seen, the gate gone, or the timer (a bound gate that never collapses).
            texts[wait + 1].Should().Be("wait-read pit-stage $pitgate gone stage2", plan.Role);
            texts[wait + 2].Should().Be(stage, plan.Role);
            texts[wait + 3].Should().Be("precondition pit-stage $pitgate 2 stage2-reached", plan.Role);
            texts[wait + 4].Should().Be("mark stage2");
            texts[wait + 5].Should().Be("expect-read pit-stage $pitgate 2");
            texts[wait + 6].Should().Be("cancel-read stage2");
            for (var i = 3; i <= 6; i++)
                plan.Steps[wait + i].Condition.Should().Be(new PlanCondition(ConditionKind.Event, 0, "stage2"));
            plan.Steps.Skip(wait).Should().NotContain(st => st.Condition.Kind == ConditionKind.TimerAfter && st.Condition.Number == 300,
                "no wait follows the stage signal");
        }
        foreach (var plan in new[] { p.PlanA, p.PlanB })
            plan.Steps.Where(s => s.Verb == "view-map").Select(s => s.Args[0]).Should()
                .OnlyContain(m => m == (plan.Role == "a" ? "0" : "1"));
        Scenarios.DefaultTicks("dlc-mono3").Should().BeGreaterThan(DlcScenarios.ActAt + DlcScenarios.PitCollapseBeginBy +
            DlcScenarios.PitEmergeMaxTicks + DlcScenarios.PitCollapseMaxTicks);
    }

    // The late B of rig round 9: no read ever matches (the only gate stays idle, or there is none), so only the timers raise a
    // signal. Walking each plan with the timers alone must reach the unmet-precondition step and the end of the plan.
    [TestCase("a")]
    [TestCase("b")]
    public void MonoThree_WhenNoReadEverMatches_TheTimersCarryThePlanToItsPreconditionAndItsEnd(string role)
    {
        var built = Build("dlc-mono3");
        var plan = role == "a" ? built.PlanA : built.PlanB;
        var raised = new HashSet<string> { "end" };
        var after = new List<(string Signal, int At)>();
        var cursor = 0;
        var reached = new List<string>();
        var start = SeedFor("dlc-mono3").StartTimer;
        // B plays about 2,000 timers after the seed's start (the header of DlcScenarios); its emerged timer must still lie past the
        // latest emergence, which is the incident (ActAt + 300) plus PitEmergeMaxTicks.
        var firstFrame = role == "b" ? start + 2000 : start - 100;
        var emergeDue = -1;
        for (var timer = firstFrame; timer < start + 120000 && cursor < plan.Steps.Count; timer++)
        {
            foreach (var due in after.Where(x => timer >= x.At).ToList())
            {
                raised.Add(due.Signal);
                after.Remove(due);
            }
            var step = plan.Steps[cursor];
            if (!PlanCursor.Holds(step.Condition, true, timer, start, raised.Contains))
                continue;
            if (step.Verb == "signal-after")
            {
                after.Add((step.Args[1], timer + int.Parse(step.Args[0])));
                if (step.Args[1] == "emerged")
                    emergeDue = timer + int.Parse(step.Args[0]);
            }
            else if (step.Verb == "cancel-read")
                after.RemoveAll(x => x.Signal == step.Args[0]);
            reached.Add(Text(step));
            cursor++;
        }
        cursor.Should().Be(plan.Steps.Count, "the cursor reaches the end of the plan on timers alone");
        reached.Should().Contain("precondition pit-stage $pitgate 2 stage2-reached");
        emergeDue.Should().BeGreaterThan(start + DlcScenarios.ActAt + 300 + DlcScenarios.PitEmergeMaxTicks,
            "the emerged timer of " + role + " is due after the latest emergence");
    }

    // The v0.1.1 rig run: every hold row try failed A's end check on the known batch Verse.Text line of the join point
    // reload. The hold rows' end checks leave out the known errors (`expect-no-error unknown`), on A and on B's return
    // plan; the level Waking rows (R4) end with it as well; every other row keeps the plain check.
    [Test]
    public void HoldRows_EndChecksLeaveOutTheKnownErrors()
    {
        foreach (var name in Rows)
        {
            var p = Build(name);
            var hold = name is "dlc-hold2" or "dlc-hold3";
            var checksUnknown = hold || name is "dlc-guard-off" or "dlc-guard-on" or "dlc-mono3" or "dlc-mono-end" or "dlc-trade" or "dlc-baby" or "dlc-mono1" or "dlc-ano6" or "dlc-unsafe-forged";
            var plans = new List<Plan> { p.PlanA };
            plans.AddRange(p.Actions.OfType<RestartInstanceAfterQuit>().Select(r => r.Plan));
            if (!hold)
                plans.Add(p.PlanB);
            if (hold)
                plans.Should().HaveCountGreaterThan(1, $"{name} has A's plan and a return plan");
            foreach (var plan in plans)
            {
                var unknown = plan.Steps.Where(s => s.Verb == "expect-no-error" && s.Args.SequenceEqual(["unknown"]));
                // Each hold plan (A's and each return plan) ends with exactly one; no other plan has one.
                unknown.Should().HaveCount(checksUnknown ? 1 : 0, $"{name} {plan.Role}");
                if (!plan.Steps.Any(s => s.Verb == "expect-no-error"))
                    continue;
                var end = plan.Steps.Last(s => s.Verb == "expect-no-error");
                end.Args.Should().Equal(checksUnknown ? new[] { "unknown" } : Array.Empty<string>(), $"{name} {plan.Role}");
            }
        }
    }

    // R-HOLD2 and R-HOLD3 pin the path of the debug quest. Whether the generated quest runs is for the rig run to say.
    [Test]
    public void HoldRows_UseTheQuestPathOfAScriptThatPeacefulSeedsAccept()
    {
        DlcScenarios.HoldScript.Should().Be("ThreatReward_GameCondition_Joiner");
        var p2 = Build("dlc-hold2");
        p2.PlanA.Steps.Single(s => s.Verb == "devaction" && s.Args[0] == "generatequest...").Args
            .Should().Equal("generatequest...", "ThreatReward_GameCondition_Joiner", "500points", "world");
        p2.PlanA.Steps.Single(s => s.Verb == "expect-quest").Args[0].Should().Be("ThreatReward_GameCondition_Joiner");
        var p3 = Build("dlc-hold3");
        p3.PlanB.Steps.Single(s => s.Verb == "devaction" && s.Args[0] == "generatequest...").Args
            .Should().Equal("generatequest...", "ThreatReward_GameCondition_Joiner", "500points");
        p3.PlanA.Steps.Single(s => s.Verb == "quest-clock").Args[0].Should().Be("ThreatReward_GameCondition_Joiner");
        // The offer lasts 1 to 2 days (60,000 to 120,000 ticks) of B's map clock; the row runs past the longest.
        Scenarios.DefaultTicks("dlc-hold3").Should().BeGreaterThan(DlcScenarios.ActAt + 120000);
    }

    // wait-read does not block (its watcher raises the signal later), so the step after it must wait for the signal.
    [Test]
    public void MonoEnd_ChecksTheCreditsAfterTheDisruptSignal_OnBothRoles()
    {
        var p = Build("dlc-mono-end");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var steps = plan.Steps.ToList();
            var wait = steps.FindIndex(s => s.Verb == "wait-read");
            steps[wait + 1].Condition.Should().Be(new PlanCondition(ConditionKind.Event, 0, "disrupted"), plan.Role);
            steps[wait + 2].Verb.Should().Be("expect-read");
            steps[wait + 2].Condition.Kind.Should().Be(ConditionKind.TimerAfter);
        }
    }

    // R-MONO1 (sweep P69): the dialog is drawn only on its map's view, so B reads while it views A's map; A answers well
    // after the read; the rejoin is gated on the join point; the end check counts unknown errors only.
    [Test]
    public void Mono1_BReadsTheDialogOnAsMap_AfterTheJoinPoint_BeforeAAnswers_AndCountsUnknownErrorsOnly()
    {
        var p = Build("dlc-mono1");
        p.JoinPointBeforeRejoin.Should().BeTrue();
        p.Actions.OfType<ConsoleAfterEvent>().Should().ContainSingle(c => c.Command == "joinpoint");
        var b = p.PlanB.Steps.ToList();
        var rejoin = b.FindIndex(s => s.Verb == "rejoin");
        b[rejoin].Condition.Should().Be(new PlanCondition(ConditionKind.Event, 0, JoinOrderCheck.DoneSignal));
        // As dlc-qctx3's rejoin does: B sets its speed again once it plays after the rejoin.
        b[rejoin + 1].Verb.Should().Be("speed");
        b[rejoin + 1].Condition.Should().Be(new PlanCondition(ConditionKind.Playing, 0));
        var read = b.FindIndex(s => s.Verb == "expect-read" && s.Args[0] == "window");
        var viewA = b.FindLastIndex(read, s => s.Verb == "view-map");
        viewA.Should().BeGreaterThan(rejoin);
        b[viewA].Args.Should().Equal("0");
        var back = b.FindIndex(read, s => s.Verb == "view-map");
        back.Should().BeGreaterThan(read);
        b[back].Args.Should().Equal("1");
        // The read comes 600 timers after B plays again; A answers later than that, with room for the join point wait.
        b[read].Condition.Should().Be(new PlanCondition(ConditionKind.TimerAfter, 600));
        var answer = p.PlanA.Steps.Single(s => s.Verb == "dialog-option");
        var order = p.PlanA.Steps.Single(s => s.Verb == "order-job");
        (answer.Condition.Number - order.Condition.Number).Should().Be(DlcScenarios.MonoAnswerAt);
        DlcScenarios.MonoAnswerAt.Should().BeGreaterThanOrEqualTo(4800);
        Scenarios.DefaultTicks("dlc-mono1").Should().BeGreaterThan(DlcScenarios.ActAt + DlcScenarios.MonoAnswerAt + 2400);
        foreach (var plan in new[] { p.PlanA, p.PlanB })
            plan.Steps.Should().Contain(s => s.Verb == "expect-no-error" && s.Args.SequenceEqual(new[] { DlcChecks.UnknownOnly }), plan.Role);
    }

    // R-ANO6 is an owner check (q5708 prep 4.2). Plain "Spawn thing" leaves out player-buildable buildings, so the row
    // spawns the spot through "Spawn thing with wipe mode"; its end check leaves out the known Stirring error.
    [Test]
    public void Ano6_SpawnsTheSpotThroughTheWipeModeList_AndCountsUnknownErrorsOnly()
    {
        var p = Build("dlc-ano6");
        var spawn = p.PlanA.Steps.Where(s => s.Verb == "devaction" && s.Args.Contains(DlcScenarios.RitualSpotLabel)).ToList();
        spawn.Should().ContainSingle().Which.Args.Should().StartWith(new[] { "spawnthingwithwipemode", "Vanish" });
        p.PlanA.Steps.Should().NotContain(s => s.Verb == "devaction" && s.Args[0] == "spawnthing");
        p.PlanA.Steps.Should().Contain(s => s.Verb == "expect-no-error" && s.Args.SequenceEqual(new[] { DlcChecks.UnknownOnly }));
        File.ReadAllText(DlcRowsScenariosTest.Root("docs/harness.md")).Should().Contain("owner check (q5708 prep 4.2); not automatable as built");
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
            "mark unsafe-off", "wait-read unsafe-actions - off flag-off", "expect-gizmo 903 @targeter guarded",
            "forge-activate $colonist 903");
        // The gizmo read runs on A's own flag-off signal, before the forge.
        p.PlanA.Steps.Single(s => s.Verb == "expect-gizmo").Condition.Should()
            .Match<PlanCondition>(c => c.Kind == ConditionKind.Event && c.Name == "flag-off");
        var forge = p.PlanA.Steps.Single(s => s.Verb == "forge-activate");
        p.PlanA.Steps.Take(p.PlanA.Steps.ToList().IndexOf(forge)).Should()
            .Contain(s => s.Condition.Kind == ConditionKind.Event && s.Condition.Name == "flag-off",
                "A forges only once its own flag reads off");
        Texts(p.PlanB).Should().ContainInOrder("mark unsafe-off", "wait-read unsafe-actions - off flag-off");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
            ShowsTheCancel(plan, "MONO-AWAKEN", "ActivateMonolith");
    }

    // R1Q: every rig read of the label word "Activate" at Waking found no command (absent), on 5707, 5708 and 5709.
    // Every row that reads or clicks the monolith's Activate command names it by its icon, as the mod's guard does,
    // and the rows that expect the guard expect `guarded`, which a vanilla reason cannot give.
    [Test]
    public void TheMonolithRows_NameTheActivateCommandByItsIcon()
    {
        foreach (var (row, step) in new[]
                 {
                     (Reload, "expect-gizmo 903 @targeter guarded"),
                     ("dlc-guard-off", "expect-gizmo 903 @targeter guarded"),
                     ("dlc-guard-on", "expect-gizmo 903 @targeter enabled"),
                     ("dlc-mono-end", "gizmo-click 903 @targeter"),
                 })
        {
            var p = Build(row);
            Texts(p.PlanA).Should().Contain(step, row);
            foreach (var plan in ProcessPlans(p))
            {
                plan.Steps.Where(s => s.Verb is "expect-gizmo" or "gizmo-click")
                    .Should().OnlyContain(s => s.Args[1] == DlcChecks.TargeterWord, row);
                PlanParser.Parse(PlanText.Format(plan)).Steps.Should().HaveCount(plan.Steps.Count, row);
            }
        }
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

    // ---- v0.1.2, Task 8: R-BIO1's return half ----

    [Test]
    public void BioOneReturn_PlanAHasTheTripInOrder()
    {
        var p = Build("dlc-bio1-return");
        var a = Texts(p.PlanA);

        a.SkipWhile(t => t != "devaction forcebirthday pawn 901").Take(17).Should().Equal(
            "devaction forcebirthday pawn 901",
            "wait-read growth-session 901 1 grown",
            "mark away",
            "form-open 0",
            "transfer-count 901 1",
            "wait-read transfer-count 901 1 counted",
            "expect-read transfer-count 901 1",
            "form-instant 0",
            "wait-read map-held 901 none gone",
            "expect-read growth-session 901 0",
            "expect-read caravan-of 901 *>trip",
            "expect-read map-held 901 none",
            "caravan-enter $trip 0",
            "wait-read map-held 901 0 back",
            "expect-read map-held 901 0",
            "expect-read growth-session 901 0",
            "expect-read caravan-of 901 none");
        var steps = p.PlanA.Steps.ToList();
        // The marks count from the seed's start timer (StartShift); the steps relative to the birthday do not move.
        steps[a.IndexOf("devaction forcebirthday pawn 901")].Condition.Should()
            .Be(new PlanCondition(ConditionKind.TimerAtLeast, Start + DlcScenarios.ActAt));
        steps[a.IndexOf("form-instant 0")].Condition.Should()
            .Be(new PlanCondition(ConditionKind.TimerAfter, DlcScenarios.BioReturnFormDelay));
        steps[a.IndexOf("expect-read growth-session 901 0")].Condition.Should()
            .Be(new PlanCondition(ConditionKind.TimerAfter, DlcScenarios.BioReturnAwayRead));
        steps[a.IndexOf("caravan-enter $trip 0")].Condition.Should()
            .Be(new PlanCondition(ConditionKind.TimerAfter, DlcScenarios.BioReturnEnterDelay));
    }

    // The count is a buffered synced field (sent 200 ms after the last change), so the instant form must wait behind it:
    // a form that outran the count would form on A (local count) and fail on B.
    [Test]
    public void BioOneReturn_FormsOnlyAfterTheCountHadTimeToTravel_AndTheCountIsTheOnlyOne()
    {
        var a = Texts(Build("dlc-bio1-return").PlanA);

        a.Count(t => t.StartsWith("transfer-count ")).Should().Be(1);
        a.IndexOf("form-instant 0").Should().BeGreaterThan(a.IndexOf("transfer-count 901 1"));
        DlcScenarios.BioReturnFormDelay.Should().BeGreaterThanOrEqualTo(600);
    }

    [Test]
    public void BioOneReturn_PlanBWaitsForTheChildToLeaveAndReturn()
    {
        var p = Build("dlc-bio1-return");
        var b = Texts(p.PlanB);

        b.SkipWhile(t => t != "wait-read map-held 901 none gone").Take(7).Should().Equal(
            "wait-read map-held 901 none gone",
            "mark away",
            "expect-read growth-session 901 0",
            "wait-read map-held 901 0 back",
            "expect-read map-held 901 0",
            "expect-read growth-session 901 0",
            "expect-read caravan-of 901 none");
        // The watcher of the return is set after the child left, since the child reads the map id before it goes.
        b.IndexOf("wait-read map-held 901 0 back").Should().BeGreaterThan(b.IndexOf("mark away"));
        b.Should().NotContain(t => t.StartsWith("form-") || t.StartsWith("caravan-enter") || t.StartsWith("transfer-count"));
        p.PlanB.Steps.Should().NotContain(s => s.Verb == "devaction");
    }

    [Test]
    public void BioOneReturn_ReadsTheReturnAtAKnownTimer_BeforeTheStepsThatWaitForTheSignal()
    {
        var p = Build("dlc-bio1-return");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var steps = plan.Steps.ToList();
            var fallback = steps.FindIndex(s => s.Verb == "expect-read" && s.Args[0] == "map-held" && s.Args[2] == "0");
            fallback.Should().BeGreaterThan(-1, plan.Role);
            steps[fallback].Condition.Should()
                .Be(new PlanCondition(ConditionKind.TimerAtLeast, Start + DlcScenarios.BioReturnBackBy), plan.Role);
            steps.Take(fallback).Should().NotContain(s => s.Condition.Kind == ConditionKind.Event && s.Condition.Name == "back", plan.Role);
        }
        DlcScenarios.BioReturnBackBy.Should().BeLessThan(Scenarios.DefaultTicks("dlc-bio1-return") - 120);
    }

    [Test]
    public void BioOneReturn_NeedsDebugMode_AndKeepsTheCountingEndCheck()
    {
        Scenarios.NeedsDebugMode("dlc-bio1-return").Should().BeTrue();
        Build("dlc-bio1-return").Settings.DebugMode.Should().BeTrue();
        foreach (var plan in ProcessPlans(Build("dlc-bio1-return")))
            plan.Steps.Last(s => s.Verb == "expect-no-error").Args.Should().BeEmpty(plan.Role);
        // A8 of rig round 1: caravan-enter builds float menu options, which a batch A cannot, so the row is windowed-only.
        DlcScenarios.ModeRefusal("dlc-bio1-return", LaunchMode.Batch, LaunchMode.Batch).Should().Contain("--windowed");
        DlcScenarios.ModeRefusal("dlc-bio1-return", LaunchMode.Windowed, LaunchMode.Batch).Should().BeNull();
    }

    [Test]
    public void BioOneReturn_FactsAreTheBio1Facts()
    {
        DlcScenarios.Required["dlc-bio1-return"].Should().Equal(DlcScenarios.Required["dlc-bio1"]);
        DlcScenarios.SeedOf("dlc-bio1-return").Should().Be("dlc-two-colony");
        DlcScenarios.MissingFact("dlc-bio1-return", new SeedFacts(
            FactValues().Where(kv => kv.Key != "child").ToDictionary(kv => kv.Key, kv => kv.Value))).Should().Be("child");
        Scenarios.DefaultTicks("dlc-bio1-return").Should().Be(DlcScenarios.ActAt + 9000);
    }

    // ---- v0.1.2, Task 9: R-TRADE ----

    [Test]
    public void TradeRow_PlanAWritesTheFlagThenTradesThenCancels()
    {
        var p = Build("dlc-trade");
        var a = Texts(p.PlanA);

        a.SkipWhile(t => t != "devaction doincident TraderCaravanArrival").Take(12).Should().Equal(
            "devaction doincident TraderCaravanArrival",
            "wait-read traders 0 1 arrived",
            "bind-trader trader 0",
            "bind-thing colonist Human 0 oldest",
            "set-has-quest $trader 1",
            "expect-read has-quest $trader 1",
            "order-job $colonist TradeWithPawn $trader",
            "expect-read trade-sessions - 1",
            "trade-cancel",
            "wait-read trade-sessions - 0 cancelled",
            "expect-read has-quest $trader 0",
            "expect-read trade-sessions - 0");
        var steps = p.PlanA.Steps.ToList();
        steps[a.IndexOf("trade-cancel")].Condition.Should()
            .Be(new PlanCondition(ConditionKind.TimerAtLeast, Start + DlcScenarios.TradeCancelAt));
        steps[a.IndexOf("bind-trader trader 0")].Condition.Should().Be(new PlanCondition(ConditionKind.Event, 0, "arrived"));
    }

    [Test]
    public void TradeRow_PlanBWritesTheFlagToo_AndReadsItCleared()
    {
        var p = Build("dlc-trade");
        var b = Texts(p.PlanB);

        b.SkipWhile(t => t != "wait-read traders 0 1 arrived").Take(7).Should().Equal(
            "wait-read traders 0 1 arrived",
            "bind-trader trader 0",
            "set-has-quest $trader 1",
            "expect-read trade-sessions - 1",
            "wait-read trade-sessions - 0 cancelled",
            "expect-read has-quest $trader 0",
            "expect-read trade-sessions - 0");
        var neverOnB = new[] { "order-job", "trade-cancel", "devaction", "bind-thing" };
        p.PlanB.Steps.Select(s => s.Verb).Should().NotContain(neverOnB);
        // The cancelled watcher starts after the open check: set while the list is empty it would match at once.
        b.IndexOf("wait-read trade-sessions - 0 cancelled").Should().BeGreaterThan(b.IndexOf("expect-read trade-sessions - 1"));
    }

    // The write is simulation state outside the command stream: both roles make it on the arrival signal, before the
    // trade starts, and no step of either plan writes it anywhere else. The row takes no checkpoint (the builder refuses
    // --checkpoints) and no savehash step, so no hash is taken between the two writes.
    [Test]
    public void TradeRow_TheOnlyWritesSitAfterTheArrivalSignal_AndBeforeTheJobOrder_AndNoHashIsTaken()
    {
        var p = Build("dlc-trade");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var steps = plan.Steps.ToList();
            var writes = steps.Select((s, i) => (s, i)).Where(x => x.s.Verb == "set-has-quest").ToList();
            writes.Should().ContainSingle(plan.Role);
            writes.Single().s.Args.Should().Equal("$trader", "1");
            var arrived = steps.FindIndex(s => s.Verb == "wait-read" && s.Args[0] == "traders");
            var bind = steps.FindIndex(s => s.Verb == "bind-trader");
            var order = steps.FindIndex(s => s.Verb == "order-job");
            writes.Single().i.Should().BeGreaterThan(arrived).And.BeGreaterThan(bind, plan.Role);
            if (order >= 0)
                writes.Single().i.Should().BeLessThan(order, plan.Role);
            steps.Take(writes.Single().i).Should().NotContain(s => s.Verb == "trade-cancel", plan.Role);
            steps.Should().NotContain(s => s.Verb == "savehash" || s.Verb == "roundtrip" || s.Verb == "reload", plan.Role);
        }
        p.CheckpointTicks.Should().BeNullOrEmpty();
        p.Actions.Should().BeEmpty("a join point would save the game between the writes");
    }

    [Test]
    public void TradeRow_BothRolesEndWithTheUnknownErrorCheck()
    {
        foreach (var plan in ProcessPlans(Build("dlc-trade")))
            plan.Steps.Last(s => s.Verb == "expect-no-error").Args.Should().Equal(["unknown"], plan.Role);
    }

    // A trade that never opens ends the row with a failed check at a known timer: the steps before the open check are
    // timer steps, none waits for a signal that a missing trade would never raise (steps run in order).
    [Test]
    public void TradeRow_ChecksTheTradeIsOpenAtAKnownTimer_BeforeTheCancel_AndNoSignalWaitStandsBetween()
    {
        var p = Build("dlc-trade");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var steps = plan.Steps.ToList();
            var open = steps.FindIndex(s => s.Verb == "expect-read" && s.Args[0] == "trade-sessions" && s.Args[2] == "1");
            open.Should().BeGreaterThan(-1, plan.Role);
            steps[open].Condition.Should()
                .Be(new PlanCondition(ConditionKind.TimerAtLeast, Start + DlcScenarios.TradeOpenCheck), plan.Role);
            var written = steps.FindIndex(s => s.Verb == "set-has-quest");
            steps.Skip(written + 1).Take(open - written - 1).Should()
                .NotContain(s => s.Condition.Kind == ConditionKind.Event, plan.Role);
            var read = steps.FindIndex(s => s.Verb == "expect-read" && s.Args[0] == "has-quest" && s.Args[2] == "0");
            steps[read].Condition.Should()
                .Be(new PlanCondition(ConditionKind.TimerAtLeast, Start + DlcScenarios.TradeCheckBy), plan.Role);
            steps.Skip(open).Take(read - open).Should().NotContain(s => s.Condition.Kind == ConditionKind.Event, plan.Role);
        }
        DlcScenarios.TradeOpenCheck.Should().BeLessThan(DlcScenarios.TradeCancelAt);
        DlcScenarios.TradeCheckBy.Should().BeLessThan(Scenarios.DefaultTicks("dlc-trade") - 120);
    }

    [Test]
    public void TradeRow_NeedsDebugMode_AndTheBaseFacts()
    {
        Scenarios.NeedsDebugMode("dlc-trade").Should().BeTrue();
        Build("dlc-trade").Settings.DebugMode.Should().BeTrue();
        DlcScenarios.Required["dlc-trade"].Should().Equal("aFaction", "bFaction", "aMap", "bMap");
        DlcScenarios.SeedOf("dlc-trade").Should().Be("dlc-two-colony");
        Scenarios.DefaultTicks("dlc-trade").Should().Be(DlcScenarios.ActAt + 9000);
        DlcScenarios.ModeRefusal("dlc-trade", LaunchMode.Batch, LaunchMode.Batch).Should().BeNull();
    }

    // ---- v0.1.2, Task 10: BABY (D1) ----

    [Test]
    public void BabyRow_ReadsPlaceholderThenNamed_AndChecksTheNameEarlyAndNearTheDeadline()
    {
        var p = Build("dlc-baby");
        var a = Texts(p.PlanA);

        a.SkipWhile(t => t != "bind-thing mother Human 0 oldest").Should().Equal(
            "bind-thing mother Human 0 oldest",
            "devaction givebirth pawn $mother",
            "wait-read newborns 0 1 born",
            "expect-read newborns 0 1",
            "bind-newborn baby 0",
            "expect-read name-state $baby placeholder",
            "pawn-read $baby",
            "expect-read naming-near $baby far",
            "expect-read name-state $baby placeholder",
            "wait-read naming-near $baby cleared named",
            "wait-read naming-near $baby near near",
            "expect-read name-state $baby placeholder",
            "expect-read name-state $baby named",
            "pawn-read $baby",
            "expect-no-error unknown",
            "mark end",
            "quit");
        var b = Texts(p.PlanB);
        b.SkipWhile(t => t != "wait-read newborns 0 1 born").Take(5).Should().Equal(
            "wait-read newborns 0 1 born",
            "expect-read newborns 0 1",
            "bind-newborn baby 0",
            "expect-read name-state $baby placeholder",
            "pawn-read $baby");
        b.Should().ContainInOrder("expect-read naming-near $baby far", "wait-read naming-near $baby near near",
            "expect-read name-state $baby named");
        // The early read sits at a timer that cannot reach the deadline (12 ticks a timer at most), the named read past
        // it with room for the 250 ticks of the rare tick, and the near read is an event step of the read key.
        (DlcScenarios.BabyEarlyRead - DlcScenarios.ActAt).Should().BeLessThan(
            (DlcScenarios.BabyDeadlineTicks - DlcChecks.NamingNearTicks) / 12);
        DlcScenarios.BabyNamedRead.Should().BeGreaterThan(DlcScenarios.ActAt + DlcScenarios.BabyDeadlineTicks + 250);
        DlcScenarios.BabyNamedNameTick.Should().BeLessThan(Scenarios.DefaultTicks("dlc-baby") - 120);
    }

    // Both roles bind the one pawn that awaits a name, by the key newborns, on a signal: no timer pins the bind and
    // no thing def decides it.
    [Test]
    public void BabyRow_BothRolesBindTheNewbornOnASignal_NotOnATimer()
    {
        var p = Build("dlc-baby");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var steps = plan.Steps.ToList();
            steps.Should().NotContain(s => s.Verb == "bind-thing" && s.Args[0] == "baby", plan.Role);
            var bind = steps.Single(s => s.Verb == "bind-newborn");
            bind.Condition.Should().Be(new PlanCondition(ConditionKind.Event, 0, "born"), plan.Role);
            bind.Args.Should().Equal("baby", "0");
            steps.Should().ContainSingle(s => s.Verb == "wait-read" && s.Args[0] == "newborns" && s.Args[3] == "born", plan.Role);
        }
    }

    // The row never answers the letter and never sets a name or a deadline: the product's own tick has to do the naming,
    // and the only write either plan makes is the debug tool that generates the newborn, on A.
    [Test]
    public void BabyRow_NobodyAnswersTheLetter_AndNothingSetsANameOrADeadline()
    {
        var p = Build("dlc-baby");
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            plan.Steps.Select(s => s.Verb).Should().NotContain(
                new[] { "dialog-option", "gizmo-click", "set-has-quest", "order-job" }, plan.Role);
            plan.Steps.Where(s => s.Verb == "devaction").Should().OnlyContain(s => s.Args[0] == "givebirth", plan.Role);
        }
        p.PlanB.Steps.Should().NotContain(s => s.Verb == "devaction");
        p.PlanA.Steps.Where(s => s.Verb == "devaction").Should().ContainSingle();
    }

    [Test]
    public void BabyRow_BothRolesReadTheNameAtTheSameTimers()
    {
        var p = Build("dlc-baby");
        var a = p.PlanA.Steps.Where(s => s.Verb == "pawn-read").Select(s => s.Condition).ToList();
        var b = p.PlanB.Steps.Where(s => s.Verb == "pawn-read").Select(s => s.Condition).ToList();

        a.Should().HaveCount(2);
        b.Should().Equal(a);
        a.Should().OnlyContain(c => c.Kind == ConditionKind.TickEquals);
        a[0].Number.Should().Be(Start + DlcScenarios.BabyBornNameTick);
        a[1].Number.Should().Be(Start + DlcScenarios.BabyNamedNameTick);
        a[1].Number.Should().BeGreaterThan(a[0].Number);
    }

    [Test]
    public void BabyRow_EndsWithTheUnknownErrorCheck_NeedsDebugMode_AndTheBaseFacts()
    {
        foreach (var plan in ProcessPlans(Build("dlc-baby")))
            plan.Steps.Last(s => s.Verb == "expect-no-error").Args.Should().Equal(["unknown"], plan.Role);
        Scenarios.NeedsDebugMode("dlc-baby").Should().BeTrue();
        DlcScenarios.Required["dlc-baby"].Should().Equal("aFaction", "bFaction", "aMap", "bMap");
        DlcScenarios.SeedOf("dlc-baby").Should().Be("dlc-two-colony");
        Scenarios.DefaultTicks("dlc-baby").Should().Be(DlcScenarios.ActAt + 66000);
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

    // Rig round 1 (A4): `run dlc-quest1 --seed dlc-two-colony` was refused after 1 s, because dlc-quest1 runs on dlc-day6 and
    // the row's command named the seed of the other DLC rows. Without --seed a DLC row now takes its own seed.
    [Test]
    public void DefaultSeed_IsTheSeedTheRowRunsOn()
    {
        DlcScenarios.DefaultSeed("dlc-quest1").Should().Be("dlc-day6");
        DlcScenarios.DefaultSeed("dlc-ri2").Should().Be("dlc-two-colony-ri2");
        DlcScenarios.DefaultSeed("dlc-bio1").Should().Be("dlc-two-colony");
        DlcScenarios.DefaultSeed(DlcScenarios.Save1).Should().BeNull();
        DlcScenarios.DefaultSeed("pair-run").Should().BeNull();
    }

    [Test]
    public void TheSeedRefusal_SaysHowToFixTheCommand()
    {
        var seed = SeedNamed("dlc-two-colony");
        DlcScenarios.Refusal("dlc-quest1", seed).Should().Contain("runs on the seed dlc-day6, not dlc-two-colony")
            .And.Contain("leave out --seed");
    }

    [Test]
    public void TheRunCommand_TakesTheRowsOwnSeed_WhenNoSeedIsGiven()
    {
        var text = File.ReadAllText(Path.Combine(DriverRulesTest.FindRepositoryRoot(), "Source", "Harness", "RunCommand.cs"));
        text.Should().Contain("args.Option(\"seed\") ?? DlcScenarios.DefaultSeed(scenario) ?? DlcRowsScenarios.SeedOf(scenario) ?? " +
                              "MapGenDialsScenarios.SeedOf(scenario) ?? \"plain\"");
    }

    // Rig round 1 (A8): caravan-enter builds float menu options, which a batch instance cannot (the GUI text throws), so
    // the row refuses a batch A the way dlc-ano4 does.
    [Test]
    public void ModeRefusal_TheBioReturnRowNeedsAWindowedA()
    {
        DlcScenarios.ModeRefusal("dlc-bio1-return", LaunchMode.Batch, LaunchMode.Batch).Should().Contain("--windowed")
            .And.Contain("OnGUI");
        DlcScenarios.ModeRefusal("dlc-bio1-return", LaunchMode.Windowed, LaunchMode.Batch).Should().BeNull();
        DlcScenarios.ModeRefusal("dlc-bio1-return", LaunchMode.Windowed, LaunchMode.Windowed).Should().BeNull();
        DlcScenarios.ModeRefusal("dlc-bio1", LaunchMode.Batch, LaunchMode.Batch).Should().BeNull();
    }

    // Rig round 1 (A15): the baby died between its naming and the read 1,200 timers after the deadline. The named read now
    // comes 300 timers after it: still past the deadline at any speed (a map plays at least one tick a timer) with room for
    // the rare tick's 250 ticks, and nearer to the naming.
    [Test]
    public void TheBabyNamedRead_ComesRightAfterTheNamingTime()
    {
        var after = DlcScenarios.BabyNamedRead - (DlcScenarios.ActAt + DlcScenarios.BabyDeadlineTicks);
        // 250 ticks of rare tick plus the birth's latency fit with room to spare, and the read is still far nearer the naming
        // than the old 1,200.
        after.Should().BeGreaterThanOrEqualTo(500).And.BeLessThanOrEqualTo(600);
        (DlcScenarios.BabyNamedNameTick - DlcScenarios.BabyNamedRead).Should().BeLessThanOrEqualTo(300);
    }
}


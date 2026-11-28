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
        DlcScenarios.Names.Should().HaveCount(27).And.OnlyHaveUniqueItems();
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

    // R-MONO3: A sets level Waking, fires the pit gate and begins its collapse (PitGate.BeginCollapsing, synced and
    // debug only). The collapse lasts 25,000 to 27,500 ticks and stage 2 holds the last 3,600, so the row runs past
    // the latest collapse tick. A and B stay on their own maps.
    [Test]
    public void MonoThree_CollapsesTheGateWhileAViewsIt()
    {
        var p = Build("dlc-mono3");
        var a = Texts(p.PlanA);
        a.Should().ContainInOrder("devaction setanomalylevel... Waking", "devaction doincident PitGate",
            "wait-read thing-count 0:PitGate 1 emerged", "bind-thing pitgate PitGate 0 newest", "pit-collapse $pitgate");
        p.PlanB.Steps.Should().NotContain(s => s.Verb == "pit-collapse");
        // The gate emerges 5,000 to 20,000 ticks after the incident: each role watches for it and binds it at a
        // deadline 600 timers after the latest emergence. The bind is a timer step, so a gate that never emerges fails
        // the bind at that timer; no step waits for the watcher's signal, which would block until the slow limit.
        DlcScenarios.PitBindAt.Should().Be(DlcScenarios.ActAt + 300 + DlcScenarios.PitEmergeMaxTicks + 600);
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var texts = Texts(plan);
            var wait = texts.IndexOf("wait-read thing-count 0:PitGate 1 emerged");
            wait.Should().BeGreaterThan(texts.IndexOf("mark start"), plan.Role);
            texts[wait + 1].Should().Be("bind-thing pitgate PitGate 0 newest", plan.Role);
            plan.Steps[wait + 1].Condition.Should().Be(
                new PlanCondition(ConditionKind.TimerAtLeast, Start + DlcScenarios.PitBindAt), plan.Role);
            plan.Steps.Should().NotContain(s => s.Condition.Kind == ConditionKind.Event && s.Condition.Name == "emerged",
                plan.Role);
            texts.IndexOf("wait-read pit-stage $pitgate 2 stage2").Should().BeGreaterThan(wait + 1, plan.Role);
        }
        // The pass read of both roles: wait for stage 2, then read 2 again 300 timers later.
        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var texts = Texts(plan);
            var wait = texts.IndexOf("wait-read pit-stage $pitgate 2 stage2");
            wait.Should().BeGreaterThan(-1, plan.Role);
            // wait-read does not block: the next step waits for its signal, and the read comes 300 timers after that.
            texts[wait + 1].Should().Be("mark stage2");
            plan.Steps[wait + 1].Condition.Should().Be(new PlanCondition(ConditionKind.Event, 0, "stage2"));
            texts[wait + 2].Should().Be("expect-read pit-stage $pitgate 2");
            plan.Steps[wait + 2].Condition.Should().Be(new PlanCondition(ConditionKind.TimerAfter, 300));
        }
        foreach (var plan in new[] { p.PlanA, p.PlanB })
            plan.Steps.Where(s => s.Verb == "view-map").Select(s => s.Args[0]).Should()
                .OnlyContain(m => m == (plan.Role == "a" ? "0" : "1"));
        // The bind deadline, and with it the send, stays inside PitCollapseBeginBy past the latest emergence.
        (DlcScenarios.PitBindAt - DlcScenarios.ActAt - DlcScenarios.PitEmergeMaxTicks).Should()
            .BeLessThan(DlcScenarios.PitCollapseBeginBy);
        Scenarios.DefaultTicks("dlc-mono3").Should().BeGreaterThan(DlcScenarios.ActAt + DlcScenarios.PitCollapseBeginBy +
            DlcScenarios.PitEmergeMaxTicks + DlcScenarios.PitCollapseMaxTicks);
    }

    // The v0.1.1 rig run: every hold row try failed A's end check on the known batch Verse.Text line of the join point
    // reload. The hold rows' end checks leave out the known errors (`expect-no-error unknown`), on A and on B's return
    // plan; every other row keeps the plain check.
    [Test]
    public void HoldRows_EndChecksLeaveOutTheKnownErrors()
    {
        foreach (var name in Rows)
        {
            var p = Build(name);
            var hold = name is "dlc-hold2" or "dlc-hold3";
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
                unknown.Should().HaveCount(hold ? 1 : 0, $"{name} {plan.Role}");
                if (!plan.Steps.Any(s => s.Verb == "expect-no-error"))
                    continue;
                var end = plan.Steps.Last(s => s.Verb == "expect-no-error");
                end.Args.Should().Equal(hold ? new[] { "unknown" } : Array.Empty<string>(), $"{name} {plan.Role}");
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

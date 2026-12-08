using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Recordings;

namespace Tests.Harness;

/// <summary>
/// The presence rows R-PRES2 `presence-rejoin` and R-PRES3 `presence-restart` pass or fail on the restore of the view. The restore and
/// the sampler of the view memory run only when the client draws (ViewRecallClient.Tick, on a Repaint), and a batch client never draws,
/// so a batch B never restores anything and a row judged by digests alone passes on a product with the presence memory deleted. These
/// tests pin the verdict rule (a `view` event with restored=map after each return of B), the refusal of a batch B, the view B takes
/// before it leaves, and the docs.
/// </summary>
[TestFixture]
public class PresenceViewRowsTest
{
    private static readonly SeedInfo Mf = new("mf", true, true, 11, [0, 1]);

    private static ScenarioPlan Build(string name) =>
        Scenarios.Build(new ScenarioOptions(name, Mf, Path.GetTempPath(), Ticks: 18000));

    private static string Line(PlanStep s) => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}".TrimEnd();

    // ---- the verdict rule ----

    private static HarnessEvent E(string name, params (string, string)[] fields) => HarnessEvent.Create(DateTime.UtcNow, name, fields);

    private static HarnessEvent Step(string verb) => E("step", ("n", "1"), ("verb", verb), ("ok", "true"));

    private static HarnessEvent View(string restored, string reason = "") =>
        E("view", ("restored", restored), ("mapId", "0"), ("reason", reason));

    [Test]
    public void TheRejoinRow_NeedsAViewRestoredAfterTheRejoinAndAfterTheRestart()
    {
        var b = new List<HarnessEvent>
        {
            E("boot"), E("playing"), View("none", "nofile"), Step("rejoin"), E("playing"), View("map"), Step("quit"),
            E("boot"), E("playing"), View("map"),
        };

        var r = ViewRestoreCheck.Check(b, 2);

        r.Violations.Should().BeEmpty();
        r.Returns.Should().Be(2);
        r.Restored.Should().Be(2);
    }

    [Test]
    public void TheRestartRow_NeedsAViewRestoredAfterTheReconnect()
    {
        ViewRestoreCheck.Check([E("boot"), E("playing"), Step("connect"), E("playing"), View("map")], 1).Violations.Should().BeEmpty();
    }

    [Test]
    public void ABatchClient_WritesNoViewEvent_AndTheRowFails()
    {
        // The batch client never draws: ViewRecallClient.Tick does not run, Restores stays 0 and the watcher stays silent.
        var b = new List<HarnessEvent> { E("boot"), E("playing"), Step("rejoin"), E("playing"), Step("quit"), E("boot"), E("playing") };

        var r = ViewRestoreCheck.Check(b, 2);

        r.Violations.Should().HaveCount(2);
        r.Violations[0].Should().Contain("no view event after B's return 1").And.Contain("batch client never draws");
        r.Violations[1].Should().Contain("return 2");
        r.Restored.Should().Be(0);
    }

    // ---- presence-late: the join-time restore reads NotMine, the retry after join-faction restores the map ----

    [Test]
    public void TheLateRow_PassesWhenTheFirstViewIsNotMine_AndTheRetryRestoredTheMap()
    {
        var b = new List<HarnessEvent> { E("boot"), E("playing"), Step("connect"), View("none", "NotMine"), View("map") };

        var r = ViewRestoreCheck.Check(b, 1, late: true);

        r.Violations.Should().BeEmpty();
        r.Unreached.Should().BeNull();
        r.Restored.Should().Be(1);
    }

    [Test]
    public void TheLateRow_FailsWhenOnlyNotMineCame_TheRetryNeverRan()
    {
        var b = new List<HarnessEvent> { E("boot"), E("playing"), Step("connect"), View("none", "NotMine") };

        var r = ViewRestoreCheck.Check(b, 1, late: true);

        r.Violations.Should().ContainSingle().Which.Should().Contain("NotMine").And.Contain("retry");
        r.Restored.Should().Be(0);
    }

    [Test]
    public void TheLateRow_IsInconclusiveWhenTheFirstViewIsAlreadyTheMap_TheRetryWasNotExercised()
    {
        var b = new List<HarnessEvent> { E("boot"), E("playing"), Step("connect"), View("map") };

        var r = ViewRestoreCheck.Check(b, 1, late: true);

        r.Violations.Should().BeEmpty();
        r.Unreached.Should().NotBeNull().And.Contain("join-faction");
    }

    [Test]
    public void TheLateRow_FailsOnAFirstViewThatIsNotNotMine_AndOnNoViewAtAll()
    {
        ViewRestoreCheck.Check([E("boot"), E("playing"), Step("connect"), View("none", "nofile"), View("map")], 1, late: true)
            .Violations.Should().ContainSingle().Which.Should().Contain("nofile");
        ViewRestoreCheck.Check([E("boot"), E("playing"), Step("connect")], 1, late: true)
            .Violations.Should().ContainSingle().Which.Should().Contain("no view event");
    }

    [Test]
    public void OnlyThePresenceLateRow_IsLate()
    {
        PresenceRows.IsLate("presence-late").Should().BeTrue();
        foreach (var row in new[] { "presence-rejoin", "presence-restart", "presence" })
            PresenceRows.IsLate(row).Should().BeFalse();
        var rig = File.ReadAllText(Path.Combine(DriverRulesTest.FindRepositoryRoot(), "Source", "Harness", "Rig.cs"));
        rig.Should().Contain("ViewRestoreCheck.Check(bInstance.Events, plan.ViewRestores, PresenceRows.IsLate(plan.Name))");
    }

    [Test]
    public void TheOtherRows_StillJudgeTheFirstViewEvent()
    {
        var b = new List<HarnessEvent> { E("boot"), E("playing"), Step("connect"), View("none", "NotMine"), View("map") };

        ViewRestoreCheck.Check(b, 1).Violations.Should().ContainSingle().Which.Should().Contain("NotMine");
    }

    [TestCase("none", "nofile")]
    [TestCase("none", "escape")]
    [TestCase("world", "")]
    public void AViewEventThatIsNotMap_FailsTheRow_AndNamesTheReason(string restored, string reason)
    {
        var b = new List<HarnessEvent> { E("boot"), E("playing"), Step("connect"), E("playing"), View(restored, reason) };

        var r = ViewRestoreCheck.Check(b, 1);

        r.Violations.Should().ContainSingle().Which.Should().Contain($"restored={restored}").And.Contain("expected restored=map");
    }

    [Test]
    public void OnlyTheFirstViewEventAfterAReturnCounts_AndAViewBeforeTheReturnDoesNot()
    {
        // The first join's view event (no memory file yet: restored=none, nofile) is no return. After the return the first event decides.
        var b = new List<HarnessEvent> { E("boot"), View("none", "nofile"), Step("connect"), View("map"), View("none", "Gone") };

        ViewRestoreCheck.Check(b, 1).Violations.Should().BeEmpty();
        ViewRestoreCheck.Check([E("boot"), View("map"), Step("connect"), E("playing")], 1).Violations.Should().ContainSingle()
            .Which.Should().Contain("no view event after B's return 1");
    }

    [Test]
    public void ARunThatMadeFewerReturnsThanTheRowExpects_IsUnreached_NotAViolation()
    {
        var r = ViewRestoreCheck.Check([E("boot"), E("playing"), Step("rejoin"), E("playing"), View("map")], 2);

        r.Violations.Should().BeEmpty("what the run did reach was restored");
        r.Unreached.Should().Contain("made 1 returns").And.Contain("expects 2");
    }

    [Test]
    public void TheVerdict_APlanThatDidNotReachTheReturns_IsInconclusive_AndAFailedRestoreStillFails()
    {
        var unreached = new ViewRestoreResult([], 1, 1, "B made 1 returns, the row expects 2: the plan did not reach them");

        var v = Verdict.Decide(With(unreached), Known);

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("view-unreached");
        v.ExitCode.Should().Be(2);
        v.Detail.Should().Contain("expects 2");
        Verdict.Decide(With(unreached with { Violations = ["the view event after B's return 1 (rejoin) reads restored=none"] }), Known)
            .Reason.Should().Be("view");
    }

    [Test]
    public void AFailedStep_IsNoReturn()
    {
        var failed = E("step", ("n", "1"), ("verb", "rejoin"), ("ok", "false"));

        ViewRestoreCheck.Check([E("boot"), failed], 1).Unreached.Should().Contain("made 0 returns");
    }

    private static RunFacts With(ViewRestoreResult? view, params string[] bEvents)
    {
        var run = CleanPairRun();
        return run with
        {
            ViewRestore = view,
            Instances = run.Instances.Select(i => i.Role == "b" ? Instance("b", i.Mode, CleanEvents(bEvents)) : i).ToList(),
        };
    }

    [Test]
    public void TheVerdict_AMissingRestore_FailsWithTheReasonView_AndAGoodOneDoesNotChangeAPass()
    {
        Verdict.Decide(With(new ViewRestoreResult([], 2, 2)), Known).Result.Should().Be("pass");

        var v = Verdict.Decide(With(new ViewRestoreResult(["no view event after B's return 1 (rejoin)"], 2, 0)), Known);

        v.Result.Should().Be("fail");
        v.Reason.Should().Be("view");
        v.ExitCode.Should().Be(5);
        v.Detail.Should().Contain("no view event after B's return 1");
    }

    [Test]
    public void TheVerdict_ARunThatWasNotCompleted_StaysInconclusive_NotAViewFailure()
    {
        var facts = With(new ViewRestoreResult(["no view event after B's return 1 (rejoin)"], 2, 0)) with { End = RigEnd.Paused };

        Verdict.Decide(facts, Known).Result.Should().Be("inconclusive");
    }

    // ---- the rows ask for the rule, B takes a view worth restoring ----

    [TestCase("presence-rejoin", 2)]
    [TestCase("presence-restart", 1)]
    [TestCase("presence-late", 1)]
    [TestCase("presence", 0)]
    public void ThePlans_AskForTheNumberOfReturnsTheyMake(string row, int returns)
    {
        Build(row).ViewRestores.Should().Be(returns);
        PresenceRows.Returns(row).Should().Be(returns);
    }

    [TestCase("presence-rejoin")]
    [TestCase("presence-restart")]
    [TestCase("presence-late")]
    public void BTakesAViewWorthRestoring_BeforeItLeaves_AAndThePresenceRowDoNot(string row)
    {
        var b = Build(row).PlanB.Steps.Select(Line).ToList();

        var bind = b.FindIndex(l => l.Contains("bind-thing viewer Human 0 oldest"));
        var view = b.FindIndex(l => l.Contains("view-map 0 40,40"));
        var select = b.FindIndex(l => l.EndsWith("select-thing $viewer"));
        var leave = b.FindIndex(l => l.EndsWith(" rejoin") || l.Contains("mark restart"));
        new[] { bind, view, select, leave }.Should().BeInAscendingOrder().And.NotContain(-1);
        Build(row).PlanA.Steps.Select(Line).Should().NotContain(l => l.Contains("select-thing"));
        Build("presence").PlanB.Steps.Select(Line).Should().NotContain(l => l.Contains("select-thing"));
    }

    [Test]
    public void TheViewStepsRunWellBeforeTheLeave_ThatTheClientsSamplerNeedsNoMoreThanTheCapture()
    {
        // The leave captures the view (ReadView at Capture), so the steps only have to come before it, with the map loaded.
        PresenceRows.ViewAt.Should().BeGreaterThan(1500, "B is playing and its map is loaded");
        PresenceRows.ViewAt.Should().BeLessThan(18000 / 3 - 1000, "the first return is at a third of the run");
    }

    // ---- the verb that selects a colonist ----

    [Test]
    public void TheSelectVerb_IsWiredInTheFivePlaces_AndAppendedAtTheEnd()
    {
        PlanVerbs.ArgCounts["select-thing"].Should().Be((1, 1));
        PlanVerbs.ArgCounts.Keys.SkipWhile(k => k != "precondition").Skip(1).First().Should().Be("select-thing"); // the colony rows' verbs follow it
        DlcChecks.CheckDrive("select-thing", ["$viewer"]).Should().BeNull();
        DlcChecks.CheckDrive("select-thing", ["12"]).Should().BeNull();
        DlcChecks.CheckDrive("select-thing", ["x"]).Should().Be("select-thing: the thing must be a thing id or a $name, got 'x'");
        DlcChecks.CheckDrive("select-thing", []).Should().Be("select-thing takes 1 arguments, got 0");
        var plan = () => PlanParser.Parse("role = a\nevents = X:\\harness-root\\runs\\r\\a\\harness\\events.log\nwhen playing do select-thing $viewer\n");
        plan.Should().NotThrow();
        var bad = () => PlanParser.Parse("role = a\nevents = X:\\harness-root\\runs\\r\\a\\harness\\events.log\nwhen playing do select-thing\n");
        bad.Should().Throw<PlanException>();
        var root = DriverRulesTest.FindRepositoryRoot();
        File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "Verbs.cs")).Should().Contain("[\"select-thing\"] = runner => new SelectThingVerb(runner)");
        var driver = File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "DevActionVerbs.cs"));
        driver.Should().Contain("class SelectThingVerb").And.Contain("Find.Selector.Select(");
        File.ReadAllText(Path.Combine(root, "docs", "harness.md")).Should().Contain("| `select-thing thingId` |");
        File.ReadAllText(Path.Combine(root, "Source", "Tests", "Harness", "PlanParserTest.cs")).Should().Contain("\"precondition\", \"select-thing\"");
    }

    // ---- a batch B is refused ----

    [Test]
    public void ABatchB_IsRefused_WithTheOptionToUse()
    {
        foreach (var row in new[] { "presence-rejoin", "presence-restart" })
        {
            var text = PresenceRows.ModeRefusal(row, LaunchMode.Batch, LaunchMode.Batch);
            text.Should().NotBeNull();
            text.Should().Contain($"{row} needs a windowed B").And.Contain("--windowed").And.Contain("--mixed")
                .And.Contain("never draws");
            // --mixed is A windowed and B batch: it does not give B a window.
            PresenceRows.ModeRefusal(row, LaunchMode.Windowed, LaunchMode.Batch).Should().NotBeNull("--mixed makes only A windowed");
            PresenceRows.ModeRefusal(row, LaunchMode.Windowed, LaunchMode.Windowed).Should().BeNull();
        }

        PresenceRows.ModeRefusal("presence", LaunchMode.Batch, LaunchMode.Batch).Should().BeNull("R-PRES1 reads no restore");
        PresenceRows.ModeRefusal("pair-run", LaunchMode.Batch, LaunchMode.Batch).Should().BeNull();
    }

    [Test]
    public void TheRunCommand_RefusesAPresenceRowWithABatchB_BeforeAnyProcessStarts()
    {
        var root = Path.Combine(Path.GetTempPath(), "mp-presence-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            foreach (var flags in new[] { Array.Empty<string>(), ["--mixed"] })
            {
                var output = new StringWriter();
                var code = RunCommand.Execute(HarnessArgs.Parse(new[] { "run", "presence-rejoin", "--seed", "mf" }.Concat(flags)
                    .Concat(["--root", root]).ToArray()), output);
                code.Should().Be(3);
                output.ToString().Should().Contain("presence-rejoin needs a windowed B").And.Contain("--windowed");
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // ---- the member of the host faction (rig round 7: B's join-faction was refused on a memory-on server) ----

    [Test]
    public void TheMemoryOnRows_PutAIntoTheHostFactionByTheConsole_BeforeBJoins()
    {
        foreach (var row in new[] { "presence-rejoin", "presence-restart" })
        {
            var plan = Build(row);
            plan.Settings.ExtraToml.Should().Contain("Remember", row);
            var add = plan.Actions.OfType<ConsoleAt>().Where(c => c.Command.StartsWith("faction add", StringComparison.Ordinal)).ToList();
            add.Should().ContainSingle(row);
            add[0].Command.Should().Be("faction add HarnessA " + Mf.HostFactionId, row);
            add[0].Tick.Should().Be(0, row + ": before B's first step, which is the join-faction");
            Line(plan.PlanB.Steps.First(s => s.Verb == "join-faction")).Should().Contain(Mf.HostFactionId.ToString(), row);
        }
    }

    [Test]
    public void ThePresenceLateRow_MemoryOff_NeedsNoFactionAdd()
    {
        Build("presence-late").Actions.OfType<ConsoleAt>().Should().NotContain(c => c.Command.StartsWith("faction add", StringComparison.Ordinal));
    }

    // ---- the docs ----

    [Test]
    public void TheDocs_SayWhyAIsAddedToTheHostFaction_OnTheMemoryOnRows()
    {
        var docs = File.ReadAllText(Path.Combine(DriverRulesTest.FindRepositoryRoot(), "docs", "harness.md")).Replace("\r\n", "\n");
        var start = docs.IndexOf("## Presence rows", StringComparison.Ordinal);
        var section = docs.Substring(start, docs.IndexOf("## Rows added on", start, StringComparison.Ordinal) - start);
        section.Should().Contain("faction add HarnessA").And.Contain("No members; an admin can use faction add").And.Contain("rig round 7");
    }

    [Test]
    public void TheDocs_SayBMustBeWindowedAndWhy_AndGiveTheCommandLine_ForBothRows()
    {
        var docs = File.ReadAllText(Path.Combine(DriverRulesTest.FindRepositoryRoot(), "docs", "harness.md")).Replace("\r\n", "\n");
        var start = docs.IndexOf("## Presence rows", StringComparison.Ordinal);
        var section = docs.Substring(start, docs.IndexOf("## Rows added on", start, StringComparison.Ordinal) - start);
        foreach (var row in new[] { "R-PRES2", "R-PRES3" })
        {
            var line = section.Split('\n').Single(l => l.StartsWith($"| {row} |", StringComparison.Ordinal));
            line.Should().Contain("--windowed").And.Contain("windowed B");
        }

        section.Should().Contain("run presence-rejoin --seed mf --windowed").And.Contain("run presence-restart --seed mf --windowed");
        section.Should().Contain("ViewRecallClient.Tick").And.Contain("never draws").And.Contain("`--mixed` makes only A windowed");
        section.Should().Contain("`restored=map`").And.Contain("`view` event").And.Contain("fails the row");
        section.Should().Contain("select-thing").And.Contain("40,40");
        section.Should().NotContain("The rows never need the owner window, and `--mixed` is not needed.");
    }
}

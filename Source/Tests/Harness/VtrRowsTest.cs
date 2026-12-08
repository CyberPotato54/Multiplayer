using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// The rows R-VTR1 `vtr-rejoin` and R-VTR2 `vtr-rejoin-long` (the viewer count after a rejoin). The plans are walked through the
/// cursor rule against two models of the game: a correct product (every PC holds the true count) and the defect the planners
/// read from the code (a PC that reloaded from a join point counts only the commands after it). The rows must pass on the
/// first and fail on the second, on the role that rejoined only.
/// </summary>
[TestFixture]
public class VtrRowsTest
{
    private const int Start = 39000;

    private static readonly SeedInfo Two = new("two-colony", true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542);

    private static readonly SeedInfo One = new("mf", true, true, 16, [0], null, Start, 218542);

    private static readonly SeedInfo Plain = new("plain", false, false, 16, [], null, Start, null);

    private static ScenarioPlan Build(string name, SeedInfo seed) =>
        Scenarios.Build(new ScenarioOptions(name, seed, "/runs/r", Scenarios.DefaultTicks(name)));

    // ---- registration ----

    [Test]
    public void TheRows_AreRegistered_NeedNoDebugMode_AndBuildOnEverySeed()
    {
        foreach (var name in new[] { "vtr-rejoin", "vtr-rejoin-long" })
        {
            Scenarios.AllNames.Should().Contain(name);
            Scenarios.NeedsDebugMode(name).Should().BeFalse(name);
            Scenarios.DefaultTicks(name).Should().Be(RowsAScenarios.DefaultTicks(name));
            foreach (var seed in new[] { Two, One, Plain })
                Build(name, seed).Name.Should().Be(name);
            Scenarios.TicksRefusal(name, RowsAScenarios.MinTicks(name) - 1).Should().NotBeNull();
            Scenarios.TicksRefusal(name, RowsAScenarios.MinTicks(name)).Should().BeNull();
        }
    }

    [Test]
    public void TheLongRow_RunsLongAfterTheReadings_WithANamedConstant()
    {
        RowsAScenarios.LongWindow.Should().BeGreaterThanOrEqualTo(20000, "a different rate needs many intervals to show in the digest");
        RowsAScenarios.DefaultTicks("vtr-rejoin-long").Should().BeGreaterThan(RowsAScenarios.ReadAt + RowsAScenarios.LongWindow);
    }

    // ---- the shape of the plans ----

    private static string Line(PlanStep s) => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}".TrimEnd();

    private static int T(int timer) => Start + timer;

    [Test]
    public void TheTwoColonyPlan_ReadsEveryMapOnBothRoles_AtOneTimer_AgainstWhoReallyLooks()
    {
        var built = Build("vtr-rejoin", Two);
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            var lines = plan.Steps.Select(Line).ToList();
            // Raw reading first (the check text of `*` holds the number), then the check, for each map, at the same timer.
            foreach (var (map, expected) in new[] { (0, "1"), (1, "1") })
            {
                var at = T(RowsAScenarios.ReadAt);
                var raw = lines.IndexOf($"timer >= {at} expect-read viewers {map} *");
                raw.Should().BeGreaterThan(-1);
                lines[raw + 1].Should().Be($"timer >= {at} expect-read viewers {map} {expected}");
            }

            // The moved state: A looks at B's map, so map 0 has nobody and map 1 two.
            lines.Should().Contain($"timer >= {T(RowsAScenarios.MovedReadAt)} expect-read viewers 0 0");
            lines.Should().Contain($"timer >= {T(RowsAScenarios.MovedReadAt)} expect-read viewers 1 2");
            // The pre-rejoin readings are raw only: the row judges the counts after the return.
            lines.Where(l => l.StartsWith($"timer >= {T(RowsAScenarios.ActAt)} expect-read viewers")).Should()
                .AllSatisfy(l => l.Should().EndWith(" *"));
        }

        built.PlanA.Steps.Select(Line).Should().Contain($"timer >= {T(RowsAScenarios.MoveAt)} view-map 1");
        var b = built.PlanB.Steps.Select(Line).ToList();
        b.IndexOf($"timer >= {T(RowsAScenarios.RejoinAt)} rejoin").Should().BeGreaterThan(-1);
        b.LastIndexOf("playing view-map 1").Should().BeGreaterThan(b.IndexOf($"timer >= {T(RowsAScenarios.RejoinAt)} rejoin"),
            "B takes its view again after the return");
        built.Actions.Should().Contain(new ConsoleAt(T(RowsAScenarios.JoinPointAt), "joinpoint"));
        RowsAScenarios.JoinPointAt.Should().BeLessThan(RowsAScenarios.RejoinAt);
        built.PlanA.DigestPath.Should().NotBeNull("the digest runs the whole time");
        built.PlanB.DigestPath.Should().NotBeNull();
    }

    [Test]
    public void TheOneMapSeed_ExpectsBothPlayersOnTheOneMap_AndHasNoMove()
    {
        foreach (var seed in new[] { One, Plain })
        {
            var built = Build("vtr-rejoin", seed);
            var map = seed.MapIds.Count > 0 ? seed.MapIds[0] : 0;
            foreach (var plan in new[] { built.PlanA, built.PlanB })
            {
                var lines = plan.Steps.Select(Line).ToList();
                lines.Should().Contain($"timer >= {T(RowsAScenarios.ReadAt)} expect-read viewers {map} 2");
                lines.Should().NotContain(l => l.Contains("viewers") && l.Contains(T(RowsAScenarios.MovedReadAt).ToString()));
                lines.Count(l => l.Contains("expect-read viewers") && !l.EndsWith(" *")).Should().Be(1);
            }

            built.PlanA.Steps.Should().NotContain(s => s.Verb == "view-map" && s.Condition.Kind == ConditionKind.TimerAtLeast);
        }

        Build("vtr-rejoin", Plain).PlanB.Steps.Should().NotContain(s => s.Verb == "join-faction");
    }

    [Test]
    public void TheLongRow_ReadsTheSameCountsAgainAfterTheWindow_AndDoesNotMoveA()
    {
        var built = Build("vtr-rejoin-long", Two);
        var end = T(RowsAScenarios.ReadAt + RowsAScenarios.LongWindow);
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            var lines = plan.Steps.Select(Line).ToList();
            lines.Should().Contain($"timer >= {end} expect-read viewers 0 1");
            lines.Should().Contain($"timer >= {end} expect-read viewers 1 1");
            lines.Should().Contain($"timer >= {T(RowsAScenarios.ReadAt)} expect-read viewers 0 1");
            plan.Steps.Should().NotContain(s => s.Verb == "view-map" && s.Condition.Kind == ConditionKind.TimerAtLeast);
            plan.Steps.Last(s => s.Verb == "expect-read").Condition.Number.Should().Be(end);
        }
    }

    // Rig round 4 could not say which map B's reloaded game pointed at (it inferred map 0 from the counts): the plan reads it, raw, right
    // after the rejoin and before B's speed and view steps, so the check line in the run folder holds it. A raw reading adds no check.
    [TestCase("vtr-rejoin")]
    [TestCase("vtr-rejoin-long")]
    public void TheRejoinedB_ReadsTheMapItLandedOn_BeforeItsFirstSpeedOrViewStep(string row)
    {
        foreach (var seed in new[] { Two, One, Plain })
        {
            var b = Build(row, seed).PlanB.Steps.Select(Line).ToList();
            var rejoin = b.IndexOf($"timer >= {T(RowsAScenarios.RejoinAt)} rejoin");
            var read = b.IndexOf("playing expect-read current-map - *");
            read.Should().Be(rejoin + 1, "the next step after the rejoin, " + seed.Name);
            b.FindIndex(rejoin, l => l.Contains(" speed ")).Should().BeGreaterThan(read);
            b.FindIndex(rejoin, l => l.Contains(" view-map ")).Should().BeGreaterThan(read);
            b.Count(l => l.Contains("current-map")).Should().Be(1);
            Build(row, seed).PlanA.Steps.Should().NotContain(s => s.Args.Contains("current-map"));
        }
    }

    [TestCase("vtr-rejoin")]
    [TestCase("vtr-rejoin-long")]
    public void TheCursor_GetsToTheEnd_OnBothRoles_AndNoEventStepBlocksIt(string row)
    {
        foreach (var seed in new[] { Two, One, Plain })
        {
            var built = Build(row, seed);
            foreach (var plan in new[] { built.PlanA, built.PlanB })
            {
                plan.Steps.Should().NotContain(s => s.Condition.Kind == ConditionKind.Event && s.Condition.Name != "end");
                var w = RowWalker.Walk(plan, Start, (_, key, _) => key == "world-ticks" ? "0/0" : "1");
                w.Finished.Should().BeTrue($"{row} on {seed.Name}: the cursor gets to the end of the plan");
            }
        }
    }

    // ---- the order of the join point and the rejoin, the settle, the cross-role check ----

    [Test]
    public void TheRejoin_FollowsTheJoinPointByAtLeast800Timers_SoTheUploadHasFinished()
    {
        (RowsAScenarios.RejoinAt - RowsAScenarios.JoinPointAt).Should().BeGreaterThanOrEqualTo(800);
    }

    [Test]
    public void TheReadings_FollowTheReturnBySettleStep_AndLieAfterTheLatestReturn()
    {
        var built = Build("vtr-rejoin", Two);
        var b = built.PlanB.Steps.Select(Line).ToList();
        var lastView = b.LastIndexOf("playing view-map 1");
        var settle = b.FindIndex(lastView, l => l.Contains("expect-read world-ticks - *"));
        settle.Should().BeGreaterThan(lastView, "B reads the clock a settle after its own view steps");
        built.PlanB.Steps[settle].Condition.Kind.Should().Be(ConditionKind.TimerAfter);
        built.PlanB.Steps[settle].Condition.Number.Should().BeGreaterThanOrEqualTo(200);
        b.FindIndex(settle, l => l.Contains("expect-read viewers")).Should().BeGreaterThan(settle);
        // The slowest return (60 to 90 s at 53 timers a second is 4,800 timers) plus the settle is before the readings.
        (RowsAScenarios.RejoinAt + 4800 + built.PlanB.Steps[settle].Condition.Number).Should().BeLessThan(RowsAScenarios.ReadAt);
        // and A moves well after them.
        RowsAScenarios.MoveAt.Should().BeGreaterThanOrEqualTo(RowsAScenarios.ReadAt + 1000);
        built.PlanA.Steps.Should().NotContain(s => s.Verb == "expect-read" && s.Args[0] == "world-ticks");
    }

    [TestCase("vtr-rejoin")]
    [TestCase("vtr-rejoin-long")]
    public void TheRows_AskForTheCrossRoleCheck_AndTheJoinPointOrderProof(string row)
    {
        var built = Build(row, Two);
        built.ViewerAgree.Should().BeTrue();
        built.JoinPointBeforeRejoin.Should().BeTrue();
        Build("rejoin" , Two).JoinPointBeforeRejoin.Should().BeFalse("the older rows judge what a replay also gets right");
    }

    [Test]
    public void TheJoinPointOrder_AJoinPointCompletedBeforeTheRejoin_IsProven()
    {
        JoinOrderCheck.Problem(["started", "completed", "sent", "started", "completed", "rejoin"]).Should().BeNull();
        JoinOrderCheck.Problem(["sent", "started", "completed", "rejoin", "started", "completed"]).Should().BeNull();
        JoinOrderCheck.Problem(["sent", "started", "completed", "rejoin"]).Should().BeNull();
    }

    // Re-review M-A: a join point that was in flight when the plan's console command was refused ("Join point creation already in
    // progress") completes after `sent` without having been started by it.
    [Test]
    public void TheJoinPointOrder_ACompletedLineWithoutAStartedLineAfterTheSend_IsAProblem()
    {
        JoinOrderCheck.Problem(["started", "sent", "completed", "rejoin"]).Should().Contain("no join point started");
        JoinOrderCheck.Problem(["sent", "completed", "rejoin"]).Should().Contain("no join point started");
        JoinOrderCheck.Problem(["sent", "started", "completed", "rejoin"]).Should().BeNull();
        JoinOrderCheck.Problem(["sent", "completed", "started", "rejoin"]).Should().Contain("not completed");
    }

    [Test]
    public void TheJoinPointOrder_NoRejoinYet_HasNoProblemToJudge()
    {
        JoinOrderCheck.Problem(["sent", "started"]).Should().BeNull();
    }

    [Test]
    public void TheJoinPointOrder_TheRejoinBeforeTheJoinPointCompleted_IsAProblem()
    {
        // The join point the console sent is still being built (or ended aborted by the rejoin): B was served the older world.
        JoinOrderCheck.Problem(["completed", "sent", "started", "rejoin", "aborted"]).Should().Contain("not completed");
        JoinOrderCheck.Problem(["sent", "started", "rejoin", "completed"]).Should().Contain("not completed");
    }

    [Test]
    public void TheJoinPointOrder_OnlyTheJoinPointOfTheJoinCompleted_IsAProblem()
    {
        // B's own join made a join point before the plan's console one was sent: it holds no count set after the views.
        JoinOrderCheck.Problem(["started", "completed", "rejoin"]).Should().Contain("never sent");
        JoinOrderCheck.Problem(["started", "completed", "sent", "rejoin"]).Should().Contain("no join point started");
    }

    [Test]
    public void TheJoinPointOrder_AnAbortedJoinPointBeforeTheRejoin_IsAProblem()
    {
        JoinOrderCheck.Problem(["sent", "started", "aborted", "rejoin"]).Should().Contain("aborted");
    }

    private static IReadOnlyList<HarnessEvent> Checks(params string[] texts) =>
        texts.Select(t => HarnessEvent.Create(DateTime.UtcNow, "check", ("verb", "expect-read"), ("ok", "true"),
            (EventLine.TextKey, t))).ToList();

    private static string Raw(int map, string read) => $"viewers {map}: expected *, read {read}";

    [Test]
    public void TheCrossRoleCheck_EqualReadings_Pass_AndAreCounted()
    {
        var a = Checks(Raw(0, "1"), Raw(1, "1"), "viewers 0: expected 1, read 1", Raw(0, "1"), Raw(1, "1"));
        var r = ViewerAgreeCheck.Check(a, Checks(Raw(0, "1"), Raw(1, "1"), Raw(0, "1"), Raw(1, "1")));

        r.Violations.Should().BeEmpty();
        r.Compared.Should().Be(4, "only the raw readings are compared; the exact checks are the other check");
    }

    [Test]
    public void TheCrossRoleCheck_ADifferenceIsNamedWithMapReadingAndBothNumbers()
    {
        // The defect the planners read: A holds 1 and 1, B (reloaded from a join point) holds 0 and 1.
        var r = ViewerAgreeCheck.Check(Checks(Raw(0, "1"), Raw(1, "1")), Checks(Raw(0, "0"), Raw(1, "1")));

        r.Violations.Should().ContainSingle().Which.Should().Be("viewers 0, reading 1: a reads 1, b reads 0");
    }

    [Test]
    public void TheCrossRoleCheck_AZeroNonZeroDifferenceIsTheOneThatMovesTheRate_AndIsMarked()
    {
        var r = ViewerAgreeCheck.Check(Checks(Raw(0, "2"), Raw(1, "0")), Checks(Raw(0, "1"), Raw(1, "0")));

        r.Violations.Should().ContainSingle().Which.Should().Be("viewers 0, reading 1: a reads 2, b reads 1");
        r.RateDiffers.Should().Be(0, "both read above 0: the tick rate (1 or 15) is the same, so this is no rate difference");
        var rate = ViewerAgreeCheck.Check(Checks(Raw(0, "1")), Checks(Raw(0, "0")));
        rate.RateDiffers.Should().Be(1, "0 on one PC and 1 on the other changes VTR from 15 to 1");
    }

    [Test]
    public void TheCrossRoleCheck_ARoleThatStoppedEarly_IsAViolation()
    {
        var r = ViewerAgreeCheck.Check(Checks(Raw(0, "1"), Raw(1, "1")), Checks(Raw(0, "1")));

        r.Violations.Should().Contain(v => v.Contains("a holds 2 raw viewer readings, b holds 1"));
    }

    [Test]
    public void TheCrossRoleCheck_ReadingsOfDifferentMaps_AreAViolation_NotAComparison()
    {
        var r = ViewerAgreeCheck.Check(Checks(Raw(0, "1")), Checks(Raw(1, "1")));

        r.Violations.Should().ContainSingle().Which.Should().Contain("map 0").And.Contain("map 1");
    }

    private static RunFacts Facts(ViewerAgreeResult? agree = null, JoinOrderResult? order = null, params string[] bEvents)
    {
        var run = Recordings.CleanPairRun();
        return run with
        {
            ViewerAgree = agree,
            JoinOrder = order,
            Instances = run.Instances.Select(i => i.Role == "b" ? Recordings.Instance("b", i.Mode, Recordings.CleanEvents(bEvents)) : i).ToList(),
        };
    }

    [Test]
    public void TheVerdict_ADifferenceBetweenTheRoles_FailsWithItsOwnReason_AndSaysTheExactChecksToo()
    {
        var agree = new ViewerAgreeResult(["viewers 0, reading 2: a reads 1, b reads 0"], 4, 1);
        var v = Verdict.Decide(Facts(agree, null, "check verb=expect-read ok=false text=viewers 0: expected 1, read 0"), Recordings.Known);

        v.Result.Should().Be("fail");
        v.Reason.Should().Be("viewers-agree");
        v.Detail.Should().Contain("viewers 0, reading 2: a reads 1, b reads 0").And.Contain("1 exact count checks failed too");
    }

    [Test]
    public void TheVerdict_EqualRoles_ButAWrongCount_FailsAsACheck_NotAsAgree()
    {
        var v = Verdict.Decide(Facts(new ViewerAgreeResult([], 4, 0), null, "check verb=expect-read ok=false text=viewers 0: expected 1, read 0"),
            Recordings.Known);

        v.Result.Should().Be("fail");
        v.Reason.Should().Be("check");
    }

    [Test]
    public void TheVerdict_AJoinPointNotCompletedBeforeTheRejoin_IsInconclusive_EvenWhenACheckFailed()
    {
        var order = new JoinOrderResult("B's rejoin step came when the join point the plan sent had not completed");
        var v = Verdict.Decide(Facts(new ViewerAgreeResult(["viewers 0, reading 2: a reads 1, b reads 0"], 4, 1), order,
            "check verb=expect-read ok=false text=viewers 0: expected 1, read 0"), Recordings.Known);

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("joinpoint-order");
        v.Detail.Should().Contain("had not completed");
        v.ExitCode.Should().Be(2);
    }

    [Test]
    public void TheVerdict_AProvenOrderAndEqualReadings_Pass()
    {
        Verdict.Decide(Facts(new ViewerAgreeResult([], 4, 0), new JoinOrderResult(null)), Recordings.Known).Result.Should().Be("pass");
    }

    // ---- the models of the game ----

    /// <summary>The correct product: every PC holds the true count at every timer.</summary>
    private static RowWalker.Reader Correct(int aMap, int bMap, int moveAt, bool moves) =>
        (timer, key, subject) =>
        {
            if (key == "world-ticks")
                return "0/0";
            if (key == "current-map")
                return "map=" + aMap + ",world=0";
            key.Should().Be("viewers");
            var map = int.Parse(subject);
            var a = moves && timer >= moveAt + 40 ? bMap : aMap;
            return RowsAScenarios.Looking(map, a, bMap).ToString();
        };

    /// <summary>The defect: a PC that reloaded from a join point counts only the commands it saw after it. B's own view after
    /// the return sends nothing (it already looks at its map), so B holds 0 everywhere until the first command: A's move.</summary>
    private static RowWalker.Reader Reloaded(int aMap, int bMap, int moveAt, bool moves) =>
        (timer, key, subject) =>
        {
            if (key == "world-ticks")
                return "0/0";
            if (key == "current-map")
                return "map=" + aMap + ",world=0";
            var map = int.Parse(subject);
            var moved = moves && timer >= moveAt + 40;
            return !moved ? "0" : (map == bMap ? 1 : 0).ToString();
        };

    private static (RowWalker.Walked A, RowWalker.Walked B) WalkBoth(string row, SeedInfo seed, bool defect)
    {
        var built = Build(row, seed);
        var (aMap, bMap) = RowsAScenarios.MapsOf(seed);
        var moves = row == "vtr-rejoin" && aMap != bMap;
        var moveAt = T(RowsAScenarios.MoveAt);
        var a = RowWalker.Walk(built.PlanA, Start, Correct(aMap, bMap, moveAt, moves));
        var b = RowWalker.Walk(built.PlanB, Start, defect ? Reloaded(aMap, bMap, moveAt, moves) : Correct(aMap, bMap, moveAt, moves));
        return (a, b);
    }

    [TestCase("vtr-rejoin")]
    [TestCase("vtr-rejoin-long")]
    public void OnACorrectProduct_BothRolesPass_OnEverySeed(string row)
    {
        foreach (var seed in new[] { Two, One, Plain })
        {
            var (a, b) = WalkBoth(row, seed, defect: false);
            a.Passed.Should().BeTrue($"{row} on {seed.Name}, A: {string.Join("; ", a.Failed.Select(f => f.Text))}");
            b.Passed.Should().BeTrue($"{row} on {seed.Name}, B: {string.Join("; ", b.Failed.Select(f => f.Text))}");
        }
    }

    [TestCase("vtr-rejoin")]
    [TestCase("vtr-rejoin-long")]
    public void OnTheReloadDefect_TheRejoinedRoleFails_AndTheOtherPasses_OnEverySeed(string row)
    {
        foreach (var seed in new[] { Two, One, Plain })
        {
            var (a, b) = WalkBoth(row, seed, defect: true);
            a.Passed.Should().BeTrue($"{row} on {seed.Name}: A holds the true count");
            b.Passed.Should().BeFalse($"{row} on {seed.Name}: B counts 0 where one or two players look");
            b.Failed.Should().Contain(f => f.Text.StartsWith("viewers "), "the failure text carries the read number");
        }
    }

    // A count of 1 on a role that should read 2 (or the reverse) is wrong too: the check is the exact number, not "above 0".
    [Test]
    public void AWrongNumber_FailsInBothDirections()
    {
        var built = Build("vtr-rejoin", One);
        foreach (var wrong in new[] { "0", "1", "3" })
        {
            var w = RowWalker.Walk(built.PlanB, Start, (_, key, _) => key == "world-ticks" ? "0/0" : wrong);
            w.Passed.Should().BeFalse($"a reading of {wrong} where two players look");
        }

        RowWalker.Walk(built.PlanB, Start, (_, key, _) => key == "world-ticks" ? "0/0" : "2").Passed.Should().BeTrue();
    }

    // ---- the docs ----

    private static string Source(string relative)
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "Multiplayer.sln")))
            dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, relative));
    }

    [Test]
    public void TheDocs_NameTheRowsTheTwoChecksAndWhatEachRedMeans()
    {
        var docs = Source("docs/harness.md");
        var vtr = docs.Substring(docs.IndexOf("### The viewer count after a rejoin", StringComparison.Ordinal));
        vtr = vtr.Substring(0, vtr.IndexOf("### Forged faction ids", StringComparison.Ordinal));
        vtr.Should().Contain("R-VTR1").And.Contain("R-VTR2").And.Contain("vtr-rejoin-long");
        vtr.Should().Contain("viewers-agree").And.Contain("joinpoint-order").And.Contain("(a)").And.Contain("(b)");
        vtr.Should().Contain("expected red on (a) if the defect is real");
        vtr.Should().Contain("only R-VTR2's digest compare shows an actual desync");
        vtr.Should().NotContain("A's checks hold", "the code does not back it: the first view command moves A's own count too");
        vtr.Should().Contain("Join point completed").And.Contain("Join point aborted");
    }

    [Test]
    public void TheSourceFile_HasNoEmDash()
    {
        Source("Source/Harness/RowsAScenarios.cs").Should().NotContain("—");
    }
}

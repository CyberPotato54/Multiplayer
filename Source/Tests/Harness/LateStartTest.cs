using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Recordings;

namespace Tests.Harness;

/// <summary>
/// Rig B: a joining role that finishes its catch-up long after its plan's first timed step runs the whole plan in one
/// burst and reads state after the other role's actions. The driver flags the start (LateStartGuard) and the verdict ends
/// the run `inconclusive late-start`, after the desync rules.
/// </summary>
[TestFixture]
public class LateStartTest
{
    private static IReadOnlyList<PlanStep> Steps(string text) =>
        PlanParser.Parse("role = b\nevents = X:\\e.log\n" + text).Steps;

    private const string Plan =
        "when playing do speed 3\n" +
        "when timer >= 42795 do mark start\n" +
        "when timer >= 43700 do mark end\n";

    [Test]
    public void Check_FlagsAFirstTimedStepThatWasDueBeyondTheSlack()
    {
        var late = LateStartGuard.Check(Steps(Plan), 57539);

        late.Should().NotBeNull();
        late!.Step.Should().Be(2);
        late.Due.Should().Be(42795);
        late.Timer.Should().Be(57539);
    }

    [TestCase(41082)]
    [TestCase(42795)]
    [TestCase(42795 + LateStartGuard.Slack)]
    public void Check_DoesNotFlagAStartInTimeOrWithinTheSlack(int playingTimer)
    {
        LateStartGuard.Check(Steps(Plan), playingTimer).Should().BeNull();
    }

    [Test]
    public void Check_DoesNotFlagTheMeasuredHealthyMargin_AndSlackStaysBelowTheSmallestTrueLateStart()
    {
        // Healthy rig A runs play up to 557 timers after the first timed step; the smallest true late start was +2354.
        LateStartGuard.Check(Steps(Plan), 42795 + 557).Should().BeNull();
        LateStartGuard.Slack.Should().BeGreaterThan(557).And.BeLessThan(2354);
        LateStartGuard.Check(Steps(Plan), 42795 + 2354).Should().NotBeNull();
    }

    [Test]
    public void Check_FlagsOneTimerPastTheSlack()
    {
        LateStartGuard.Check(Steps(Plan), 42795 + LateStartGuard.Slack + 1).Should().NotBeNull();
    }

    [Test]
    public void Check_JudgesAnAbsoluteStepAfterARelativeOne_AndLeavesEventStepsAlone()
    {
        LateStartGuard.Check(Steps("when playing do speed 3\nwhen timer += 800 do mark a\nwhen timer >= 100 do mark b\n"), 99999)
            .Should().NotBeNull("a timer += step before it only delays the absolute one (rig-1207 b)");
        LateStartGuard.Check(Steps("when playing do speed 3\nwhen event go do mark a\nwhen timer >= 100 do mark b\n"), 99999)
            .Should().BeNull("an event step gates the later timer");
        LateStartGuard.Check(Steps("when playing do speed 3\nwhen timer += 800 do mark a\n"), 99999).Should().BeNull();
        LateStartGuard.Check(Steps("when playing do speed 3\n"), 99999).Should().BeNull();
    }

    [Test]
    public void Check_SkipsMenuPlayingAndTickSteps()
    {
        LateStartGuard.Check(Steps("when menu do join-faction 1\nwhen playing do speed 3\nwhen tick == 500 do mark t\nwhen timer >= 100 do mark b\n"), 5000)
            .Should().NotBeNull();
    }

    private static RunFacts WithB(params string[] extra)
    {
        var run = CleanPairRun();
        return run with
        {
            Instances = run.Instances.Select(i => i.Role == "b" ? Instance("b", i.Mode, CleanEvents(extra)) : i).ToList()
        };
    }

    private const string LateLine = "latestart n=2 due=42795 timer=57539 slack=1200";

    [Test]
    public void Verdict_EndsInconclusiveLateStart_NamingTheRoleAndBothTimers()
    {
        var v = Verdict.Decide(WithB(LateLine), Known);

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("late-start");
        v.ExitCode.Should().Be(2);
        v.Detail.Should().Contain("b").And.Contain("42795").And.Contain("57539");
        v.Findings.Should().Contain(f => f.StartsWith("late-start: b") && f.Contains("42795") && f.Contains("57539"));
    }

    [Test]
    public void Verdict_LateStartTurnsAFalseCheckFailureAndPreconditionIntoInconclusive()
    {
        var v = Verdict.Decide(WithB(LateLine, "check verb=expect-read ok=false text=pawn-job 909: expected !0, read 0"), Known);

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("late-start");
        v.Detail.Should().Contain("1 checks failed");
    }

    [Test]
    public void Verdict_ADesyncStillWinsOverALateStart()
    {
        var v = Verdict.Decide(WithB(LateLine, "desynced tick=3030 zip=<data>\\MpDesyncs\\Desync-00.zip"), Known);

        v.Result.Should().Be("desync");
        v.Reason.Should().Be("client");
        v.Findings.Should().Contain(f => f.StartsWith("late-start: b"));
    }

    [Test]
    public void Verdict_AnErrorEndStillWinsOverALateStart()
    {
        var v = Verdict.Decide(WithB(LateLine) with { End = RigEnd.Hang }, Known);

        v.Result.Should().Be("error");
        v.Reason.Should().Be("hang");
    }

    // Rig sweep 1205: a role that played late reads state after the other role's actions, so a later plan step can fail
    // (a caravan read 'none'). That error is the late start's consequence, so it ends inconclusive late-start.
    [Test]
    public void Verdict_APlanErrorAfterALateStartEndsInconclusiveLateStart()
    {
        var v = Verdict.Decide(WithB(LateLine) with { End = RigEnd.Plan, EndDetail = "b step 9 (expect-read): caravan 31 got 'none'" }, Known);

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("late-start");
        v.ExitCode.Should().Be(2);
        v.Detail.Should().Contain("caravan 31 got 'none'");
    }

    [Test]
    public void Verdict_APlanErrorWithoutALateStartStaysAnError()
    {
        var v = Verdict.Decide(WithB() with { End = RigEnd.Plan, EndDetail = "b step 9 (expect-read): caravan 31 got 'none'" }, Known);

        v.Result.Should().Be("error");
        v.Reason.Should().Be("plan");
    }

    [Test]
    public void Verdict_WithoutTheEventTheCleanRunPasses()
    {
        Verdict.Decide(WithB(), Known).Result.Should().Be("pass");
    }

    [Test]
    public void Driver_ChecksOnlyTheFirstPlayingOfAProcessThatStartedTheRun()
    {
        var runner = File.ReadAllText(DriverPath("PlanRunner.cs"));
        runner.Should().Contain("LateStartGuard.Check(plan.Steps");
        var boot = File.ReadAllText(DriverPath("HarnessBoot.cs"));
        boot.Should().Contain("restarted");
    }

    private static string DriverPath(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "HarnessDriver", file)))
            dir = dir.Parent;
        return dir == null
            ? throw new InvalidOperationException("the repository root is not above the tests")
            : Path.Combine(dir.FullName, "Source", "HarnessDriver", file);
    }
}

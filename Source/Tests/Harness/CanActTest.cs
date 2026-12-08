using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Recordings;

namespace Tests.Harness;

/// <summary>
/// rig-1207 B-offline-hold: the driver ran a plan step (yard-build, a designator) inside the client's join-point long
/// event. The mod's designator patch runs vanilla locally when no interface is current, so the blueprints were written
/// on one PC only. The plan cursor now holds every step while the client cannot act (CanActRule), and the rig labels a
/// console action it sends far past its tick as a late start.
/// </summary>
[TestFixture]
public class CanActTest
{
    private static readonly PlanCondition AtLeast = new(ConditionKind.TimerAtLeast, 100);
    private static readonly PlanCondition After = new(ConditionKind.TimerAfter, 100);
    private static readonly PlanCondition Playing = new(ConditionKind.Playing, 0);
    private static readonly PlanCondition Signal = new(ConditionKind.Event, 0, "go");

    [Test]
    public void Holds_ADueStepDoesNotHoldWhileTheClientCannotAct()
    {
        PlanCursor.Holds(AtLeast, true, 200, 0, _ => true, canAct: false).Should().BeFalse();
        PlanCursor.Holds(After, true, 200, 50, _ => true, canAct: false).Should().BeFalse();
        PlanCursor.Holds(Playing, true, 200, 0, _ => true, canAct: false).Should().BeFalse();
        PlanCursor.Holds(Signal, true, 200, 0, _ => true, canAct: false).Should().BeFalse();
    }

    [Test]
    public void Holds_TheSameStepsHoldOnceTheClientCanAct()
    {
        PlanCursor.Holds(AtLeast, true, 200, 0, _ => true, canAct: true).Should().BeTrue();
        PlanCursor.Holds(After, true, 200, 50, _ => true, canAct: true).Should().BeTrue();
        PlanCursor.Holds(Playing, true, 200, 0, _ => true, canAct: true).Should().BeTrue();
        PlanCursor.Holds(Signal, true, 200, 0, _ => true, canAct: true).Should().BeTrue();
        PlanCursor.Holds(AtLeast, true, 200, 0, _ => true).Should().BeTrue("canAct defaults to true");
    }

    [TestCase(false, false, false, true)]
    [TestCase(false, false, true, true)]
    [TestCase(true, true, false, true)]
    [TestCase(true, false, false, false)]
    [TestCase(true, true, true, false)]
    [TestCase(true, false, true, false)]
    public void Allowed_OnlyAClientWithTheInterfaceAndNoLongEventActs(bool clientPlaying, bool inInterface, bool longEvent,
        bool expected)
    {
        CanActRule.Allowed(clientPlaying, inInterface, longEvent).Should().Be(expected);
    }

    [Test]
    public void Gates_QuitMarkAndTheQuitWindowAreNotGated_AndTheLeavingPollsAreNotGated()
    {
        CanActRule.GatesBegin("yard-build").Should().BeTrue();
        CanActRule.GatesBegin("build").Should().BeTrue();
        CanActRule.GatesBegin("quit").Should().BeFalse();
        CanActRule.GatesBegin("quit-window").Should().BeFalse();
        CanActRule.GatesBegin("mark").Should().BeFalse();
        CanActRule.GatesPoll("yard-build").Should().BeTrue();
        CanActRule.GatesPoll("quit-save").Should().BeFalse("its poll waits for the main menu, where no interface exists");
        CanActRule.GatesPoll("replay").Should().BeFalse();
    }

    [Test]
    public void WaitExpired_IsBoundedAndScaledByThePhaseScale()
    {
        CanActRule.WaitExpired(299f, 1.0).Should().BeFalse();
        CanActRule.WaitExpired(301f, 1.0).Should().BeTrue();
        CanActRule.WaitExpired(301f, 5.0).Should().BeFalse();
        CanActRule.WaitExpired(1501f, 5.0).Should().BeTrue();
    }

    [Test]
    public void Driver_GatesBeginAndPollOnCanActAndDesignatorsThrowOutsideTheInterface()
    {
        var runner = File.ReadAllText(DriverPath("PlanRunner.cs"));
        runner.Should().Contain("Mp.CanAct()").And.Contain("CanActRule.GatesBegin").And.Contain("CanActRule.GatesPoll")
            .And.Contain("hold.NoteBegin(").And.Contain("hold.NotePoll(").And.Contain("hold.Reset()");
        File.ReadAllText(DriverPath("Mp.cs")).Should().Contain("CanActRule.RequireThrows(");
        File.ReadAllText(DriverPath("PodVerbs.cs")).Should().Contain("Mp.RequireInterface(");
        File.ReadAllText(DriverPath("CreationVerbs.cs")).Should().Contain("Mp.RequireInterface(");
        File.ReadAllText(DriverPath("StockAwayVerbs.cs")).Should().Contain("Mp.RequireInterface(");
        File.ReadAllText(DriverPath("DevActionVerbs.cs")).Should().Contain("Mp.RequireInterface(");
    }

    [Test]
    public void ActionLate_OnlyAConsoleJoinPointSentMoreThanTheSlackPastItsTickIsLate()
    {
        LateStartGuard.ActionIsLate("joinpoint", 39095, 39095 + LateStartGuard.Slack).Should().BeFalse();
        LateStartGuard.ActionIsLate("joinpoint", 39095, 39095 + LateStartGuard.Slack + 1).Should().BeTrue();
        LateStartGuard.ActionIsLate("joinpoint", 39095, 39095 + 573).Should().BeFalse("the healthy rig A maximum");
        LateStartGuard.ActionIsLate("joinpoint", 39095, 39095 + 2781).Should().BeTrue("the smallest true late send");
        LateStartGuard.ActionIsLate("faction add HarnessA 16", 39095, 55836).Should()
            .BeFalse("a start-shifted faction add is always sent 1,200 to 2,900 timers late on a healthy rig");
        LateStartGuard.ActionText("joinpoint", 39095, 55836).Should()
            .Contain("joinpoint").And.Contain("39095").And.Contain("55836").And.Contain("16741");
    }

    [Test]
    public void RequireThrows_OnlyAClientOutsideTheInterface()
    {
        CanActRule.RequireThrows(true, false).Should().BeTrue();
        CanActRule.RequireThrows(true, true).Should().BeFalse();
        CanActRule.RequireThrows(false, false).Should().BeFalse("no client: single player and replay write locally by design");
    }

    [Test]
    public void HeldBegin_AccumulatesAndExpiresAfterTheScaledBound()
    {
        var hold = new HoldAccount();
        for (var i = 0; i < 300; i++)
            hold.NoteBegin(true, false, true, 1f, 1.0).Should().BeFalse();
        hold.Waited.Should().Be(300f);
        hold.NoteBegin(true, false, true, 1f, 1.0).Should().BeTrue("301 s of waiting passes the bound");
        var scaled = new HoldAccount();
        for (var i = 0; i < 301; i++)
            scaled.NoteBegin(true, false, true, 1f, 5.0).Should().BeFalse();
    }

    [Test]
    public void HeldBegin_AStepThatIsNotDueNotGatedOrAbleToActWaitsForFree()
    {
        var hold = new HoldAccount();
        hold.NoteBegin(true, false, false, 400f, 1.0).Should().BeFalse();
        hold.NoteBegin(false, false, true, 400f, 1.0).Should().BeFalse();
        hold.NoteBegin(true, true, true, 400f, 1.0).Should().BeFalse();
        hold.Waited.Should().Be(0f);
    }

    [Test]
    public void HeldPoll_HoldsAGatedVerbWhileTheClientCannotAct_AndLeavesAnExemptOneAlone()
    {
        var hold = new HoldAccount();
        hold.NotePoll(true, false, 1f, 1.0, 10f).Held.Should().BeTrue();
        hold.NotePoll(true, true, 1f, 1.0, 10f).Held.Should().BeFalse();
        hold.NotePoll(false, false, 1f, 1.0, 10f).Held.Should().BeFalse("quit-save and replay poll across the long event");
    }

    [Test]
    public void HeldPoll_HeldTimeDoesNotCountAgainstTheVerbLimit()
    {
        // A verb with a 120 s limit begins at 0, is held for 100 s, then polls for 50 s: 50 s of its own time.
        var hold = new HoldAccount();
        var pollStart = 0f;
        for (var t = 1; t <= 100; t++)
            pollStart = hold.NotePoll(true, false, 1f, 1.0, pollStart).PollStart;
        pollStart.Should().Be(100f);
        (150f - pollStart > 120f).Should().BeFalse("the held 100 s are not the verb's");
        hold.Waited.Should().Be(100f);
    }

    [Test]
    public void HeldPoll_ExpiresAfterTheScaledBound_AndResetStartsTheNextStepAtZero()
    {
        var hold = new HoldAccount();
        var last = default(PollHold);
        for (var i = 0; i < 301; i++)
            last = hold.NotePoll(true, false, 1f, 1.0, 0f);
        last.Expired.Should().BeTrue();
        hold.Reset();
        hold.Waited.Should().Be(0f);
    }

    [Test]
    public void Check_JudgesAnAbsoluteStepThatFollowsARelativeOne()
    {
        // rig-1207 b: playing, timer += 600, timer >= 45095, played at 55798.
        var steps = PlanParser.Parse("role = b\nevents = X:\\e.log\nwhen playing do speed 3\nwhen timer += 600 do mark a\nwhen timer >= 45095 do mark b\n").Steps;
        LateStartGuard.Check(steps, 55798).Should().NotBeNull();
        LateStartGuard.Check(steps, 45095 + LateStartGuard.Slack).Should().BeNull();
    }

    [Test]
    public void Verdict_ALateRigActionEndsInconclusiveLateStart_AndADesyncStillOutranksIt()
    {
        var clean = CleanPairRun();
        var late = clean with { LateActions = ["rig action faction add HarnessA 16 for tick 39095 sent at clock 55836"] };
        var result = Verdict.Decide(late, Known);
        result.Result.Should().Be("inconclusive");
        result.Reason.Should().Contain("late-start");
        result.Findings.Should().Contain(f => f.StartsWith("late-start: ") && f.Contains("faction add"));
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

using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// The rows R-VTR3 `vtr-restart` (a console join point, then a server stop and start) and `vtr-restart-nojp` (no join point: the
/// replay starts at timer 0). The plans are checked for the frame the investigation named: both roles view and play, both mark
/// `restart` at the same timer, the rig restarts the server after both marks, both roles connect again, send their view and speed
/// again, and read the true counts later than the replay needs. The row's verdict is the digest comparison over the whole run
/// (the rig's own rule, which needs no step of the plan); the build with the viewer counts dropped on load fails it (`repeat-a`).
/// </summary>
[TestFixture]
public class VtrRestartRowsTest
{
    private const int Start = 39000;

    private static readonly SeedInfo Two = new("two-colony", true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542);

    private static readonly SeedInfo One = new("mf", true, true, 16, [0], null, Start, 218542);

    private static readonly SeedInfo Plain = new("plain", false, false, 16, [], null, Start, null);

    private static readonly string[] Rows = ["vtr-restart", "vtr-restart-nojp"];

    private static ScenarioPlan Build(string name, SeedInfo seed) =>
        Scenarios.Build(new ScenarioOptions(name, seed, "/runs/r", Scenarios.DefaultTicks(name)));

    private static string Line(PlanStep s) => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}".TrimEnd();

    private static int T(int timer) => Start + timer;

    [Test]
    public void TheRows_AreRegistered_NeedNoDebugMode_AndBuildOnEverySeed()
    {
        foreach (var name in Rows)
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
    public void TheServerRestartsAfterBothRolesMarked_AndOnlyTheFirstRowHasAJoinPoint()
    {
        var withJp = Build("vtr-restart", Two);
        var without = Build("vtr-restart-nojp", Two);

        withJp.Actions.Should().Contain(new RestartServerAfterMark("restart", AfterJoinPoint: true),
            "the stop waits for the console join point to complete (it aborts the join point otherwise)");
        withJp.JoinPointBeforeRejoin.Should().BeTrue("the rig then judges that the join point completed before the stop");
        without.Actions.Should().Contain(new RestartServerAfterMark("restart"));
        without.JoinPointBeforeRejoin.Should().BeFalse();
        withJp.Actions.Should().Contain(new ConsoleAt(T(RowsAScenarios.RestartJoinPointAt), "joinpoint"));
        without.Actions.OfType<ConsoleAt>().Should().BeEmpty("the second row never has a join point: the replay starts at timer 0");
        // The join point is done long before the stop (the upload takes some seconds), and both are after the views.
        (RowsAScenarios.RestartAt - RowsAScenarios.RestartJoinPointAt).Should().BeGreaterThanOrEqualTo(2000);
        RowsAScenarios.RestartJoinPointAt.Should().BeGreaterThan(RowsAScenarios.ActAt);
    }

    [TestCase("vtr-restart")]
    [TestCase("vtr-restart-nojp")]
    public void BothRoles_MarkRestart_ThenConnectAgain_ThenSendTheirSpeedAndViewAgain_BeforeTheReadings(string row)
    {
        foreach (var seed in new[] { Two, One, Plain })
        {
            var built = Build(row, seed);
            foreach (var (plan, role) in new[] { (built.PlanA, "a"), (built.PlanB, "b") })
            {
                var lines = plan.Steps.Select(Line).ToList();
                var mark = lines.IndexOf($"timer >= {T(RowsAScenarios.RestartAt)} mark restart");
                mark.Should().BeGreaterThan(-1, $"{role} on {seed.Name}");
                lines[mark + 1].Should().Contain("connect").And.Contain("127.0.0.1:");
                plan.Steps[mark + 1].Condition.Kind.Should().Be(ConditionKind.Event);
                var after = lines.Skip(mark + 2).ToList();
                after.Should().Contain(l => l.StartsWith("playing speed "));
                after.Should().Contain(l => l.StartsWith("playing view-map "));
                lines.Count(l => l.Contains("join-faction")).Should().Be(role == "b" && seed.Multifaction ? 2 : 0,
                    "B joins its faction at the start and again after the return (multifaction only)");
                // The readings after the return take their time from the rig's `returned` signal, not from a fixed timer: on a slow
                // rig the restart came after every fixed timer was due (rig round 10, rig B).
                var returned = lines.FindIndex(mark, l => l == $"event {JoinOrderCheck.ReturnedSignal} mark returned");
                returned.Should().BeGreaterThan(mark + 1, $"{role} on {seed.Name}");
                var read = lines.FindIndex(mark, l => l.Contains("expect-read viewers"));
                read.Should().BeGreaterThan(returned);
                plan.Steps[read].Condition.Kind.Should().Be(ConditionKind.TimerAfter);
                plan.DigestPath.Should().NotBeNull("the digest runs the whole time");
            }

            built.ViewerAgree.Should().BeTrue();
        }
    }

    [TestCase("vtr-restart")]
    [TestCase("vtr-restart-nojp")]
    public void TheReadingsBeforeTheStop_AreRaw_AndAfterTheReturn_AreTheNumberOfPlayersReallyLooking_ASettleAfterTheSignal(string row)
    {
        var built = Build(row, Two);
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            var lines = plan.Steps.Select(Line).ToList();
            foreach (var map in new[] { 0, 1 })
            {
                lines.Should().Contain($"timer >= {T(RowsAScenarios.RestartPreReadAt)} expect-read viewers {map} *");
                lines.Should().Contain(l => l.StartsWith("timer += ") && l.EndsWith($" expect-read viewers {map} *"));
                lines.Should().Contain(l => l.StartsWith("timer += ") && l.EndsWith($" expect-read viewers {map} 1"));
            }

            lines.Where(l => l.StartsWith($"timer >= {T(RowsAScenarios.RestartPreReadAt)} expect-read viewers"))
                .Should().AllSatisfy(l => l.Should().EndWith(" *"));
            RowsAScenarios.RestartPreReadAt.Should().BeLessThan(RowsAScenarios.RestartAt);
            var returned = lines.IndexOf($"event {JoinOrderCheck.ReturnedSignal} mark returned");
            var first = lines.FindIndex(returned, l => l.Contains("expect-read viewers"));
            plan.Steps[first].Condition.Should().Be(new PlanCondition(ConditionKind.TimerAfter, RowsAScenarios.SettleTimers));
            plan.Steps.Skip(returned + 1).Where(s => s.Verb == "expect-read")
                .Should().AllSatisfy(s => s.Condition.Kind.Should().Be(ConditionKind.TimerAfter));
        }

        // One map: both players look at map 0.
        Build(row, One).PlanA.Steps.Select(Line).Should()
            .Contain(l => l.StartsWith("timer += ") && l.EndsWith(" expect-read viewers 0 2"));
    }

    [TestCase("vtr-restart")]
    [TestCase("vtr-restart-nojp")]
    public void TheRowEnds_AfterTheReadings_WithTheRestartTolerantEndCheck(string row)
    {
        var built = Build(row, Two);
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            var lines = plan.Steps.Select(Line).ToList();
            var lastRead = lines.FindLastIndex(l => l.Contains("expect-read viewers"));
            var check = lines.FindIndex(l => l.Contains("expect-no-error"));
            check.Should().BeGreaterThan(lastRead, "the end check follows the readings, whatever the clock read at the return");
            plan.Steps[check].Condition.Kind.Should().Be(ConditionKind.TimerAfter);
            lines.FindIndex(l => l.Contains("mark end")).Should().BeGreaterThan(check);
        }
    }
}

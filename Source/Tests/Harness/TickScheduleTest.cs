using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class TickScheduleTest
{
    private static PlanStep S(int n, string verb, params string[] args) =>
        new(new PlanCondition(ConditionKind.TickEquals, n), verb, args);

    private static PlanStep P(string verb, params string[] args) =>
        new(new PlanCondition(ConditionKind.Playing), verb, args);

    [Test]
    public void KeepsOnlyTickStepsWithTheirFileIndex()
    {
        var schedule = new TickSchedule(new[] { P("speed", "3"), S(100, "mark", "m"), P("quit"), S(200, "quit") });

        schedule.Any.Should().BeTrue();
        var call = schedule.OnTick(1000);
        call.Skipped.Select(s => s.Index).Should().Equal(2, 4);
        new TickSchedule(new[] { P("quit") }).Any.Should().BeFalse();
    }

    [Test]
    public void OnTick_SkipsStepsThatTheTimerPassed()
    {
        var schedule = new TickSchedule(new[] { S(100, "mark", "a"), S(200, "mark", "b") });

        var first = schedule.OnTick(150);
        first.Skipped.Select(s => s.Index).Should().Equal(1);
        first.Due.Should().BeEmpty();
        var second = schedule.OnTick(200);
        second.Due.Select(s => s.Index).Should().Equal(2);
        second.Skipped.Should().BeEmpty();
    }

    [Test]
    public void OnTick_TwoStepsOfOneN_RunInFileOrder()
    {
        var schedule = new TickSchedule(new[]
        {
            S(600, "mark", "a"), S(600, "fault-state"), S(600, "mark", "b")
        });

        schedule.OnTick(600).Due.Select(s => s.Step.Verb).Should().Equal("mark", "fault-state", "mark");
    }

    [Test]
    public void OnTick_RunsEachStepOnce()
    {
        var schedule = new TickSchedule(new[] { S(600, "mark", "a") });

        schedule.OnTick(600).Due.Should().HaveCount(1);
        schedule.OnTick(600).Due.Should().BeEmpty();
    }

    [Test]
    public void OnTick_TimerGoingBack_KeepsPendingSteps()
    {
        var schedule = new TickSchedule(new[] { S(100, "mark", "a"), S(900, "mark", "b") });

        schedule.OnTick(100).Due.Select(s => s.Index).Should().Equal(1);
        schedule.OnTick(50).Due.Should().BeEmpty();
        schedule.OnTick(50).Skipped.Should().BeEmpty();
        schedule.OnTick(900).Due.Select(s => s.Index).Should().Equal(2);
        schedule.OnTick(100).Due.Should().BeEmpty();
    }

    [TestCase(600, 600, true)]
    [TestCase(601, 600, false)]
    [TestCase(0, 600, true)]
    [TestCase(7, 1, true)]
    [TestCase(600, 0, false)]
    public void SampledAt(int timer, int sample, bool expected)
    {
        TickSchedule.SampledAt(timer, sample).Should().Be(expected);
    }

    private readonly List<string> tempDirs = new();

    [TearDown]
    public void DeleteTempDirs()
    {
        foreach (var dir in tempDirs)
        {
            try { Directory.Delete(dir, true); }
            catch (IOException) { }
        }
        tempDirs.Clear();
    }

    private string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "tickschedule-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        tempDirs.Add(dir);
        return dir;
    }

    [Test]
    public void AppendBuffer_KeepsItsLinesWhenAFlushFails()
    {
        var dir = TempDir();
        var blocker = Path.Combine(dir, "blocker");
        File.WriteAllText(blocker, "x");
        var path = Path.Combine(blocker, "digest.log");
        var buffer = new AppendBuffer(path);
        buffer.Add("t=1");
        buffer.Add("t=2");

        var act = () => buffer.Flush();
        act.Should().NotThrow();
        File.Exists(path).Should().BeFalse();

        File.Delete(blocker);
        buffer.Flush();
        File.ReadAllText(path).Should().Be("t=1\nt=2\n");
    }

    [Test]
    public void AppendBuffer_KeepsItsLinesWhenThePathIsMalformed()
    {
        var dir = TempDir();
        var buffer = new AppendBuffer(Path.Combine(dir, "digest\0.log"));
        buffer.Add("t=1");

        var act = () => buffer.Flush();
        act.Should().NotThrow();

        buffer.SwitchTo(Path.Combine(dir, "good.log"));
        buffer.Add("t=2");
        buffer.Flush();
        File.Exists(Path.Combine(dir, "good.log")).Should().BeFalse("the kept line blocks the batches behind it");
    }

    [Test]
    public void AppendBuffer_SwitchTo_KeepsEachLineWithItsPath()
    {
        var dir = TempDir();
        var blocker = Path.Combine(dir, "blocker");
        File.WriteAllText(blocker, "x");
        var d1 = Path.Combine(blocker, "d1.log");
        var d2 = Path.Combine(dir, "d2.log");
        var buffer = new AppendBuffer(d1);
        buffer.Add("t=1");
        buffer.Add("t=2");
        buffer.Flush();

        buffer.SwitchTo(d2);
        buffer.Add("t=3");
        File.Delete(blocker);
        buffer.Flush();

        File.ReadAllText(d1).Should().Be("t=1\nt=2\n");
        File.ReadAllText(d2).Should().Be("t=3\n");
    }
}

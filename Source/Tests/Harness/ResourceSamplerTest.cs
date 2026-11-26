using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class ResourceSamplerTest
{
    private sealed class Stats : IProcessStats
    {
        public Func<int, ProcessStat?> Reader { get; set; } = _ => null;
        public ProcessStat? Read(int pid) => Reader(pid);
    }

    private FakeClock clock = null!;
    private Stats stats = null!;
    private ResourceSampler sampler = null!;
    private DateTime t0;

    [SetUp]
    public void SetUp()
    {
        clock = new FakeClock();
        stats = new Stats();
        sampler = new ResourceSampler(clock, stats);
        t0 = clock.UtcNow;
    }

    private double Seconds => (clock.UtcNow - t0).TotalSeconds;

    /// Polls once a minute (as the rig does) for the given minutes, then stops at the last one.
    private void RunMinutes(int minutes)
    {
        for (var m = 0; m <= minutes; m++)
        {
            sampler.Poll();
            if (m < minutes) clock.Sleep(TimeSpan.FromMinutes(1));
        }
    }

    [Test]
    public void SamplesEverySixtySeconds()
    {
        var exited = false;
        stats.Reader = _ => new ProcessStat(100, 200, 1.5);
        sampler.Track("a", 1, 10, t0, () => exited);

        sampler.Poll();
        sampler.Rows.Should().HaveCount(1);
        clock.Sleep(TimeSpan.FromSeconds(59));
        sampler.Poll().Should().BeEmpty();
        sampler.Rows.Should().HaveCount(1);
        clock.Sleep(TimeSpan.FromSeconds(1));
        sampler.Poll().Should().HaveCount(1);
        sampler.Rows.Should().HaveCount(2);
        clock.Sleep(TimeSpan.FromSeconds(60));
        sampler.Poll();
        sampler.Rows.Should().HaveCount(3);
        sampler.Rows.Select(r => (r.Utc - t0).TotalSeconds).Should().Equal(0, 60, 120);

        exited = true;
        clock.Sleep(TimeSpan.FromSeconds(60));
        sampler.Poll().Should().BeEmpty();
        sampler.Rows.Should().HaveCount(3);
    }

    [Test]
    public void ProcessRows_CarryRoleNumberAndFigures_AndDirectoriesAreSampledToo()
    {
        stats.Reader = _ => new ProcessStat(100, 200, 1.5);
        sampler.Track("b", 2, 77, t0, () => false);

        var lines = sampler.Poll(() => new[] { ("server/Saved", 5000L), ("server/history", 70L) });

        lines.Should().HaveCount(3);
        lines[0].Should().Contain(",process,b,2,77,100,200,1.5,");
        lines[1].Should().Contain(",dir,server/Saved,").And.EndWith(",5000");
        sampler.Dirs.Select(d => d.Bytes).Should().Equal(5000, 70);
    }

    [Test]
    public void Baseline_60To180AfterPlaying()
    {
        // The process starts at 0 and plays at 30 s: samples at 60, 120, 180 and 240 s are 30, 90, 150 and 210 s
        // after playing, so only 120 and 180 (90 and 150 after playing) are in 60 to 180.
        stats.Reader = _ => new ProcessStat((long)Seconds * 1000, (long)Seconds * 2000, 0);
        var p = sampler.Track("a", 1, 10, t0, () => false);
        p.PlayingUtc = t0.AddSeconds(30);

        RunMinutes(4);
        var figures = ResourceSummary.Of(sampler, t0).Processes.Single();

        figures.Baseline.Should().Be(new Medians(150_000, 300_000));
        figures.Early.Should().BeNull();
    }

    [Test]
    public void Baseline_OfTheServer_StartsAtItsStart()
    {
        stats.Reader = _ => new ProcessStat((long)Seconds, 0, 0);
        sampler.Track("server", 1, 1, t0, () => false);

        RunMinutes(4);

        ResourceSummary.Of(sampler, t0).Processes.Single().Baseline!.WorkingSet.Should().Be(120);
    }

    [Test]
    public void LongProcess_FirstAndLastTenMinutes()
    {
        stats.Reader = _ =>
        {
            var minute = (long)(Seconds / 60);
            return new ProcessStat(1000 + minute * 10, (1000 + minute * 10) * 2, 0);
        };
        var p = sampler.Track("a", 1, 10, t0, () => false);
        p.PlayingUtc = t0;
        p.FirstJoinUtc = t0.AddMinutes(5);

        RunMinutes(70);
        var figures = ResourceSummary.Of(sampler, t0).Processes.Single();

        figures.Baseline!.WorkingSet.Should().Be(1020);
        figures.Early.Should().Be(new Medians(1100, 2200)); // minutes 5 to 15
        figures.Late.Should().Be(new Medians(1650, 3300)); // minutes 60 to 70
        figures.WorkingSetRatio.Should().BeApproximately(1.5, 1e-9);
        figures.PrivateRatio.Should().BeApproximately(1.5, 1e-9);
    }

    [Test]
    public void ShortProcess_HasNoLeakFigure()
    {
        stats.Reader = _ => new ProcessStat(1000, 2000, 0);
        var p = sampler.Track("a", 1, 10, t0, () => false);
        p.PlayingUtc = t0;
        p.FirstJoinUtc = t0.AddMinutes(1);

        RunMinutes(6);
        var figures = ResourceSummary.Of(sampler, t0).Processes.Single();

        figures.Baseline.Should().NotBeNull();
        figures.Early.Should().BeNull();
        figures.Late.Should().BeNull();
        figures.WorkingSetRatio.Should().BeNull();
        figures.PrivateRatio.Should().BeNull();
    }

    [Test]
    public void LongProcess_WithoutAJoinPoint_HasNoLeakFigure()
    {
        stats.Reader = _ => new ProcessStat(1000, 2000, 0);
        sampler.Track("server", 1, 1, t0, () => false);

        RunMinutes(40);

        ResourceSummary.Of(sampler, t0).Processes.Single().Early.Should().BeNull();
    }

    [Test]
    public void BaselinesByHour()
    {
        // Two B processes in each of three hours, each living 4 minutes; the second starts 10 minutes after the first.
        var exited = new HashSet<int>();
        var level = new Dictionary<int, long>();
        stats.Reader = pid => new ProcessStat(level[pid], level[pid], 0);
        for (var hour = 0; hour < 3; hour++)
        {
            for (var k = 0; k < 2; k++)
            {
                var pid = hour * 10 + k + 1;
                level[pid] = 1000 * (hour + 1) + 200 * k;
                var p = sampler.Track("b", hour * 2 + k + 1, pid, clock.UtcNow, () => exited.Contains(pid));
                p.PlayingUtc = clock.UtcNow;
                for (var m = 0; m <= 4; m++)
                {
                    sampler.Poll();
                    clock.Sleep(TimeSpan.FromMinutes(1));
                }

                exited.Add(pid);
                clock.Sleep(TimeSpan.FromMinutes(5));
            }

            clock.Sleep(TimeSpan.FromMinutes(40)); // on to the next hour (10 + 10 + 40 minutes after the start)
        }

        var hours = ResourceSummary.Of(sampler, t0).Hours;

        hours.Select(h => (h.Role, h.Hour, h.Processes, h.Baseline.WorkingSet))
            .Should().Equal(("b", 0, 2, 1100L), ("b", 1, 2, 2100L), ("b", 2, 2, 3100L));
    }

    [Test]
    public void BaselinesByHour_AProcessStartedLateInAnHourBelongsToThatHour()
    {
        // Started 50 minutes into the run: hour 0 (floor), where rounding would put it in hour 1.
        stats.Reader = _ => new ProcessStat(5000, 5000, 0);
        clock.Sleep(TimeSpan.FromMinutes(50));
        var p = sampler.Track("b", 1, 10, clock.UtcNow, () => false);
        p.PlayingUtc = clock.UtcNow;

        RunMinutes(4);

        ResourceSummary.Of(sampler, t0).Hours.Select(h => (h.Role, h.Hour, h.Processes))
            .Should().Equal(("b", 0, 1));
    }

    [Test]
    public void MarkJoinPoint_SkipsAProcessStartedAfterItOrAlreadyGone_AndKeepsTheFirst()
    {
        var gone = false;
        var before = sampler.Track("a", 1, 10, t0, () => false);
        var exited = sampler.Track("b", 1, 11, t0, () => gone);
        var after = sampler.Track("b", 2, 12, t0.AddMinutes(5), () => false);
        gone = true;

        sampler.MarkJoinPoint(t0.AddMinutes(1));
        sampler.MarkJoinPoint(t0.AddMinutes(9));

        before.FirstJoinUtc.Should().Be(t0.AddMinutes(1));
        exited.FirstJoinUtc.Should().BeNull();
        after.FirstJoinUtc.Should().Be(t0.AddMinutes(9));
    }

    [Test]
    public void MarkPlaying_MarksTheRolesLatestProcess_AndTheFirstPlayingStays()
    {
        var first = sampler.Track("b", 1, 10, t0, () => false);
        var second = sampler.Track("b", 2, 11, t0.AddMinutes(1), () => false);
        var other = sampler.Track("a", 1, 12, t0, () => false);

        sampler.MarkPlaying("b", t0.AddMinutes(2));
        sampler.MarkPlaying("b", t0.AddMinutes(3));

        second.PlayingUtc.Should().Be(t0.AddMinutes(2));
        first.PlayingUtc.Should().BeNull();
        other.PlayingUtc.Should().BeNull();
    }

    [Test]
    public void DirectoryFigures_KeepTheLastAndTheLargest()
    {
        var sizes = new Queue<long>(new long[] { 10, 50, 30 });
        for (var i = 0; i < 3; i++)
        {
            var size = sizes.Dequeue();
            sampler.Poll(() => new[] { ("server/Saved", size) });
            clock.Sleep(TimeSpan.FromMinutes(1));
        }

        ResourceSummary.Of(sampler, t0).Dirs.Should().Equal(new DirFigure("server/Saved", 30, 50));
    }

    /// Kills the mutant that returns the block without its DirHours: the soak's Saved and history columns read them.
    [Test]
    public void DirectoryHours_GiveTheLastSampleOfEachHourOfTheRun()
    {
        var saved = new Queue<long>(new long[] { 10, 20, 30, 40, 50 });
        for (var i = 0; i < 5; i++)
        {
            var size = saved.Dequeue();
            sampler.Poll(() => new[] { ("server/Saved", size), ("server/history", size * 2) });
            clock.Sleep(TimeSpan.FromMinutes(i == 2 ? 58 : 1));
        }

        // Samples at minutes 0, 1, 2 (hour 0), 60 and 61 (hour 1).
        ResourceSummary.Of(sampler, t0).DirHours.Should().Equal(
            new DirHour("server/Saved", 0, 30), new DirHour("server/Saved", 1, 50),
            new DirHour("server/history", 0, 60), new DirHour("server/history", 1, 100));
    }
}

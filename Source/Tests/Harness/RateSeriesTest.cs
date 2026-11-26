using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class RateSeriesTest
{
    private static readonly DateTime T0 = new(2026, 11, 17, 3, 0, 0, DateTimeKind.Utc);

    private static HarnessEvent Maps(double seconds, int timer, params MapReading[] maps) =>
        HarnessEvent.Create(T0.AddSeconds(seconds), MapsLine.EventName, MapsLine.Fields(timer, maps));

    private static RateWindow Single(params HarnessEvent[] events)
    {
        var windows = RateSeries.Of("A", events);
        windows.Should().ContainSingle();
        return windows[0];
    }

    [Test]
    public void TimerRate()
    {
        var w = Single(Maps(0, 600, new MapReading(0, 600, 1, 1)), Maps(10.5, 1200, new MapReading(0, 1200, 1, 1)));
        Math.Round(w.TimerPerSecond, 2).Should().Be(57.14);
        w.Role.Should().Be("A");
        w.MapId.Should().Be(0);
    }

    [Test]
    public void FixedRate_TwoPercent()
    {
        var within = Single(Maps(0, 600, new MapReading(0, 0, 2, 3)), Maps(10, 1200, new MapReading(0, 1800, 2, 3)));
        within.WithinRate.Should().BeTrue();
        within.MapPerTimer.Should().BeApproximately(3.0, 1e-9);

        var over = Single(Maps(0, 600, new MapReading(0, 0, 2, 3)), Maps(10, 1200, new MapReading(0, 1860, 2, 3)));
        over.WithinRate.Should().BeFalse();
    }

    [Test]
    public void Superfast_SixToTwelve()
    {
        var w = Single(Maps(0, 600, new MapReading(0, 0, 3, 6)), Maps(10, 1200, new MapReading(0, 5400, 3, 6)));
        w.RateLow.Should().Be(6);
        w.RateHigh.Should().Be(12);
        w.WithinRate.Should().BeTrue();

        var slow = Single(Maps(0, 600, new MapReading(0, 0, 3, 6)), Maps(10, 1200, new MapReading(0, 3000, 3, 6)));
        slow.WithinRate.Should().BeFalse();
    }

    [Test]
    public void SpeedChange_MarksMixed()
    {
        var w = Single(Maps(0, 600, new MapReading(0, 0, 3, 6)), Maps(10, 1200, new MapReading(0, 4000, 1, 1)));
        w.Mixed.Should().BeTrue();
        w.WithinRate.Should().BeNull();
    }

    [Test]
    public void RateFlip_MarksMixed()
    {
        var w = Single(Maps(0, 600, new MapReading(0, 0, 3, 6)), Maps(10, 1200, new MapReading(0, 6000, 3, 12)));
        w.Mixed.Should().BeTrue();
        w.WithinRate.Should().BeNull();
    }

    [Test]
    public void StopInside_MarksHoldsStop()
    {
        var stop = HarnessEvent.Create(T0.AddSeconds(6), "stop", ("timer", "900"), ("seconds", "3.00"),
            ("longevent", "0"));
        var w = Single(Maps(0, 600, new MapReading(0, 0, 1, 1)), stop, Maps(10, 1200, new MapReading(0, 600, 1, 1)));
        w.HoldsStop.Should().BeTrue();

        Single(Maps(0, 600, new MapReading(0, 0, 1, 1)), Maps(10, 1200, new MapReading(0, 600, 1, 1)))
            .HoldsStop.Should().BeFalse();
    }

    [Test]
    public void PausedMap_IsNotJudged()
    {
        var w = Single(Maps(0, 600, new MapReading(0, 50, 0, 0)), Maps(10, 1200, new MapReading(0, 50, 0, 0)));
        w.WithinRate.Should().BeNull();
    }

    [Test]
    public void EachMapHasItsOwnWindows()
    {
        var windows = RateSeries.Of("B", new[]
        {
            Maps(0, 600, new MapReading(0, 0, 1, 1), new MapReading(1, 0, 0, 0)),
            Maps(10, 1200, new MapReading(0, 600, 1, 1), new MapReading(1, 0, 0, 0)),
        });
        windows.Select(w => w.MapId).Should().Equal(0, 1);
    }
}

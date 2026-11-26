using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class TickTimesTest
{
    [Test]
    public void NoTick_GivesNoLine()
    {
        Assert.That(new TickTimes().TakeLine(), Is.Null);
    }

    [Test]
    public void OneWorldAndOneMap()
    {
        var t = new TickTimes();
        t.BeginTimerTick();
        t.AddTickable(-1, 0.5);
        t.AddTickable(0, 3.0);
        t.AddMapParts(0, true, 0.2, 2.0);
        t.AddTimerTick(100, 5.0);
        t.BeginTimerTick();
        t.AddTickable(-1, 0.5);
        t.AddTickable(0, 2.0);
        t.AddMapParts(0, true, 0.1, 1.0);
        t.AddTickable(0, 1.0);
        t.AddMapParts(0, false, 0.1, 0.5);
        t.AddTimerTick(101, 4.0);
        Assert.That(t.TakeLine(), Is.EqualTo("MpTiming ticks from timer 100 to 102: timer ticks 2, 9 ms; " +
            "world 1 ms, ticks 2; map 0 6 ms, ticks 3, viewed ticks 2, path wait 0 ms, tick lists 4 ms; other 2 ms."));
    }

    [Test]
    public void PartsOutsideATimerTick_AreIgnored()
    {
        var t = new TickTimes();
        t.AddTickable(0, 5.0);
        t.AddMapParts(0, true, 5.0, 5.0);
        t.BeginTimerTick();
        t.AddTickable(-1, 1.0);
        t.AddTimerTick(100, 2.0);
        Assert.That(t.TakeLine(), Is.EqualTo("MpTiming ticks from timer 100 to 101: timer ticks 1, 2 ms; " +
            "world 1 ms, ticks 1; no map; other 1 ms."));
    }

    [Test]
    public void TakeLine_Resets()
    {
        var t = new TickTimes();
        t.BeginTimerTick();
        t.AddTimerTick(1, 1.0);
        Assert.That(t.TakeLine(), Is.Not.Null);
        Assert.That(t.TakeLine(), Is.Null);
    }

    [Test]
    public void MapsAreInIdOrder()
    {
        var t = new TickTimes();
        t.BeginTimerTick();
        t.AddTickable(5, 1.0);
        t.AddTickable(2, 1.0);
        t.AddTimerTick(1, 3.0);
        var line = t.TakeLine()!;
        Assert.That(line.IndexOf("map 2 ", StringComparison.Ordinal), Is.GreaterThan(-1));
        Assert.That(line.IndexOf("map 2 ", StringComparison.Ordinal),
            Is.LessThan(line.IndexOf("map 5 ", StringComparison.Ordinal)));
    }

    [Test]
    public void MoreThanSixteenMaps_AreSummed()
    {
        var t = new TickTimes();
        t.BeginTimerTick();
        for (var i = 0; i < 18; i++) t.AddTickable(i, 1.0);
        t.AddTimerTick(1, 20.0);
        var line = t.TakeLine()!;
        Assert.That(line, Does.Contain("map 15 1 ms"));
        Assert.That(line, Does.Not.Contain("map 16 "));
        Assert.That(line, Does.Contain("; 2 more maps 2 ms; other "));
    }

    [Test]
    public void NoMap_SaysNoMap()
    {
        var t = new TickTimes();
        t.BeginTimerTick();
        t.AddTickable(-1, 1.0);
        t.AddTimerTick(1, 2.0);
        Assert.That(t.TakeLine(), Does.Contain("; no map; other "));
    }

    [Test]
    public void OtherIsNeverNegative()
    {
        var t = new TickTimes();
        t.BeginTimerTick();
        t.AddTickable(-1, 1.6);
        t.AddTimerTick(1, 1.0);
        Assert.That(t.TakeLine(), Does.EndWith("other 0 ms."));
    }

    [Test]
    public void Reset_ClearsEverything()
    {
        var t = new TickTimes();
        t.BeginTimerTick();
        t.AddTickable(0, 1.0);
        t.AddTimerTick(1, 2.0);
        t.Reset();
        Assert.That(t.TakeLine(), Is.Null);

        t.BeginTimerTick();
        t.Reset();
        t.AddTickable(0, 1.0);
        t.BeginTimerTick();
        t.AddTimerTick(5, 1.0);
        Assert.That(t.TakeLine(), Does.Contain("no map"));
    }
}

using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class PhaseTimesTest
{
    [Test]
    public void Add_KeepsTheOrder_AndTotalIsTheSum()
    {
        var times = new PhaseTimes();
        times.Add("save", 1200.4);
        times.Add("encode", 300.6);
        Assert.That(times.Phases.Select(p => p.Key), Is.EqualTo(new[] { "save", "encode" }));
        Assert.That(times.TotalMs, Is.EqualTo(1501.0).Within(1e-9));
    }

    [Test]
    public void Lap_RecordsTheTimeSinceTheStart_AndReturnsTheNewStart()
    {
        var times = new PhaseTimes();
        var s = TimingClock.Timestamp();
        var n = times.Lap("x", s);
        Assert.That(n, Is.GreaterThanOrEqualTo(s));
        Assert.That(times.Phases, Has.Count.EqualTo(1));
        Assert.That(times.Phases[0].Key, Is.EqualTo("x"));
        Assert.That(times.Phases[0].Value, Is.GreaterThanOrEqualTo(0));
    }
}

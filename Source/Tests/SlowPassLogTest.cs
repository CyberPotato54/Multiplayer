using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class SlowPassLogTest
{
    [Test]
    public void PassOfFiftyMsOrLess_LogsNothing()
    {
        var log = new SlowPassLog();
        Assert.That(log.Observe(50.0, 0), Is.Null);
        Assert.That(log.Observe(10, 5), Is.Null);
    }

    [Test]
    public void SlowPass_LogsAtOnce_ThenAtMostOnceASecond_WithTheCount()
    {
        var log = new SlowPassLog();
        Assert.That(log.Observe(80.4, 0),
            Is.EqualTo("Timing: a server loop pass took 80 ms (passes over 50 ms since the last such line: 1)."));
        Assert.That(log.Observe(70, 200), Is.Null);
        Assert.That(log.Observe(60, 900), Is.Null);
        Assert.That(log.Observe(90, 1000),
            Is.EqualTo("Timing: a server loop pass took 90 ms (passes over 50 ms since the last such line: 3)."));
    }
}

using System.Diagnostics;
using System.Globalization;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class TimingClockTest
{
    [Test]
    public void Ms_ConvertsStopwatchTicks() =>
        Assert.That(TimingClock.Ms(0, Stopwatch.Frequency), Is.EqualTo(1000.0).Within(1e-9));

    [Test]
    public void NowMs_NeverGoesBack()
    {
        var first = TimingClock.NowMs();
        Assert.That(TimingClock.NowMs(), Is.GreaterThanOrEqualTo(first));
    }

    [Test]
    public void WholeMs_RoundsHalfAwayFromZero()
    {
        Assert.That(TimingClock.WholeMs(2.5), Is.EqualTo("3"));
        Assert.That(TimingClock.WholeMs(1200.4), Is.EqualTo("1200"));
        Assert.That(TimingClock.WholeMs(0.49), Is.EqualTo("0"));
    }

    [Test]
    public void WholeMs_IgnoresTheCulture()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NegativeSign = "~";
            CultureInfo.CurrentCulture = culture;
            Assert.That(TimingClock.WholeMs(-2.5), Is.EqualTo("-3"));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }
}

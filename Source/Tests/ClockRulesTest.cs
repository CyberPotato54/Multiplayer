using Multiplayer.Common.Presence;

namespace Tests;

[TestFixture]
public class ClockRulesTest
{
    [TestCase(0L, 1)]
    [TestCase(59999L, 1)]
    [TestCase(60000L, 2)]
    [TestCase(-5L, 1)]
    public void DayOf_StartsAtOne(long ticks, int day) => Assert.That(ClockRules.DayOf(ticks), Is.EqualTo(day));

    [Test]
    public void Offset_IsWholeDaysTowardZero()
    {
        Assert.That(ClockRules.Offset(0, 59999), Is.EqualTo(0));
        Assert.That(ClockRules.Offset(59999, 0), Is.EqualTo(0));
        Assert.That(ClockRules.Offset(0, 180000), Is.EqualTo(3));
        Assert.That(ClockRules.Offset(120000, 0), Is.EqualTo(-2));
    }

    [Test]
    public void ClockText_UsesThePluralWords()
    {
        Assert.That(ClockRules.ClockText(0, 100), Is.EqualTo("same day"));
        Assert.That(ClockRules.ClockText(0, 60000), Is.EqualTo("1 day ahead"));
        Assert.That(ClockRules.ClockText(0, 180000), Is.EqualTo("3 days ahead"));
        Assert.That(ClockRules.ClockText(60000, 0), Is.EqualTo("1 day behind"));
        Assert.That(ClockRules.ClockText(240000, 60000), Is.EqualTo("3 days behind"));
    }

    [Test]
    public void NegativeTicks_DoNotThrow()
    {
        Assert.DoesNotThrow(() => ClockRules.ClockText(-1, -99999999));
        Assert.That(ClockRules.ClockText(-1, -99999999), Is.EqualTo("same day"));
        Assert.That(ClockRules.Offset(long.MinValue, long.MaxValue), Is.GreaterThan(0));
    }
}

using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>The tick of the daily repair of a colony's ritual obligations (v0.1.3, IDEO-4).</summary>
[TestFixture]
public class RitualRepairRuleTest
{
    [TestCase(30000)]
    [TestCase(90000)]
    [TestCase(30000 + 60000 * 100)]
    public void TheRepairTick_IsTheMiddleOfEachDay(int mapTicks) =>
        Assert.That(RitualRepairRule.IsRepairTick(mapTicks), Is.True);

    [TestCase(0)]
    [TestCase(-30000)]
    [TestCase(1)]
    [TestCase(29999)]
    [TestCase(30001)]
    [TestCase(60000)]
    public void AnyOtherTick_IsNotARepairTick(int mapTicks) =>
        Assert.That(RitualRepairRule.IsRepairTick(mapTicks), Is.False);

    [Test]
    public void OneTickPerDay_AndTheConstantsAgree()
    {
        var repairs = Enumerable.Range(1, RitualRepairRule.DayTicks * 3).Count(RitualRepairRule.IsRepairTick);
        Assert.That(repairs, Is.EqualTo(3));
        Assert.That(RitualRepairRule.DayTicks, Is.EqualTo(60000));
        Assert.That(RitualRepairRule.RepairOffset, Is.EqualTo(30000));
    }
}

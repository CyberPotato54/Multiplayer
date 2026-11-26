using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ResyncBudgetTest
{
    [Test]
    public void ThreeUses20MinutesApart_TheFourthIsCap()
    {
        var b = new ResyncBudget();
        Assert.That(b.TryConsume(0), Is.True);
        Assert.That(b.TryConsume(1200), Is.True);
        Assert.That(b.TryConsume(2400), Is.True);
        Assert.That(b.Used, Is.EqualTo(3));
        Assert.That(b.Check(3600), Is.EqualTo(ResyncStop.Cap));
        Assert.That(b.TryConsume(3600), Is.False);
        Assert.That(b.Used, Is.EqualTo(3));
    }

    [Test]
    public void CheckAt599SecondsAfterAUse_IsQuickRepeat()
    {
        var b = new ResyncBudget();
        b.TryConsume(100);
        Assert.That(b.Check(699), Is.EqualTo(ResyncStop.QuickRepeat));
    }

    // M5 of the hardening review (P3 T17 minor 2): when both rules apply, Check gives Cap, the final one.
    [Test]
    public void ThirdUseThenACheckInsideTheQuickRepeatWindow_IsCap()
    {
        var b = new ResyncBudget();
        b.TryConsume(0);
        b.TryConsume(1200);
        b.TryConsume(2400);
        Assert.That(b.Check(2401), Is.EqualTo(ResyncStop.Cap));
    }

    [Test]
    public void CheckAt600SecondsAfterAUse_IsAllowed()
    {
        var b = new ResyncBudget();
        b.TryConsume(100);
        Assert.That(b.Check(700), Is.EqualTo(ResyncStop.None));
    }

    [Test]
    public void AStopIsFinal()
    {
        var b = new ResyncBudget();
        b.TryConsume(0);
        Assert.That(b.Check(10), Is.EqualTo(ResyncStop.QuickRepeat));
        Assert.That(b.Check(86400), Is.EqualTo(ResyncStop.QuickRepeat));
        Assert.That(b.TryConsume(86400), Is.False);
    }

    [Test]
    public void CheckAloneTakesNothing()
    {
        var b = new ResyncBudget();
        Assert.That(b.Check(0), Is.EqualTo(ResyncStop.None));
        Assert.That(b.Check(1), Is.EqualTo(ResyncStop.None));
        Assert.That(b.Used, Is.EqualTo(0));
    }
}

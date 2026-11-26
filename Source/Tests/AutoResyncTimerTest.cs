using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class AutoResyncTimerTest
{
    [TestCase(false, true, true)]
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    public void Inactive_ForHosted_NotDesynced_OrOff(bool standalone, bool desynced, bool enabled)
    {
        var t = new AutoResyncTimer(standalone, desynced, enabled, new ResyncBudget(), 0);
        foreach (var now in new double[] { 0, 5, 16, 100, 1000 })
            Assert.That(t.Update(now, true), Is.EqualTo(AutoResyncStep.Inactive));
    }

    [Test]
    public void WaitsForTheFiles()
    {
        var t = new AutoResyncTimer(true, true, true, new ResyncBudget(), 0);
        Assert.That(t.Update(1, false), Is.EqualTo(AutoResyncStep.WaitingForFiles));
        Assert.That(t.Update(14.9, false), Is.EqualTo(AutoResyncStep.WaitingForFiles));
        Assert.That(t.Update(15, true), Is.EqualTo(AutoResyncStep.Counting));
    }

    [Test]
    public void WaitsAtMost15Seconds()
    {
        var t = new AutoResyncTimer(true, true, true, new ResyncBudget(), 100);
        Assert.That(t.Update(114.9, false), Is.EqualTo(AutoResyncStep.WaitingForFiles));
        Assert.That(t.Update(115, false), Is.EqualTo(AutoResyncStep.Counting));
        Assert.That(t.SecondsLeft, Is.EqualTo(10));
    }

    [Test]
    public void CountsTenSeconds_FiresOnce_ThenDone()
    {
        var budget = new ResyncBudget();
        var t = new AutoResyncTimer(true, true, true, budget, 0);
        // M5 of the hardening review (P3 T17 minor 3): one Update per second, the first at t = 2 starting the count.
        for (var i = 0; i < 10; i++)
        {
            Assert.That(t.Update(2 + i, true), Is.EqualTo(AutoResyncStep.Counting));
            Assert.That(t.SecondsLeft, Is.EqualTo(10 - i));
        }

        Assert.That(t.Update(12, true), Is.EqualTo(AutoResyncStep.Fire));
        Assert.That(budget.Used, Is.EqualTo(1));
        Assert.That(t.Update(13, true), Is.EqualTo(AutoResyncStep.Done));
        Assert.That(t.Update(30, true), Is.EqualTo(AutoResyncStep.Done));
        Assert.That(budget.Used, Is.EqualTo(1));
    }

    [Test]
    public void Cancel_WhileWaitingOrCounting_IsDone_AndTakesNothing()
    {
        var budget = new ResyncBudget();
        var waiting = new AutoResyncTimer(true, true, true, budget, 0);
        waiting.Update(1, false);
        waiting.Cancel();
        Assert.That(waiting.Update(50, true), Is.EqualTo(AutoResyncStep.Done));
        Assert.That(waiting.StopReason, Is.EqualTo(ResyncStop.None));

        var counting = new AutoResyncTimer(true, true, true, budget, 0);
        counting.Update(1, true);
        counting.Cancel();
        Assert.That(counting.Update(50, true), Is.EqualTo(AutoResyncStep.Done));
        Assert.That(counting.StopReason, Is.EqualTo(ResyncStop.None));
        Assert.That(budget.Used, Is.EqualTo(0));
    }

    [Test]
    public void RefusingBudget_IsDoneWithTheReason_NeverFire()
    {
        var budget = new ResyncBudget();
        budget.TryConsume(0);
        var t = new AutoResyncTimer(true, true, true, budget, 100);
        Assert.That(t.Update(101, true), Is.EqualTo(AutoResyncStep.Done));
        Assert.That(t.StopReason, Is.EqualTo(ResyncStop.QuickRepeat));
        Assert.That(t.Update(500, true), Is.EqualTo(AutoResyncStep.Done));
        Assert.That(budget.Used, Is.EqualTo(1));
    }
}

using Multiplayer.Common.Presence;

namespace Tests;

[TestFixture]
public class ViewRetryTest
{
    [Test]
    public void NotMine_WithAMapOwnedWithinTheWindow_Retries()
    {
        Assert.That(ViewRetry.ShouldRetry(ViewSkip.NotMine, 5, true), Is.True);
        Assert.That(ViewRetry.ShouldRetry(ViewSkip.NotMine, 60, true), Is.True);
    }

    [TestCase(ViewSkip.Old)]
    [TestCase(ViewSkip.Gone)]
    [TestCase(ViewSkip.Bad)]
    [TestCase(ViewSkip.None)]
    public void AnyOtherReason_DoesNotRetry(ViewSkip reason) =>
        Assert.That(ViewRetry.ShouldRetry(reason, 5, true), Is.False);

    [Test]
    public void ATimeout_OrNoMapYet_DoesNotRetry()
    {
        Assert.That(ViewRetry.ShouldRetry(ViewSkip.NotMine, 60.5, true), Is.False);
        Assert.That(ViewRetry.ShouldRetry(ViewSkip.NotMine, 5, false), Is.False);
    }

    [Test]
    public void TheRetryRunsOnce_AndASecondOneDoesNot()
    {
        var gate = new ViewRetry();
        gate.Restored(ViewSkip.NotMine, 100f);
        Assert.That(gate.TryRun(110f, true), Is.True);
        Assert.That(gate.TryRun(111f, true), Is.False);
    }

    [Test]
    public void ARestoreThatEndedAnyOtherWay_NeverArms()
    {
        var gate = new ViewRetry();
        foreach (var reason in new[] { ViewSkip.None, ViewSkip.Old, ViewSkip.Gone, ViewSkip.Bad })
        {
            gate.Restored(reason, 100f);
            Assert.That(gate.SuppressesWrites(101f), Is.False);
            Assert.That(gate.TryRun(101f, true), Is.False);
        }
    }

    [Test]
    public void WhileArmed_NothingIsWritten_AndAfterTheRetryOrTheTimeoutTheSamplerResumes()
    {
        var gate = new ViewRetry();
        Assert.That(gate.SuppressesWrites(0f), Is.False);
        gate.Restored(ViewSkip.NotMine, 100f);
        Assert.That(gate.SuppressesWrites(100f), Is.True);
        Assert.That(gate.SuppressesWrites(159f), Is.True);
        Assert.That(gate.TryRun(120f, false), Is.False, "no colony yet: stays armed");
        Assert.That(gate.SuppressesWrites(121f), Is.True);
        Assert.That(gate.TryRun(130f, true), Is.True);
        Assert.That(gate.SuppressesWrites(131f), Is.False);

        gate.Restored(ViewSkip.NotMine, 200f);
        Assert.That(gate.SuppressesWrites(261f), Is.False, "timed out");
        Assert.That(gate.TryRun(261f, true), Is.False);
    }

    [Test]
    public void ANewJoin_CancelsTheArming()
    {
        var gate = new ViewRetry();
        gate.Restored(ViewSkip.NotMine, 100f);
        gate.Cancel();
        Assert.That(gate.SuppressesWrites(101f), Is.False);
        Assert.That(gate.TryRun(101f, true), Is.False);
    }
}

using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class CatchUpPolicyTest
{
    [TestCase(300, true, false, false, false)]
    [TestCase(301, true, false, false, true)]
    [TestCase(5000, false, false, false, false)]
    [TestCase(5000, true, true, false, false)]
    [TestCase(5000, true, false, true, false)]
    public void ShouldStart_Only_Above300_OnStandalone(int behind, bool standalone, bool replay, bool simulating,
        bool expected)
    {
        Assert.That(CatchUpPolicy.ShouldStart(standalone, replay, simulating, behind, 10f, null), Is.EqualTo(expected));
    }

    [Test]
    public void ShouldStart_WaitsSixtySecondsAfterACancel()
    {
        Assert.That(CatchUpPolicy.ShouldStart(true, false, false, 1000, 159.9f, 100f), Is.False);
        Assert.That(CatchUpPolicy.ShouldStart(true, false, false, 1000, 160f, 100f), Is.True);
    }

    [TestCase(true, false, true, true, true)]
    [TestCase(false, false, true, true, false)]
    [TestCase(true, true, true, true, false)]
    [TestCase(true, false, false, true, false)]
    [TestCase(true, false, true, false, false)]
    public void LeaveForJoinPoint_Rows(bool standalone, bool replay, bool self, bool inCatchUp, bool expected)
    {
        Assert.That(CatchUpPolicy.LeaveForJoinPoint(standalone, replay, self, inCatchUp), Is.EqualTo(expected));
    }
}

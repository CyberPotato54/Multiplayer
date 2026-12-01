using Multiplayer.Common;

namespace Tests;

/// <summary>BIO-5: when a newborn's naming deadline counts as passed.</summary>
[TestFixture]
public class BabyNamingRuleTest
{
    [TestCase(-1, 1000, false, TestName = "NoPendingNaming")]
    [TestCase(0, 0, false, TestName = "DeadlineZero_AtTickZero")]
    [TestCase(0, 1, true, TestName = "DeadlineZero_OneTickLater")]
    [TestCase(999, 1000, true, TestName = "OneTickPast")]
    [TestCase(1000, 1000, false, TestName = "TheDeadlineTickItself_StillAllowsNaming")]
    [TestCase(1001, 1000, false, TestName = "DeadlineAhead")]
    [TestCase(int.MaxValue, 5, false, TestName = "FarAhead")]
    public void IsDue(int deadline, int ticksGame, bool expected) =>
        Assert.That(BabyNamingRule.IsDue(deadline, ticksGame), Is.EqualTo(expected));
}

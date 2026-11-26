using Multiplayer.Common.Multifaction;

namespace Tests;

// Addendum 3.4 "How the maps take one rate" (Task 21): a map in a visit link group ticks at the lowest of its own rate
// and the other maps' own rates. A map in no group keeps the rate it has today.
[TestFixture]
public class GroupRateTest
{
    [Test]
    public void NoOthers_ReturnsOwn()
    {
        Assert.That(VisitLinkRules.GroupRate(3f, []), Is.EqualTo(3f));
        Assert.That(VisitLinkRules.GroupRate(0f, []), Is.EqualTo(0f));
        Assert.That(VisitLinkRules.GroupRate(12f, []), Is.EqualTo(12f));
    }

    [Test]
    public void Others_ReturnsTheLowest()
    {
        Assert.That(VisitLinkRules.GroupRate(3f, [1f, 6f]), Is.EqualTo(1f));
        Assert.That(VisitLinkRules.GroupRate(3f, [6f, 1f]), Is.EqualTo(1f));

        // The own rate is the lowest.
        Assert.That(VisitLinkRules.GroupRate(1f, [3f, 6f]), Is.EqualTo(1f));
    }

    [Test]
    public void OtherNegative_IsClampedToZero()
    {
        Assert.That(VisitLinkRules.GroupRate(3f, [-1f]), Is.EqualTo(0f));
        Assert.That(VisitLinkRules.GroupRate(3f, [6f, -1f]), Is.EqualTo(0f));
    }

    // Today's result for an unknown speed byte is -1, and the group leaves the map's own value as it is.
    [Test]
    public void OwnNegative_StaysNegative()
    {
        Assert.That(VisitLinkRules.GroupRate(-1f, [3f]), Is.EqualTo(-1f));
        Assert.That(VisitLinkRules.GroupRate(-1f, [-1f]), Is.EqualTo(-1f));
    }

    [Test]
    public void OtherPaused_GivesZero()
    {
        Assert.That(VisitLinkRules.GroupRate(3f, [0f]), Is.EqualTo(0f));
        Assert.That(VisitLinkRules.GroupRate(15f, [6f, 0f, 1f]), Is.EqualTo(0f));
    }
}

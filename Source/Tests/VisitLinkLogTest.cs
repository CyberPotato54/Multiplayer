using Multiplayer.Common.Multifaction;

namespace Tests;

// The exact texts of the client log lines VL1 to VL6 (addendum 3.10), which the rig and the owner read.
[TestFixture]
public class VisitLinkLogTest
{
    [Test]
    public void Texts_AreExact()
    {
        Assert.That(VisitLinkLog.Started(12, 7, [3, 5], 1),
            Is.EqualTo("VL1 link started host=12 visitors=7 homes=3,5 speed=1"));
        Assert.That(VisitLinkLog.Ended(12, 7, "visitors left", 840),
            Is.EqualTo("VL2 link ended host=12 visitors=7 reason=visitors left ran=840"));
        Assert.That(VisitLinkLog.Suspended(5), Is.EqualTo("VL3 link suspended map=5"));
        Assert.That(VisitLinkLog.Resumed(5), Is.EqualTo("VL4 link resumed map=5"));
        Assert.That(VisitLinkLog.SpeedsDiffered(1, [3, 5]),
            Is.EqualTo("VL5 desired speeds differed in a group, set to 1 maps=3,5"));
        Assert.That(VisitLinkLog.SenderNotInPair,
            Is.EqualTo("VL6 sender not in pair for EndLink, KeepLink or LinkAgain"));
    }

    // An empty id list is written as '-', as the rig's link line writes one.
    [Test]
    public void EmptyIdLists_AreADash()
    {
        Assert.That(VisitLinkLog.Started(12, 7, [], 0), Is.EqualTo("VL1 link started host=12 visitors=7 homes=- speed=0"));
        Assert.That(VisitLinkLog.SpeedsDiffered(2, []),
            Is.EqualTo("VL5 desired speeds differed in a group, set to 2 maps=-"));
    }
}

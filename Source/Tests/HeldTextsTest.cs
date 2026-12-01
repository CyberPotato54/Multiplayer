using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class HeldTextsTest
{
    [Test]
    public void TheTip_NamesTheColony_AndSaysWhoCanRelease()
    {
        var tip = HeldTexts.Tip("Ben's colony");
        Assert.That(tip, Does.Contain("the players of Ben's colony are away"));
        Assert.That(tip, Does.Contain("until they play again or an admin releases the colony"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void WithoutAName_TheTipSaysThisColony(string? name) =>
        Assert.That(HeldTexts.Tip(name), Does.Contain("the players of this colony are away"));

    [Test]
    public void TheTip_TrimsTheName() =>
        Assert.That(HeldTexts.Tip("  Cid  "), Does.Contain("players of Cid are away"));

    [Test]
    public void TheTip_HasNoEmDash() => Assert.That(HeldTexts.Tip("x"), Does.Not.Contain("—"));
}

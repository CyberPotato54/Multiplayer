using Multiplayer.Common;
using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class MonolithGateTest
{
    private static readonly int[] Real = [11, 12];

    [Test]
    public void TheOwnerPasses() => Assert.That(MonolithGate.Allows(11, 11, Real), Is.True);

    [Test]
    public void AnotherRealFactionIsRefused() => Assert.That(MonolithGate.Allows(11, 12, Real), Is.False);

    [Test]
    public void AnUnsetIssuerIsRefused() => Assert.That(MonolithGate.Allows(11, ScheduledCommand.NoFaction, Real), Is.False);

    [Test]
    public void NoOwnerRefusesEveryone()
    {
        Assert.That(MonolithGate.Allows(null, 11, Real), Is.False);
        Assert.That(MonolithGate.Allows(null, ScheduledCommand.NoFaction, Real), Is.False);
    }

    [Test]
    public void AnOwnerThatIsNotARealPlayerFactionIsRefused()
    {
        Assert.That(MonolithGate.Allows(13, 13, Real), Is.False);
        Assert.That(MonolithGate.Allows(11, 11, Array.Empty<int>()), Is.False);
    }

    [Test]
    public void TheTextsHoldNoEmDashAndNameTheOwner()
    {
        foreach (var text in new[] { MonolithTexts.NotYourMonolith, MonolithTexts.NoMonolith, MonolithTexts.Subject })
        {
            Assert.That(text, Does.Not.Contain("—"));
            Assert.That(text, Is.Not.Empty);
        }

        Assert.That(MonolithTexts.NotYourMonolith, Does.Contain("owns the void monolith"));
        Assert.That(MonolithTexts.Subject, Is.EqualTo("Void monolith"));
    }
}

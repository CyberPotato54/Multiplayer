using Multiplayer.Common;

namespace Tests;

// After a load the client ticks every tickable once to initialise its caches. A tickable that does not run (rate 0:
// a paused map, a held map, a map under a pausing session) must not simulate that tick, or a held colony moves at every
// join point while its owner is away. The rule is the one TickPatch.DoTick applies to a timer tick.
[TestFixture]
public class LoadTickPolicyTest
{
    [Test]
    public void ARateOfZeroTakesNoTick() => Assert.That(LoadTickPolicy.TicksAfterLoad(0f), Is.False);

    [TestCase(1f)]
    [TestCase(3f)]
    [TestCase(6f)]
    [TestCase(12f)]
    [TestCase(15f)]
    public void ARunningRateTakesTheTick(float rate) => Assert.That(LoadTickPolicy.TicksAfterLoad(rate), Is.True);
}

using Multiplayer.Common;

namespace Tests;

// When a spawned pawn's tick stamps are rebased, and by how much. The fork rebases on the way through the world and, since
// v0.1.3, on a direct map-to-map move (portal, skip, gravship). TimestampFixerWiringTest checks the client uses the rule.
[TestFixture]
public class StampRebaseRuleTest
{
    [Test]
    public void ARespawnAfterLoad_IsNeverRebased()
    {
        Assert.That(StampRebaseRule.Decide(true, true, 3, 4, true), Is.EqualTo(StampLeg.None));
        Assert.That(StampRebaseRule.Decide(true, false, 3, 4, true), Is.EqualTo(StampLeg.None));
    }

    [Test]
    public void ANeverDespawnedPawn_IsNotRebased()
    {
        Assert.That(StampRebaseRule.Decide(false, false, -1, 4, true), Is.EqualTo(StampLeg.None));
    }

    [Test]
    public void ASpawnOnTheMapItLeft_IsNotRebased()
    {
        Assert.That(StampRebaseRule.Decide(false, false, 4, 4, true), Is.EqualTo(StampLeg.None));
    }

    [Test]
    public void WhenTheOldMapIsGone_NothingIsRebased()
    {
        Assert.That(StampRebaseRule.Decide(false, false, 3, 4, false), Is.EqualTo(StampLeg.None));
    }

    [Test]
    public void ADifferentLiveMap_IsRebasedFromThatMap()
    {
        Assert.That(StampRebaseRule.Decide(false, false, 3, 4, true), Is.EqualTo(StampLeg.FromMap));
    }

    [Test]
    public void APawnTakenOutOfTheWorld_IsRebasedFromTheWorld_EvenWithAStaleLastMap()
    {
        Assert.That(StampRebaseRule.Decide(false, true, -1, 4, true), Is.EqualTo(StampLeg.FromWorld));
        Assert.That(StampRebaseRule.Decide(false, true, 3, 4, true), Is.EqualTo(StampLeg.FromWorld),
            "one leg only, or the pawn is shifted twice");
        Assert.That(StampRebaseRule.Decide(false, true, 3, 3, true), Is.EqualTo(StampLeg.FromWorld));
    }

    [Test]
    public void APawnMovingToAMapFiveThousandTicksBehind_GetsItsCooldownShiftedByThatGap()
    {
        const int pocketTicks = 105_000, sourceTicks = 100_000; // the pocket ran 5,000 ahead
        var cooldownEnd = pocketTicks + 2_000;

        var shifted = TimestampShift.Apply(cooldownEnd, StampRebaseRule.Offset(pocketTicks, sourceTicks),
            TimestampShift.CooldownFirstStamp);

        Assert.That(shifted, Is.EqualTo(cooldownEnd - 5_000));
        Assert.That(shifted - sourceTicks, Is.EqualTo(2_000), "the remaining ticks stay the same");
    }
}

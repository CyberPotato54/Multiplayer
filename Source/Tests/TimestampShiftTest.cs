using Multiplayer.Common;

namespace Tests;

// The arithmetic behind TimestampFixer at a map crossing. A stamp is an absolute tick on the clock of the map the pawn
// stood on; the shift moves it to the new map's clock by the difference of the two clocks, so the ticks that remain
// stay the same. TimestampFixerWiringTest checks the client registers the ability and skill fields through it.
[TestFixture]
public class TimestampShiftTest
{
    private static int Remaining(int cooldownEnd, int clock) => Math.Max(cooldownEnd - clock, 0);

    [TestCase(500_000, 30_000, TestName = "to a younger map")]
    [TestCase(30_000, 600_000, TestName = "to an older map")]
    [TestCase(40_000, 40_000, TestName = "to a map at the same tick count")]
    public void CooldownStartedOnMapA_ShowsTheSameRemainingTicksOnMapB(int clockA, int clockB)
    {
        var cooldownEnd = clockA + 60_000;
        var remainingOnA = Remaining(cooldownEnd, clockA);

        var shifted = TimestampShift.Apply(cooldownEnd, clockB - clockA, TimestampShift.CooldownFirstStamp);

        Assert.That(remainingOnA, Is.EqualTo(60_000));
        Assert.That(Remaining(shifted, clockB), Is.EqualTo(remainingOnA));
    }

    [Test]
    public void ACooldownThatEndedBeforeTheCrossing_StaysEnded()
    {
        var shifted = TimestampShift.Apply(100, 400_000 - 120_000, TimestampShift.CooldownFirstStamp);
        Assert.That(Remaining(shifted, 400_000), Is.EqualTo(0));

        // moving to a younger map must not turn the stale end into a new cooldown
        var toYounger = TimestampShift.Apply(80_000, 5_000 - 90_000, TimestampShift.CooldownFirstStamp);
        Assert.That(Remaining(toYounger, 5_000), Is.EqualTo(0));
    }

    [Test]
    public void ANeverUsedAbility_KeepsItsZero()
    {
        Assert.That(TimestampShift.Apply(0, 250_000, TimestampShift.CooldownFirstStamp), Is.EqualTo(0));
        Assert.That(TimestampShift.Apply(0, -250_000, TimestampShift.CooldownFirstStamp), Is.EqualTo(0));
    }

    [Test]
    public void ASkillTrackerThatNeverReset_KeepsItsMinusOne()
    {
        Assert.That(TimestampShift.Apply(-1, 199_900, TimestampShift.SkillResetFirstStamp), Is.EqualTo(-1));
        Assert.That(TimestampShift.Apply(60_000, 10_000, TimestampShift.SkillResetFirstStamp), Is.EqualTo(70_000));
    }

    [Test]
    public void TheFirstRealStamp_Shifts()
    {
        // a cooldown that ends at tick 1 and a skill reset at tick 0 are real stamps and move with the clock
        Assert.That(TimestampShift.Apply(1, 400_000, TimestampShift.CooldownFirstStamp), Is.EqualTo(400_001));
        Assert.That(TimestampShift.Apply(0, 400_000, TimestampShift.SkillResetFirstStamp), Is.EqualTo(400_000));
        Assert.That(TimestampShift.Apply(0, 400_000, TimestampShift.LastCastFirstStamp), Is.EqualTo(400_000));
        Assert.That(TimestampShift.Apply(-99_999, 400_000, TimestampShift.LastCastFirstStamp), Is.EqualTo(-99_999));
    }

    [Test]
    public void TheDefaultShiftsEveryStamp_AsTheExistingFieldsDo()
    {
        Assert.That(TimestampShift.Apply(-5, 10), Is.EqualTo(5));
        Assert.That(TimestampShift.Apply(0, 10), Is.EqualTo(10));
    }

    [Test]
    public void MapToWorldToMap_EqualsMapToMap()
    {
        // A pawn leaves a map through the world pawns and spawns on another map: two shifts in a row
        const int clockA = 70_000, world = 15_000, clockB = 400_000;
        var end = clockA + 25_000;

        var viaWorld = TimestampShift.Apply(
            TimestampShift.Apply(end, world - clockA, TimestampShift.CooldownFirstStamp),
            clockB - world, TimestampShift.CooldownFirstStamp);
        var direct = TimestampShift.Apply(end, clockB - clockA, TimestampShift.CooldownFirstStamp);

        Assert.That(viaWorld, Is.EqualTo(direct));
    }
}

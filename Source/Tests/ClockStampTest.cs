using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// The rebase rule of a tick stamp that moves between the world clock and a map clock (v0.1.3 DLC small items): the
/// remaining time stays, an unset stamp stays unset, and the result never reads as unset or overflows.
/// </summary>
[TestFixture]
public class ClockStampTest
{
    [TestCase(1000, 500, 900, 1400)]
    [TestCase(1000, 900, 500, 600)]
    [TestCase(1000, 500, 500, 1000)]
    public void ASetStamp_KeepsItsRemainingTime(int stamp, int from, int to, int expected) =>
        Assert.That(ClockStamp.Rebase(stamp, from, to), Is.EqualTo(expected));

    [TestCase(0)]
    [TestCase(-1)]
    public void AnUnsetStamp_StaysAsItIs(int stamp)
    {
        Assert.That(ClockStamp.Rebase(stamp, 500, 900), Is.EqualTo(stamp));
        Assert.That(ClockStamp.Rebase(stamp, 900, 500), Is.EqualTo(stamp));
    }

    [Test]
    public void ASetStamp_NeverFallsBelowOne() =>
        Assert.That(ClockStamp.Rebase(100, 900, 0), Is.EqualTo(1));

    [Test]
    public void AStamp_NeverPassesTheIntegerLimit() =>
        Assert.That(ClockStamp.Rebase(int.MaxValue - 5, 0, 1000), Is.EqualTo(int.MaxValue));
}

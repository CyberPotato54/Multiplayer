using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class HealStormTest
{
    private static readonly StormLimits Limits = new(4, 30, 60);

    private const int Minute = 60;

    [Test]
    public void FourReloads_InTwentyNineMinutes_Trip()
    {
        var storm = new HealStorm();
        Assert.That(storm.NoteReload(0, "a", Limits), Is.False);
        Assert.That(storm.NoteReload(10 * Minute, "b", Limits), Is.False);
        Assert.That(storm.NoteReload(20 * Minute, "a", Limits), Is.False);

        Assert.That(storm.NoteReload(29 * Minute, "c", Limits), Is.True);

        Assert.That(storm.IsTripped(29 * Minute), Is.True);
        Assert.That(storm.Reason, Is.EqualTo(StormReason.Reloads));
        Assert.That(storm.ReloadsAtTrip, Is.EqualTo(4));
    }

    [Test]
    public void FourReloads_InThirtyOneMinutes_DoNotTrip()
    {
        var storm = new HealStorm();
        storm.NoteReload(0, "a", Limits);
        storm.NoteReload(10 * Minute, "b", Limits);
        storm.NoteReload(20 * Minute, "a", Limits);

        Assert.That(storm.NoteReload(31 * Minute, "c", Limits), Is.False);
        Assert.That(storm.IsTripped(31 * Minute), Is.False);
        Assert.That(storm.ReloadsInWindow(31 * Minute, Limits.WindowSeconds), Is.EqualTo(3));
    }

    [Test]
    public void TwoReturns_InTheWindow_Trip_AndOneDoesNot()
    {
        var storm = new HealStorm();
        storm.NoteReload(0, "bob", Limits);

        Assert.That(storm.NoteDiverged(5 * Minute, "bob", Limits), Is.False);
        storm.NoteReload(6 * Minute, "bob", Limits);
        Assert.That(storm.IsTripped(6 * Minute), Is.False);

        Assert.That(storm.NoteDiverged(9 * Minute, "bob", Limits), Is.True);
        Assert.That(storm.Reason, Is.EqualTo(StormReason.Returned));
    }

    [Test]
    public void AMark_LongAfterItsReload_IsNoReturn_AndAnotherAccountIsNone()
    {
        var storm = new HealStorm();
        storm.NoteReload(0, "bob", Limits);

        Assert.That(storm.NoteDiverged(11 * Minute, "bob", Limits), Is.False);
        Assert.That(storm.NoteDiverged(11 * Minute, "bob", Limits), Is.False);
        Assert.That(storm.NoteDiverged(2 * Minute, "carol", Limits), Is.False);
        Assert.That(storm.NoteDiverged(3 * Minute, "carol", Limits), Is.False);
        Assert.That(storm.IsTripped(11 * Minute), Is.False);
    }

    [Test]
    public void TwoReturns_FarApart_DoNotTrip()
    {
        var storm = new HealStorm();
        storm.NoteReload(0, "bob", Limits);
        Assert.That(storm.NoteDiverged(5 * Minute, "bob", Limits), Is.False);
        storm.NoteReload(40 * Minute, "bob", Limits);

        Assert.That(storm.NoteDiverged(45 * Minute, "bob", Limits), Is.False);
    }

    [Test]
    public void ASuspectReference_TripsAtOnce()
    {
        var storm = new HealStorm();

        Assert.That(storm.NoteSuspect(100, Limits), Is.True);

        Assert.That(storm.Reason, Is.EqualTo(StormReason.Suspect));
        Assert.That(storm.NoteSuspect(101, Limits), Is.False, "a second note does not trip again");
    }

    [Test]
    public void StormHealsZero_NeverTrips()
    {
        var off = new StormLimits(0, 30, 60);
        var storm = new HealStorm();
        for (var i = 0; i < 30; i++) Assert.That(storm.NoteReload(i, "a", off), Is.False);
        Assert.That(storm.NoteSuspect(40, off), Is.False);
        storm.NoteDiverged(41, "a", off);
        Assert.That(storm.NoteDiverged(42, "a", off), Is.False);
        Assert.That(storm.IsTripped(43), Is.False);
    }

    [Test]
    public void ATrip_EndsAfterThePause_OnceAndOnlyOnce()
    {
        var storm = new HealStorm();
        storm.NoteSuspect(0, Limits);

        Assert.That(storm.IsTripped(60 * Minute - 1), Is.True);
        Assert.That(storm.MinutesLeft(60 * Minute - 1), Is.EqualTo(1));
        Assert.That(storm.TryEnd(60 * Minute - 1), Is.False);
        Assert.That(storm.TryEnd(60 * Minute), Is.True);
        Assert.That(storm.TryEnd(60 * Minute + 1), Is.False);
        Assert.That(storm.IsTripped(60 * Minute), Is.False);
        Assert.That(storm.Reason, Is.EqualTo(StormReason.None));
    }

    [Test]
    public void Resume_EndsATripEarly_AndTheCountsSurvive()
    {
        var storm = new HealStorm();
        for (var i = 0; i < 4; i++) storm.NoteReload(i * Minute, "a" + i, Limits);
        Assert.That(storm.IsTripped(4 * Minute), Is.True);

        Assert.That(storm.Resume(5 * Minute), Is.True);
        Assert.That(storm.Resume(5 * Minute), Is.False);

        Assert.That(storm.IsTripped(5 * Minute), Is.False);
        Assert.That(storm.ReloadsInWindow(5 * Minute, Limits.WindowSeconds), Is.EqualTo(4));
        Assert.That(storm.NoteReload(6 * Minute, "b", Limits), Is.True, "the standing count trips again at once");
    }

    [Test]
    public void ATripAndAResume_ClearTheReturns_SoOneMoreReturnDoesNotTripAtOnce()
    {
        var storm = new HealStorm();
        storm.NoteReload(0, "bob", Limits);
        storm.NoteDiverged(1 * Minute, "bob", Limits);
        Assert.That(storm.NoteDiverged(2 * Minute, "bob", Limits), Is.True);
        Assert.That(storm.Resume(3 * Minute), Is.True);

        Assert.That(storm.NoteDiverged(4 * Minute, "bob", Limits), Is.False, "the returns before the trip are forgotten");
        Assert.That(storm.NoteDiverged(5 * Minute, "bob", Limits), Is.True);
        Assert.That(storm.SecondsLeft(5 * Minute), Is.EqualTo(60 * Minute));
    }
}

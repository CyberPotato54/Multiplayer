using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ReconnectSequenceTest
{
    private double t;
    private ReconnectSequence seq = null!;

    [SetUp]
    public void SetUp()
    {
        t = 1000;
        seq = new ReconnectSequence(() => t, () => 0.5);
    }

    private static DropInfo Drop(MpDisconnectReason reason, DropStage stage, bool standalone = true, bool own = false,
        bool auto = true) =>
        new() { Reason = reason, Stage = stage, Standalone = standalone, OwnAttempt = own, AutoEnabled = auto, BudgetMinutes = 15 };

    private ReconnectOffer Start() => seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Playing));

    [Test]
    public void PlayingDrop_StartsASequence()
    {
        var offer = Start();
        Assert.That(offer.Advice, Is.EqualTo(ReconnectAdvice.Auto));
        Assert.That(offer.Attempt, Is.EqualTo(1));
        Assert.That(offer.DelaySeconds, Is.InRange(4.0, 6.0));
        Assert.That(seq.Active, Is.True);
    }

    [Test]
    public void FailedOwnAttempts_ContinueIt()
    {
        Start();
        var delays = new List<double>();
        for (var i = 2; i <= 4; i++)
        {
            Assert.That(seq.OnAttemptStarted(), Is.True);
            t += 2;
            var offer = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Joining, own: true));
            Assert.That(offer.Advice, Is.EqualTo(ReconnectAdvice.Auto));
            Assert.That(offer.Attempt, Is.EqualTo(i));
            delays.Add(offer.DelaySeconds);
        }
        Assert.That(delays, Is.EqualTo(new[] { 10.0, 20.0, 40.0 }).Within(1e-9));
        Assert.That(seq.Attempts, Is.EqualTo(3));
    }

    [Test]
    public void ShortRetryReasons_KeepTheStep()
    {
        Start();
        seq.OnAttemptStarted();
        var o1 = seq.OnDrop(Drop(MpDisconnectReason.Throttled, DropStage.Joining, own: true));
        Assert.That(o1.Advice, Is.EqualTo(ReconnectAdvice.Auto));
        Assert.That(o1.DelaySeconds, Is.InRange(3.0, 5.0));
        Assert.That(o1.Attempt, Is.EqualTo(2));
        seq.OnAttemptStarted();
        var o2 = seq.OnDrop(Drop(MpDisconnectReason.UsernameAlreadyOnline, DropStage.Joining, own: true));
        Assert.That(o2.Advice, Is.EqualTo(ReconnectAdvice.Auto));
        Assert.That(o2.DelaySeconds, Is.InRange(3.0, 5.0));
        seq.OnAttemptStarted();
        var o3 = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Joining, own: true));
        Assert.That(o3.DelaySeconds, Is.EqualTo(10).Within(1e-9));
        Assert.That(o3.Attempt, Is.EqualTo(4));
        // M5 of the hardening review (P3 T15 minor 1): the short retries still count as attempts.
        Assert.That(seq.Attempts, Is.EqualTo(3));
    }

    [Test]
    public void GiveUp_AtTheBudget_StaysManual_EvenWithoutStandalone()
    {
        Start();
        seq.OnAttemptStarted();
        t += 15 * 60;
        var o1 = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Joining, own: true));
        Assert.That(o1.Advice, Is.EqualTo(ReconnectAdvice.Manual));
        Assert.That(o1.GaveUp, Is.True);
        Assert.That(seq.Active, Is.True);
        seq.OnAttemptStarted();
        var o2 = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Joining, standalone: false, own: true));
        Assert.That(o2.Advice, Is.EqualTo(ReconnectAdvice.Manual));
        Assert.That(o2.GaveUp, Is.True);
    }

    [Test]
    public void GiveUp_At40Attempts()
    {
        Start();
        for (var i = 1; i <= ReconnectPolicy.MaxAttempts; i++)
        {
            seq.OnAttemptStarted();
            var offer = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Joining, own: true));
            if (i < ReconnectPolicy.MaxAttempts)
                Assert.That(offer.Advice, Is.EqualTo(ReconnectAdvice.Auto), $"attempt {i}");
            else
            {
                Assert.That(offer.Advice, Is.EqualTo(ReconnectAdvice.Manual));
                Assert.That(offer.GaveUp, Is.True);
            }
        }

        // P3 T15 minor 2: an own failure after the 40th stays Manual with GaveUp.
        seq.OnAttemptStarted();
        var after = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Joining, own: true));
        Assert.That(after.Advice, Is.EqualTo(ReconnectAdvice.Manual));
        Assert.That(after.GaveUp, Is.True);
    }

    [Test]
    public void CancelAuto_ThenManualWithoutGaveUp_NewSequenceIsAutoAgain()
    {
        Start();
        seq.OnAttemptStarted();
        seq.CancelAuto();
        var offer = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Joining, own: true));
        Assert.That(offer.Advice, Is.EqualTo(ReconnectAdvice.Manual));
        Assert.That(offer.GaveUp, Is.False);
        var again = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Playing));
        Assert.That(again.Advice, Is.EqualTo(ReconnectAdvice.Auto));
        Assert.That(again.Attempt, Is.EqualTo(1));
    }

    [Test]
    public void ForeignJoiningFailure_EndsTheSequence()
    {
        Start();
        var offer = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Joining));
        // P3 T15 minor 3: the code gives Manual here (a joining drop was never in a session).
        Assert.That(offer.Advice, Is.EqualTo(ReconnectAdvice.Manual));
        Assert.That(seq.Active, Is.False);
    }

    [Test]
    public void LoadingDropOutside_StartsOne()
    {
        var offer = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Loading));
        Assert.That(offer.Advice, Is.EqualTo(ReconnectAdvice.Auto));
        Assert.That(seq.Active, Is.True);
    }

    [Test]
    public void PlayingDropOfOwnAttempt_ContinuesWithin300Seconds_AndRestartsAfter()
    {
        Start();
        seq.OnAttemptStarted();
        t += 100;
        var inside = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Playing, own: true));
        Assert.That(inside.Attempt, Is.EqualTo(2));
        Assert.That(seq.Attempts, Is.EqualTo(1));
        seq.OnAttemptStarted();
        t += ReconnectSequence.ContinueSeconds;
        var outside = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Playing, own: true));
        Assert.That(outside.Attempt, Is.EqualTo(1));
        Assert.That(seq.Attempts, Is.EqualTo(0));
    }

    [TestCase(MpDisconnectReason.BadGamePassword)]
    [TestCase(MpDisconnectReason.Kick)]
    [TestCase(MpDisconnectReason.GenericKeyed)]
    public void NoneReasonsInside_EndIt(MpDisconnectReason reason)
    {
        Start();
        seq.OnAttemptStarted();
        var offer = seq.OnDrop(Drop(reason, DropStage.Joining, own: true));
        Assert.That(offer.Advice, Is.EqualTo(ReconnectAdvice.None));
        Assert.That(seq.Active, Is.False);
    }

    [Test]
    public void GenericInside_IsManualAndKeepsCounts()
    {
        Start();
        seq.OnAttemptStarted();
        var manual = seq.OnDrop(Drop(MpDisconnectReason.Generic, DropStage.Joining, own: true));
        Assert.That(manual.Advice, Is.EqualTo(ReconnectAdvice.Manual));
        Assert.That(seq.Active, Is.True);
        seq.OnAttemptStarted();
        var auto = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Joining, own: true));
        Assert.That(auto.Advice, Is.EqualTo(ReconnectAdvice.Auto));
        Assert.That(auto.Attempt, Is.EqualTo(3));
        Assert.That(auto.DelaySeconds, Is.EqualTo(10).Within(1e-9));
    }

    [Test]
    public void JoiningFailureInsideWithoutStandalone_IsAuto()
    {
        Start();
        seq.OnAttemptStarted();
        var offer = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Joining, standalone: false, own: true));
        Assert.That(offer.Advice, Is.EqualTo(ReconnectAdvice.Auto));
    }

    [Test]
    public void AutoEnabledOff_IsManual()
    {
        var offer = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Playing, auto: false));
        Assert.That(offer.Advice, Is.EqualTo(ReconnectAdvice.Manual));
    }

    [Test]
    public void AcceptAndDropEvery10Seconds_GivesUpWithinTheBudget()
    {
        var first = t;
        var offer = Start();
        for (var i = 0; i < 200 && !offer.GaveUp; i++)
        {
            Assert.That(offer.Advice, Is.EqualTo(ReconnectAdvice.Auto));
            t += offer.DelaySeconds;
            seq.OnAttemptStarted();
            t += 10;
            offer = seq.OnDrop(Drop(MpDisconnectReason.NetFailed, DropStage.Playing, own: true));
        }
        Assert.That(offer.GaveUp, Is.True);
        Assert.That(t - first, Is.LessThan(15 * 60 + 70));
    }

    [Test]
    public void OnAttemptStarted_WithNoSequence_IsFalse() => Assert.That(seq.OnAttemptStarted(), Is.False);

    [Test]
    public void End_EndsIt()
    {
        Start();
        seq.End();
        Assert.That(seq.Active, Is.False);
        Assert.That(seq.OnAttemptStarted(), Is.False);
    }
}

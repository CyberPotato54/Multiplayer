using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class PinWaitSequenceTest
{
    private const string A = "lnl:a:1";
    private const string B = "lnl:b:1";

    private double now;
    private PinWaitSequence seq = null!;

    [SetUp]
    public void SetUp()
    {
        now = 0;
        seq = new PinWaitSequence(() => now);
    }

    private static void AssertOffer(PinWaitOffer offer, PinWaitStep step, double delay, int attempt)
    {
        Assert.That(offer.Step, Is.EqualTo(step));
        Assert.That(offer.DelaySeconds, Is.EqualTo(delay));
        Assert.That(offer.Attempt, Is.EqualTo(attempt));
    }

    // One attempt of a running sequence: it starts at t and its refusal arrives at t + latency.
    private PinWaitOffer AttemptAndDrop(double t, double latency, bool eligible = true, bool keepsCounting = false)
    {
        now = t;
        Assert.That(seq.OnAttemptStarted(), Is.True);
        now = t + latency;
        return seq.OnDrop(eligible, keepsCounting, true, A);
    }

    // A drop that is not the sequence's own attempt, such as a join the player started by hand.
    private PinWaitOffer ForeignDrop(bool eligible, bool keepsCounting, string connect = A) =>
        seq.OnDrop(eligible, keepsCounting, false, connect);

    [Test]
    public void IsPinWait_MatchesTheTwoSharedTextsExactly()
    {
        Assert.That(PinWaitSequence.IsPinWait(MpDisconnectReason.GenericKeyed, ModPin.NoReferenceText), Is.True);
        Assert.That(PinWaitSequence.IsPinWait(MpDisconnectReason.GenericKeyed, ModPin.NewBuildText), Is.True);

        Assert.That(PinWaitSequence.IsPinWait(MpDisconnectReason.GenericKeyed, ModPin.WaitsForAdminText), Is.False);
        Assert.That(PinWaitSequence.IsPinWait(MpDisconnectReason.GenericKeyed, ModPin.NewBuildText + " "), Is.False);
        Assert.That(PinWaitSequence.IsPinWait(MpDisconnectReason.Generic, ModPin.NewBuildText), Is.False);
        Assert.That(PinWaitSequence.IsPinWait(MpDisconnectReason.GenericKeyed, null), Is.False);
        Assert.That(PinWaitSequence.IsPinWait(null, ModPin.NewBuildText), Is.False);
    }

    [Test]
    public void KeepsCounting_OnlyForAConnectionFailureServerStartingAndThrottled()
    {
        var keeps = new[]
        {
            MpDisconnectReason.ConnectingFailed, MpDisconnectReason.NetFailed, MpDisconnectReason.ServerStarting,
            MpDisconnectReason.Throttled
        };
        foreach (var reason in Enum.GetValues<MpDisconnectReason>())
            Assert.That(PinWaitSequence.KeepsCounting(reason), Is.EqualTo(keeps.Contains(reason)), reason.ToString());
        Assert.That(PinWaitSequence.KeepsCounting(null), Is.False);
    }

    [Test]
    public void AnIneligibleFirstDrop_OffersNothing()
    {
        AssertOffer(ForeignDrop(false, false), PinWaitStep.None, 0, 0);
        Assert.That(seq.Active, Is.False);

        // A connection failure with no sequence is an ordinary drop.
        AssertOffer(ForeignDrop(false, true), PinWaitStep.None, 0, 0);
        Assert.That(seq.Active, Is.False);
    }

    [Test]
    public void AnotherRefusalInTheSequence_EndsIt()
    {
        seq.Start(A);
        var offer = AttemptAndDrop(30, 1, eligible: false,
            keepsCounting: PinWaitSequence.KeepsCounting(MpDisconnectReason.BadGamePassword));
        AssertOffer(offer, PinWaitStep.None, 0, 0);
        Assert.That(seq.Active, Is.False);
    }

    [TestCase(MpDisconnectReason.ConnectingFailed)]
    [TestCase(MpDisconnectReason.NetFailed)]
    [TestCase(MpDisconnectReason.ServerStarting)]
    [TestCase(MpDisconnectReason.Throttled)]
    public void AKeptCountingDropInTheSequence_SchedulesTheNextAttempt(MpDisconnectReason reason)
    {
        seq.Start(A);
        var offer = AttemptAndDrop(30, 1, eligible: false, keepsCounting: PinWaitSequence.KeepsCounting(reason));
        // Attempt 2 keeps its place at 60 s.
        AssertOffer(offer, PinWaitStep.Counting, 29, 2);
        Assert.That(seq.Active, Is.True);
    }

    [Test]
    public void AnEligibleDropWithoutSequence_Offers()
    {
        Assert.That(ForeignDrop(true, false).Step, Is.EqualTo(PinWaitStep.Offer));
        Assert.That(seq.Active, Is.False);
    }

    [Test]
    public void AManualJoinAfterACancelledAttempt_IsAFreshDrop()
    {
        // The player cancelled the connecting window of attempt 1, so no drop reached the sequence, and then joined by
        // hand. That join's pin refusal offers Keep trying again and its connection failure offers nothing; neither
        // counts on.
        seq.Start(A);
        now = 30;
        seq.OnAttemptStarted();
        now = 40;
        AssertOffer(ForeignDrop(true, false), PinWaitStep.Offer, 0, 0);
        Assert.That(seq.Active, Is.False);

        seq.Start(A);
        now = 70;
        seq.OnAttemptStarted();
        now = 80;
        AssertOffer(ForeignDrop(false, true), PinWaitStep.None, 0, 0);
        Assert.That(seq.Active, Is.False);
    }

    [Test]
    public void Start_CountsThirtySeconds()
    {
        AssertOffer(seq.Start(A), PinWaitStep.Counting, 30, 1);
        Assert.That(seq.Active, Is.True);
        Assert.That(seq.Connect, Is.EqualTo(A));
        Assert.That(seq.Attempts, Is.EqualTo(0));
    }

    [Test]
    public void AnEligibleDropInTheSequence_CountsAgain()
    {
        seq.Start(A);
        now = 30;
        Assert.That(seq.OnAttemptStarted(), Is.True);
        now = 31;
        AssertOffer(seq.OnDrop(true, false, true, A), PinWaitStep.Counting, 29, 2);
        Assert.That(seq.Attempts, Is.EqualTo(1));
    }

    [TestCase(0)]
    [TestCase(2)]
    [TestCase(29)]
    public void TheSequence_ReachesAttemptThirtyAndThenGivesUp(double latency)
    {
        // Attempt k falls at k times 30 seconds, whatever the time a refusal takes, so all 30 attempts are made.
        Assert.That(PinWaitSequence.MaxAttempts * PinWaitSequence.IntervalSeconds,
            Is.EqualTo(PinWaitSequence.BudgetSeconds));
        seq.Start(A);
        for (var k = 1; k < PinWaitSequence.MaxAttempts; k++)
            AssertOffer(AttemptAndDrop(k * 30, latency), PinWaitStep.Counting, 30 - latency, k + 1);

        var last = AttemptAndDrop(PinWaitSequence.MaxAttempts * 30, latency);
        AssertOffer(last, PinWaitStep.GaveUp, 0, 0);
        Assert.That(seq.Active, Is.False);
        Assert.That(seq.Attempts, Is.EqualTo(PinWaitSequence.MaxAttempts));

        now += 60;
        Assert.That(ForeignDrop(true, false).Step, Is.EqualTo(PinWaitStep.Offer));
    }

    [Test]
    public void ASlowAttempt_IsFollowedAtOnce_AndTheScheduleHolds()
    {
        seq.Start(A);
        // Attempt 1 took 45 s, past attempt 2's place at 60 s: attempt 2 follows at once.
        AssertOffer(AttemptAndDrop(30, 45), PinWaitStep.Counting, 0, 2);
        // Attempt 2 at 75 s is refused at 76 s: attempt 3 keeps its place at 90 s.
        AssertOffer(AttemptAndDrop(75, 1), PinWaitStep.Counting, 14, 3);
    }

    [Test]
    public void TheSequence_GivesUpWhenTheNextAttemptWouldFallAfterTheBudget()
    {
        seq.Start(A);
        // A slow refusal at 901 s: the next attempt would start after the 15 minutes.
        AssertOffer(AttemptAndDrop(30, 871), PinWaitStep.GaveUp, 0, 0);
        Assert.That(seq.Active, Is.False);
    }

    [Test]
    public void AKeptCountingDrop_AlsoGivesUpAtTheBudget()
    {
        seq.Start(A);
        AssertOffer(AttemptAndDrop(30, 871, eligible: false, keepsCounting: true), PinWaitStep.GaveUp, 0, 0);
        Assert.That(seq.Active, Is.False);
    }

    [Test]
    public void ADropFromAnotherServer_EndsTheSequenceAndOffers()
    {
        seq.Start(A);
        now = 30;
        seq.OnAttemptStarted();
        Assert.That(seq.OnDrop(true, false, true, B).Step, Is.EqualTo(PinWaitStep.Offer));
        Assert.That(seq.Active, Is.False);
    }

    [Test]
    public void AKeptCountingDropFromAnotherServer_EndsTheSequenceAndOffersNothing()
    {
        seq.Start(A);
        now = 30;
        seq.OnAttemptStarted();
        Assert.That(seq.OnDrop(false, true, true, B).Step, Is.EqualTo(PinWaitStep.None));
        Assert.That(seq.Active, Is.False);
    }

    [Test]
    public void OnAttemptStarted_WithoutSequence_IsFalse()
    {
        Assert.That(seq.OnAttemptStarted(), Is.False);
        seq.Start(A);
        seq.End();
        Assert.That(seq.OnAttemptStarted(), Is.False);
        Assert.That(seq.Attempts, Is.EqualTo(0));
    }

    [Test]
    public void Start_AfterEnd_BeginsAgainAtAttemptOne()
    {
        seq.Start(A);
        AttemptAndDrop(30, 1);
        seq.End();
        now = 100;
        AssertOffer(seq.Start(A), PinWaitStep.Counting, 30, 1);
        Assert.That(seq.Attempts, Is.EqualTo(0));
    }

    [Test]
    public void Texts_HaveNoEmDash()
    {
        var texts = new[]
        {
            PinWaitTexts.OfferLine, PinWaitTexts.KeepTryingButton, PinWaitTexts.StopButton, PinWaitTexts.GaveUpLine,
            PinWaitTexts.CountingLine(23, 2)
        };
        foreach (var text in texts)
            Assert.That(text, Does.Not.Contain("—"), text);

        Assert.That(PinWaitTexts.CountingLine(23, 2), Is.EqualTo("Trying again in 23 s (attempt 2 of 30)."));
        Assert.That(PinWaitTexts.OfferLine, Is.EqualTo("The game can try again every 30 seconds for up to 15 minutes."));
        Assert.That(PinWaitTexts.KeepTryingButton, Is.EqualTo("Keep trying"));
        Assert.That(PinWaitTexts.StopButton, Is.EqualTo("Stop"));
        Assert.That(PinWaitTexts.GaveUpLine,
            Is.EqualTo("The game stopped trying after 15 minutes. The server still waits for an admin."));
    }

    [Test]
    public void ThirtySavedKeyProofsInFifteenMinutes_StayInsideTheAccountsLimits()
    {
        // Each attempt is one correct proof with the saved key from one device, behind the playit tunnel's single
        // address. The reserve of known devices refills one check a second and the shared pool one a second, so a check
        // every 30 seconds never runs either dry.
        foreach (var knownDevice in new[] { true, false })
        {
            var limiter = new LoginLimiter();
            for (var k = 0; k < PinWaitSequence.MaxAttempts; k++)
            {
                Assert.That(limiter.TryTakeDerivation(knownDevice, "tunnel"), Is.True, $"attempt {k + 1}");
                limiter.RecordSuccess("carol");
                limiter.RecordSuccess("carol/device");
                Assert.That(limiter.IsLocked("carol"), Is.False);
                for (var s = 0; s < PinWaitSequence.IntervalSeconds; s++) limiter.OnSecond();
            }
        }
    }

    [Test]
    public void ThirtySavedKeyProofsInFifteenMinutes_StayInsideTheSharedPasswordLimits()
    {
        // The shared password's pool refills one check every 5 seconds and a source's share one every 10, both well
        // inside 30 seconds, with or without a known device.
        foreach (var device in new[] { "device-hash", null })
        {
            var gate = new SharedPasswordGate(new LimitLog());
            for (var k = 0; k < PinWaitSequence.MaxAttempts; k++)
            {
                Assert.That(gate.Decide("carol", "tunnel", true, device), Is.Null, $"attempt {k + 1}");
                for (var s = 0; s < PinWaitSequence.IntervalSeconds; s++) gate.OnSecond();
            }
        }
    }
}

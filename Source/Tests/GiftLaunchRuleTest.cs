using Multiplayer.Common.Exchange;

namespace Tests;

/// <summary>
/// S9: what a launch command does with the arrival action of its payload, behaviourally. The payload may be the note
/// action with any sender and any note; the sender is only ever the command's own faction, and only the TryLaunch path
/// makes a note at all.
/// </summary>
[TestFixture]
public class GiftLaunchRuleTest
{
    private const int A = 16, B = 18;

    [Test]
    public void AForgedSenderIsOverwrittenByTheCommandsFaction()
    {
        // The payload names B as the sender, the command is A's: the rule has no way to read the payload's sender.
        var plan = GiftLaunchRule.ForTryLaunch(LaunchActionKind.Note, executingFactionId: A, eligible: true, "hello");

        Assert.That(plan.Outcome, Is.EqualTo(LaunchOutcome.ToNote));
        Assert.That(plan.SenderFactionId, Is.EqualTo(A));
        Assert.That(plan.Note, Is.EqualTo("hello"));
    }

    [Test]
    public void APlainLaunchToAFriendBecomesANoteWithNoNote()
    {
        var plan = GiftLaunchRule.ForTryLaunch(LaunchActionKind.Plain, A, true, null);

        Assert.That(plan.Outcome, Is.EqualTo(LaunchOutcome.ToNote));
        Assert.That(plan.SenderFactionId, Is.EqualTo(A));
        Assert.That(plan.Note, Is.EqualTo(""));
    }

    [Test]
    public void ANoteIsCleanedAndCutInTheCommand()
    {
        var plan = GiftLaunchRule.ForTryLaunch(LaunchActionKind.Note, A, true, "<color=red>" + new string('x', 300));

        Assert.That(plan.Note.Length, Is.EqualTo(GiftNoteRule.MaxLength));
        Assert.That(plan.Note, Does.Not.Contain("<"));
    }

    [Test]
    public void ANoteAimedAtAnOwnMapOrAMapWithNoOwnerBecomesThePlainLanding()
    {
        Assert.That(GiftLaunchRule.ForTryLaunch(LaunchActionKind.Note, A, false, "x").Outcome, Is.EqualTo(LaunchOutcome.ToPlain));
        Assert.That(GiftLaunchRule.ForTryLaunch(LaunchActionKind.Plain, A, false, null).Outcome, Is.EqualTo(LaunchOutcome.Keep));
    }

    [Test]
    public void ANoteWithNoKnownCommandFactionBecomesPlain()
    {
        Assert.That(GiftLaunchRule.ForTryLaunch(LaunchActionKind.Note, null, true, "x").Outcome, Is.EqualTo(LaunchOutcome.ToPlain));
        Assert.That(GiftLaunchRule.ForTryLaunch(LaunchActionKind.Plain, null, true, null).Outcome, Is.EqualTo(LaunchOutcome.Keep));
    }

    [Test]
    public void AnyOtherActionIsLeftAlone()
    {
        Assert.That(GiftLaunchRule.ForTryLaunch(LaunchActionKind.Other, A, true, "x").Outcome, Is.EqualTo(LaunchOutcome.Keep));
        Assert.That(GiftLaunchRule.ForOtherLaunch(LaunchActionKind.Other), Is.EqualTo(LaunchOutcome.Keep));
    }

    [Test]
    public void EveryOtherLaunchPathDropsANoteAndNeverMakesOne()
    {
        // A note is made by the TryLaunch path only: the shuttle, caravan shuttle and permit shuttle launches strip it.
        Assert.That(GiftLaunchRule.ForOtherLaunch(LaunchActionKind.Note), Is.EqualTo(LaunchOutcome.ToPlain));
        Assert.That(GiftLaunchRule.ForOtherLaunch(LaunchActionKind.Plain), Is.EqualTo(LaunchOutcome.Keep));
    }
}

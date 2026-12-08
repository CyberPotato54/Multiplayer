using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class SitterRulesTest
{
    private static readonly DateTime Now = new(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);

    // The facts of a grant that nothing refuses: a member of a colony with a map lets a known stranger sit.
    private static GrantFacts Ok() => new(
        MaxHours: 48, HoldOn: true, Owned: true, CallerIsAdmin: false, CallerHasColony: true, CallerIsMember: true,
        CallerIsSitting: false, ColonyHasMaps: true, TargetIsCaller: false, TargetIsMember: false,
        ColonyHasSitter: false, SitterBusy: false, TargetKnown: true);

    private static SitterGrant Grant(int hours = 12) => new()
    {
        Faction = 17, Sitter = "sam", SitterName = "Sam", By = "ann", ByName = "Ann", GrantedUtc = Now,
        UntilUtc = Now.AddHours(hours)
    };

    [TestCase(null, 48, 24)]
    [TestCase(null, 12, 12)]
    [TestCase(null, 336, 24)]
    [TestCase(0, 48, 1)]
    [TestCase(-5, 48, 1)]
    [TestCase(1, 48, 1)]
    [TestCase(48, 48, 48)]
    [TestCase(999, 48, 48)]
    [TestCase(999, 336, 336)]
    public void ClampHours(int? asked, int max, int expected) =>
        Assert.That(SitterRules.ClampHours(asked, max), Is.EqualTo(expected));

    [Test]
    public void ClampHours_MaxZeroIsOff() => Assert.That(SitterRules.ClampHours(5, 0), Is.EqualTo(0));

    [Test]
    public void CanGrant_Ok() => Assert.That(SitterRules.CanGrant(Ok()), Is.EqualTo(GrantVerdict.Ok));

    [Test]
    public void CanGrant_VerdictsComeInThePlansOrder()
    {
        // Every fact is wrong at once; each step peels one and the next verdict shows.
        var f = new GrantFacts(0, false, false, false, false, false, true, false, true, true, true, true, false);
        var seen = new List<GrantVerdict>();

        seen.Add(SitterRules.CanGrant(f));
        f = f with { MaxHours = 48 };
        seen.Add(SitterRules.CanGrant(f));
        f = f with { HoldOn = true, Owned = true };
        seen.Add(SitterRules.CanGrant(f));
        f = f with { CallerIsSitting = false };
        seen.Add(SitterRules.CanGrant(f));
        f = f with { CallerHasColony = true };
        seen.Add(SitterRules.CanGrant(f));
        f = f with { CallerIsMember = true };
        seen.Add(SitterRules.CanGrant(f));
        f = f with { ColonyHasMaps = true };
        seen.Add(SitterRules.CanGrant(f));
        f = f with { TargetIsCaller = false };
        seen.Add(SitterRules.CanGrant(f));
        f = f with { TargetIsMember = false };
        seen.Add(SitterRules.CanGrant(f));
        f = f with { ColonyHasSitter = false };
        seen.Add(SitterRules.CanGrant(f));
        f = f with { SitterBusy = false };
        seen.Add(SitterRules.CanGrant(f));
        f = f with { TargetKnown = true };
        seen.Add(SitterRules.CanGrant(f));

        Assert.That(seen, Is.EqualTo(new[]
        {
            GrantVerdict.Off, GrantVerdict.NeedsHold, GrantVerdict.Sitting, GrantVerdict.Spectators,
            GrantVerdict.NotMember, GrantVerdict.NoMaps, GrantVerdict.Self, GrantVerdict.AlreadyMember,
            GrantVerdict.ColonyHasSitter, GrantVerdict.SitterBusy, GrantVerdict.UnknownPlayer, GrantVerdict.Ok
        }));
    }

    [Test]
    public void CanGrant_NeedsBothHoldAndOwned()
    {
        Assert.That(SitterRules.CanGrant(Ok() with { HoldOn = false }), Is.EqualTo(GrantVerdict.NeedsHold));
        Assert.That(SitterRules.CanGrant(Ok() with { Owned = false }), Is.EqualTo(GrantVerdict.NeedsHold));
    }

    [Test]
    public void CanGrant_AnAdminNeedsNoMembership()
    {
        var admin = Ok() with { CallerIsAdmin = true, CallerHasColony = false, CallerIsMember = false };

        Assert.That(SitterRules.CanGrant(admin), Is.EqualTo(GrantVerdict.Ok));
    }

    [Test]
    public void CanGrant_ASitterCannotGrant_EvenInTheColonyHeRuns()
    {
        var sitting = Ok() with { CallerIsSitting = true, CallerIsMember = false };

        Assert.That(SitterRules.CanGrant(sitting), Is.EqualTo(GrantVerdict.Sitting));
    }

    [Test]
    public void CanGrant_NonMemberAndSpectatorAreTold_WhichIsWhich()
    {
        Assert.That(SitterRules.CanGrant(Ok() with { CallerIsMember = false }), Is.EqualTo(GrantVerdict.NotMember));
        Assert.That(SitterRules.CanGrant(Ok() with { CallerHasColony = false }), Is.EqualTo(GrantVerdict.Spectators));
    }

    private static TakeFacts Take() => new(48, true, true, true, false, false, true);

    [Test]
    public void CanTake_Ok() => Assert.That(SitterRules.CanTake(Take()), Is.EqualTo(TakeVerdict.Ok));

    [Test]
    public void CanTake_VerdictsComeInOrder()
    {
        var f = new TakeFacts(0, false, false, false, true, true, false);
        var seen = new List<TakeVerdict>();
        seen.Add(SitterRules.CanTake(f));
        f = f with { MaxHours = 48 };
        seen.Add(SitterRules.CanTake(f));
        f = f with { HoldOn = true, Owned = true };
        seen.Add(SitterRules.CanTake(f));
        f = f with { HasGrant = true };
        seen.Add(SitterRules.CanTake(f));
        f = f with { Expired = false };
        seen.Add(SitterRules.CanTake(f));
        f = f with { MemberInGame = false };
        seen.Add(SitterRules.CanTake(f));
        f = f with { ColonyHasMaps = true };
        seen.Add(SitterRules.CanTake(f));

        Assert.That(seen, Is.EqualTo(new[]
        {
            TakeVerdict.Off, TakeVerdict.NeedsHold, TakeVerdict.NoGrant, TakeVerdict.Expired, TakeVerdict.OwnerHere,
            TakeVerdict.NoMaps, TakeVerdict.Ok
        }));
    }

    [Test]
    public void EndDue_NoMembersOrNoMapComesFirst()
    {
        var g = Grant();
        var late = Now.AddHours(100);

        Assert.That(SitterRules.EndDue(g, late, anyMembers: false, hasMaps: true, sitterInside: true, memberInColony: true),
            Is.EqualTo(SitterEndReason.NoMembers));
        Assert.That(SitterRules.EndDue(g, late, anyMembers: true, hasMaps: false, sitterInside: true, memberInColony: true),
            Is.EqualTo(SitterEndReason.NoMembers));
    }

    [Test]
    public void EndDue_TheClockComesBeforeTheOwnersReturn()
    {
        var g = Grant(12);

        Assert.That(SitterRules.EndDue(g, Now.AddHours(12), true, true, true, true), Is.EqualTo(SitterEndReason.Expired));
        Assert.That(SitterRules.EndDue(g, Now.AddHours(12).AddTicks(-1), true, true, false, false), Is.Null);
    }

    [Test]
    public void EndDue_OwnerBackOnlyEndsASitInProgress()
    {
        var g = Grant();

        Assert.That(SitterRules.EndDue(g, Now.AddHours(1), true, true, sitterInside: true, memberInColony: true),
            Is.EqualTo(SitterEndReason.OwnerBack));
        // A grant the sitter is not inside waits for the owner to leave: that is how a grant is used.
        Assert.That(SitterRules.EndDue(g, Now.AddHours(1), true, true, sitterInside: false, memberInColony: true), Is.Null);
        Assert.That(SitterRules.EndDue(g, Now.AddHours(1), true, true, sitterInside: true, memberInColony: false), Is.Null);
    }

    [Test]
    public void RefusedNames_AreUnique_AndNameTheTableOfThePlan()
    {
        Assert.That(SitterRules.RefusedNames, Is.Unique);
        Assert.That(SitterRules.RefusedNames, Does.Contain("MpTradeSession.TryExecute"));
        Assert.That(SitterRules.RefusedNames, Does.Contain("PawnBanishUtility.Banish"));
        Assert.That(SitterRules.RefusedNames, Does.Contain("PawnClaims.TakeOver"));
    }

    [TestCase(true, false, false)]
    [TestCase(true, true, true)]
    [TestCase(false, false, true)]
    [TestCase(false, true, true)]
    public void AGiftToACaravan_IsAnotherColonys_WhenTheCaravanBelongsToAnother_OrTheFieldIsMissing(bool fieldFound, bool another, bool expected)
    {
        Assert.That(SitterRules.GiveToCaravanIsAnotherColonys(fieldFound, another), Is.EqualTo(expected));
    }
}

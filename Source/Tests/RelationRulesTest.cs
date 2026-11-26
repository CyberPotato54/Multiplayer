using Multiplayer.Common.Multifaction;
using static Multiplayer.Common.Multifaction.PairRelation;
using static Multiplayer.Common.Multifaction.RelationAction;
using static Multiplayer.Common.Multifaction.PlayerRelationsPolicy;
using static Multiplayer.Common.Multifaction.RelationDecision;

namespace Tests;

[TestFixture]
public class RelationRulesTest
{
    // Every cell of the table in spec 3.4, without the other side's offer.
    [TestCase(Neutral, DeclareHostile, Peaceful, ExpectedResult = Refused)]
    [TestCase(Neutral, DeclareHostile, Open, ExpectedResult = SetHostile)]
    [TestCase(Ally, DeclareHostile, Peaceful, ExpectedResult = Refused)]
    [TestCase(Ally, DeclareHostile, Open, ExpectedResult = SetHostile)]
    [TestCase(Hostile, OfferPeace, Peaceful, ExpectedResult = SetNeutral)]
    [TestCase(Hostile, OfferPeace, Open, ExpectedResult = StoreOffer)]
    [TestCase(Hostile, WithdrawOffer, Peaceful, ExpectedResult = NoChange)]
    [TestCase(Hostile, WithdrawOffer, Open, ExpectedResult = RemoveOffer)]
    [TestCase(Hostile, DeclareHostile, Peaceful, ExpectedResult = NoChange)]
    [TestCase(Hostile, DeclareHostile, Open, ExpectedResult = NoChange)]
    [TestCase(Neutral, OfferPeace, Peaceful, ExpectedResult = NoChange)]
    [TestCase(Neutral, OfferPeace, Open, ExpectedResult = NoChange)]
    [TestCase(Neutral, WithdrawOffer, Peaceful, ExpectedResult = NoChange)]
    [TestCase(Neutral, WithdrawOffer, Open, ExpectedResult = NoChange)]
    [TestCase(Ally, OfferPeace, Peaceful, ExpectedResult = NoChange)]
    [TestCase(Ally, OfferPeace, Open, ExpectedResult = NoChange)]
    [TestCase(Ally, WithdrawOffer, Peaceful, ExpectedResult = NoChange)]
    [TestCase(Ally, WithdrawOffer, Open, ExpectedResult = NoChange)]
    public RelationDecision WithoutTheOtherSidesOffer(PairRelation current, RelationAction action,
        PlayerRelationsPolicy policy) =>
        RelationRules.Decide(current, action, policy, otherSideOffers: false);

    [Test]
    public void TheOtherSidesOffer_ChangesOnlyAPeaceOfferUnderOpen()
    {
        foreach (var current in new[] { Neutral, Ally, Hostile })
        foreach (var action in new[] { DeclareHostile, OfferPeace, WithdrawOffer })
        foreach (var policy in new[] { Peaceful, Open })
        {
            var expected = current == Hostile && action == OfferPeace && policy == Open
                ? SetNeutral
                : RelationRules.Decide(current, action, policy, otherSideOffers: false);
            Assert.That(RelationRules.Decide(current, action, policy, otherSideOffers: true), Is.EqualTo(expected),
                $"{current} {action} {policy}");
        }
    }

    [TestCase(7, 0, 0)]
    [TestCase(-1, 0, 0)]
    [TestCase(0, 9, 0)]
    [TestCase(0, 0, 5)]
    public void UndefinedValues_AreRefused(int current, int action, int policy)
    {
        foreach (var offers in new[] { false, true })
            Assert.That(RelationRules.Decide((PairRelation)current, (RelationAction)action,
                (PlayerRelationsPolicy)policy, offers), Is.EqualTo(Refused));
    }
}

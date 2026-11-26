using System;

namespace Multiplayer.Common.Multifaction;

public enum PairRelation { Hostile, Neutral, Ally }

public enum RelationAction { DeclareHostile, OfferPeace, WithdrawOffer }

public enum PlayerRelationsPolicy { Peaceful, Open }

public enum RelationDecision { NoChange, SetHostile, SetNeutral, StoreOffer, RemoveOffer, Refused }

/// <summary>What happens when one player faction acts on its relation to another player faction.</summary>
public static class RelationRules
{
    public static RelationDecision Decide(PairRelation current, RelationAction action, PlayerRelationsPolicy policy,
        bool otherSideOffers)
    {
        if (!Enum.IsDefined(typeof(PairRelation), current) ||
            !Enum.IsDefined(typeof(RelationAction), action) ||
            !Enum.IsDefined(typeof(PlayerRelationsPolicy), policy))
            return RelationDecision.Refused;

        var open = policy == PlayerRelationsPolicy.Open;

        if (current == PairRelation.Hostile)
        {
            switch (action)
            {
                case RelationAction.OfferPeace:
                    if (!open || otherSideOffers) return RelationDecision.SetNeutral;
                    return RelationDecision.StoreOffer;
                case RelationAction.WithdrawOffer:
                    return open ? RelationDecision.RemoveOffer : RelationDecision.NoChange;
                default:
                    return RelationDecision.NoChange;
            }
        }

        // Neutral or Ally: only declaring hostility changes anything.
        if (action == RelationAction.DeclareHostile)
            return open ? RelationDecision.SetHostile : RelationDecision.Refused;

        return RelationDecision.NoChange;
    }
}

#nullable enable
using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// One quest part, nested reward parts included, as the rule sees it. <paramref name="MapParentIsGiversOrNull"/> is
/// read for a retargetable part (its map parent is null or a map parent of the giver); <paramref name="NpcFactionOnly"/>
/// for a part of the NpcFaction kind (its faction fields hold no player faction). <paramref name="Started"/> is read
/// for a part of the activable family: its state is not NeverEnabled or its enable tick is set.
/// <paramref name="TargetsFree"/> says that every world object, look target and pawn the part holds is free: a
/// world object that is not spawned and has no map or player faction, a pawn that is an unspawned world pawn of no
/// player faction.
/// </summary>
public sealed record PartFact(string TypeName, bool MapParentIsGiversOrNull, bool NpcFactionOnly,
    bool Started = false, bool TargetsFree = false);

/// <summary>
/// The facts of a quest hand-off, read from synced state by the client (QuestHandOffFactsReader). The names are for the
/// refusal texts only. <paramref name="OwnerRecord"/> is the faction id of the quest owner record, null for a public
/// quest. Nested parts are listed flat.
/// </summary>
public sealed record QuestHandOffFacts(
    bool NotYetAccepted,
    bool Expired,
    bool Hidden,
    bool InitiallyAccepted,
    bool Dismissed,
    bool HasParentOrChild,
    int? OwnerRecord,
    bool AlreadyHanded,
    int GiverId,
    int RecipientId,
    bool RecipientReal,
    bool RecipientExchangeable,
    bool RecipientHasColonyMap,
    int RecipientOpenHandOffs,
    IReadOnlyList<PartFact> Parts,
    string RecipientName = "",
    bool RecipientSuitable = true);

/// <summary>The answer of the rule: whether the hand-off may happen and, when not, the player text of the refusal.</summary>
public sealed record HandOffVerdict(bool Allowed, string Reason);

/// <summary>
/// Whether an offered quest may be handed to another colony (G5). Pure: every decision is on the facts, so the button
/// and the synced command, on every client, ask the same function of the same state. The first failing check decides.
/// </summary>
public static class QuestHandOffRule
{
    /// <summary>How many handed-over offers a colony may have waiting.</summary>
    public const int MaxOpenHandOffs = 3;

    public static HandOffVerdict Check(QuestHandOffFacts f)
    {
        if (!f.NotYetAccepted || f.Expired || f.Hidden || f.InitiallyAccepted || f.Dismissed)
            return Refuse(QuestHandOffTexts.RefusalNotOpen);

        if (f.HasParentOrChild)
            return Refuse(QuestHandOffTexts.RefusalLinkedQuest);

        if (f.OwnerRecord == null)
            return Refuse(QuestHandOffTexts.RefusalPublic);

        if (f.OwnerRecord != f.GiverId)
            return Refuse(QuestHandOffTexts.RefusalOtherColony);

        if (f.AlreadyHanded)
            return Refuse(QuestHandOffTexts.RefusalAlreadyHanded);

        if (!f.RecipientReal || !f.RecipientExchangeable || f.RecipientId == f.GiverId || !f.RecipientHasColonyMap)
            return Refuse(string.Format(QuestHandOffTexts.RefusalRecipientCannot, f.RecipientName));

        if (f.RecipientOpenHandOffs >= MaxOpenHandOffs)
            return Refuse(string.Format(QuestHandOffTexts.RefusalRecipientFull, f.RecipientName));

        if (!f.RecipientSuitable)
            return Refuse(string.Format(QuestHandOffTexts.RefusalUnsuitable, f.RecipientName));

        var retargetable = false;
        foreach (var part in f.Parts)
        {
            switch (QuestPartKinds.KindOf(part.TypeName))
            {
                case PartKind.Plain:
                    break;
                case PartKind.Retargetable:
                    if (!part.MapParentIsGiversOrNull) return Tied(part);
                    retargetable = true;
                    break;
                case PartKind.PendingActivable:
                    if (part.Started)
                        return Refuse(string.Format(QuestHandOffTexts.RefusalStarted, ShortName(part.TypeName)));
                    if (!part.TargetsFree) return Tied(part);
                    break;
                case PartKind.MapParentOnly:
                    if (!part.MapParentIsGiversOrNull) return Tied(part);
                    break;
                case PartKind.FreeTargets:
                    if (!part.TargetsFree) return Tied(part);
                    break;
                case PartKind.NpcFaction:
                    if (!part.NpcFactionOnly) return Tied(part);
                    break;
                default:
                    return Tied(part);
            }
        }

        if (!retargetable)
            return Refuse(QuestHandOffTexts.RefusalNothingToMove);

        return new HandOffVerdict(true, "");
    }

    private static HandOffVerdict Tied(PartFact part) =>
        Refuse(string.Format(QuestHandOffTexts.RefusalTied, ShortName(part.TypeName)));

    private static HandOffVerdict Refuse(string reason) => new(false, reason);

    private static string ShortName(string typeName)
    {
        var dot = typeName.LastIndexOf('.');
        return dot < 0 ? typeName : typeName.Substring(dot + 1);
    }
}

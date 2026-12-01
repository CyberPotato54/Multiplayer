#nullable enable
using Multiplayer.Common.Exchange;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The player texts of "my pawns" (F3). Languages/ is an upstream submodule that the fork cannot add keys to, so the texts
/// live here, in English. Names are typed by players, so each helper runs them through <see cref="GiftNoteRule.CleanName"/>
/// before they go into a tooltip, a message or a chat line.
/// </summary>
public static class PawnClaimTexts
{
    public const string Mine = "Mine";

    public const string MineTip = "Claim this colonist so your colony mates do not order them by mistake.";

    /// <summary>{0} is the claimant.</summary>
    public const string ClaimedByFormat = "Claimed by {0}";

    public const string TakeOver = "Take over";

    /// <summary>{0} is the pawn, {1} the claimant.</summary>
    public const string TakeOverAskFormat = "Take over {0} from {1}?";

    public const string YesTakeOver = "Yes, take over";

    /// <summary>{0} is the player, {1} the pawn.</summary>
    public const string ClaimedFormat = "{0} claimed {1}.";

    /// <summary>{0} is the player, {1} the pawn.</summary>
    public const string ReleasedFormat = "{0} released {1}.";

    /// <summary>{0} is the player, {1} the pawn, {2} the old claimant.</summary>
    public const string TookOverFormat = "{0} took over {1} from {2}.";

    /// <summary>{0} is the claimant. The reason a float menu or the draft button gives for a pawn that is claimed.</summary>
    public const string ReasonFormat = "Claimed by {0}. Take it over first.";

    /// <summary>{0} is the cap. Shown to the player whose claim would be refused because the colony holds that many.</summary>
    public const string CapReachedFormat = "Your colony already holds {0} claims. Release one first.";

    public static string CapReached(int max) => string.Format(CapReachedFormat, max);

    public static string ClaimedBy(string claimant) => string.Format(ClaimedByFormat, GiftNoteRule.CleanName(claimant));

    public static string TakeOverAsk(string pawn, string claimant) =>
        string.Format(TakeOverAskFormat, GiftNoteRule.CleanName(pawn), GiftNoteRule.CleanName(claimant));

    public static string ClaimedLine(string player, string pawn) =>
        string.Format(ClaimedFormat, GiftNoteRule.CleanName(player), GiftNoteRule.CleanName(pawn));

    public static string ReleasedLine(string player, string pawn) =>
        string.Format(ReleasedFormat, GiftNoteRule.CleanName(player), GiftNoteRule.CleanName(pawn));

    public static string TookOverLine(string player, string pawn, string oldClaimant) =>
        string.Format(TookOverFormat, GiftNoteRule.CleanName(player), GiftNoteRule.CleanName(pawn),
            GiftNoteRule.CleanName(oldClaimant));

    public static string Reason(string claimant) => string.Format(ReasonFormat, GiftNoteRule.CleanName(claimant));

    /// <summary>Every text, for the tests.</summary>
    public static readonly string[] All =
    {
        Mine, MineTip, ClaimedByFormat, TakeOver, TakeOverAskFormat, YesTakeOver, ClaimedFormat, ReleasedFormat,
        TookOverFormat, ReasonFormat, CapReachedFormat,
    };
}

#nullable enable
using Multiplayer.Common.Exchange;

namespace Multiplayer.Common.Multifaction;

/// <summary>What a claim means for the local player.</summary>
public enum ClaimVerdict
{
    /// <summary>Nobody has claimed the pawn.</summary>
    Free,

    /// <summary>The local player claimed it.</summary>
    Mine,

    /// <summary>Another player of the colony claimed it.</summary>
    Other,
}

/// <summary>
/// The rules of "my pawns" (F3), pure. The claim is etiquette between players of one colony, so the gate that reads it is
/// interface only; the commands that write the table check the issuer and use these functions.
/// </summary>
public static class PawnClaimRule
{
    public const int MaxNameLength = 24;

    /// <summary>How many claims one colony may hold. The count is per faction: one colony at the cap blocks no other.</summary>
    public const int MaxClaims = 60;

    /// <summary>
    /// A claimant name from a payload: control characters removed, the markup of Unity and RimWorld defanged, trimmed and
    /// cut to <see cref="MaxNameLength"/> characters without splitting a surrogate pair. Null gives "".
    /// </summary>
    public static string CleanName(string? raw)
    {
        var s = GiftNoteRule.CleanName(raw);
        if (s.Length <= MaxNameLength) return s;

        var cut = MaxNameLength;
        if (char.IsHighSurrogate(s[cut - 1])) cut--;
        return s.Substring(0, cut).TrimEnd();
    }

    /// <summary>Free for no claimant, Mine for the local name, else Other. The comparison is ordinal and case sensitive.</summary>
    public static ClaimVerdict Verdict(string? claimant, string? local)
    {
        if (string.IsNullOrEmpty(claimant)) return ClaimVerdict.Free;
        return string.Equals(claimant, local, System.StringComparison.Ordinal) ? ClaimVerdict.Mine : ClaimVerdict.Other;
    }

    /// <summary>Whether the claim gates the orders of the local player: another player's claim, and only with a local name.</summary>
    public static bool GatesOrders(string? claimant, string? local) =>
        !string.IsNullOrEmpty(local) && Verdict(claimant, local) == ClaimVerdict.Other;

    /// <summary>
    /// Whether the claim of a pawn ends: the pawn no longer resolves, is dead, or is no longer in the faction the claim was
    /// made in (recruited away, captured, left). Pure, so the prune that every client runs gives the same table.
    /// </summary>
    public static bool ShouldDrop(bool resolved, bool dead, int? pawnFactionId, int claimFactionId) =>
        !resolved || dead || pawnFactionId != claimFactionId;

    /// <summary>Whether a colony with <paramref name="count"/> claims may write one: an id that is in the table may always be rewritten.</summary>
    public static bool CanClaim(int count, bool existsAlready) => existsAlready || count < MaxClaims;
}

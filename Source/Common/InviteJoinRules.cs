namespace Multiplayer.Common;

/// <summary>What the Join button of the Paste invite dialog does with a decoded invite (v0.1.2 Q8).</summary>
public sealed record InviteJoinDecision(bool JoinNow, string? UpdateText);

public static class InviteJoinRules
{
    /// <summary>
    /// JoinNow is true when the game opens the join window for the invite's address. Otherwise UpdateText is the text
    /// of the Update now dialog, which asks Steam for the player's own Workshop item only. The invite's Workshop id is
    /// compared with the player's own item and is never used to subscribe to or download anything.
    /// </summary>
    public static InviteJoinDecision Decide(InviteData invite, string localBuild, bool workshop, ulong ownItemId,
        bool steamLacksBuild)
    {
        if (string.Equals(invite.Build, localBuild, System.StringComparison.Ordinal))
            return new InviteJoinDecision(true, null);

        // The pending join file holds lnl:<address>:<port>, which cannot carry an IPv6 address: the reader splits on colons.
        // An IPv6 invite never offers Update now; the join window explains a build difference as for a typed address.
        if (invite.Address.IndexOf(':') >= 0) return new InviteJoinDecision(true, null);

        var order = WorkshopUpdate.OrderOf(invite.Build, localBuild);
        var sameItem = invite.WorkshopId != 0 && invite.WorkshopId == ownItemId;
        if (sameItem && WorkshopUpdate.OffersUpdate(workshop, BuildVerdict.Differs, order, steamLacksBuild))
        {
            var text = (order == BuildOrder.ServerNewer ? WorkshopTexts.Behind : WorkshopTexts.Differs) + "\n" +
                       VersionTexts.ServerAndYou(invite.Build, localBuild);
            return new InviteJoinDecision(false, text);
        }

        // No update is offered (a local install, a different item, the client is newer, Steam lacks the build): join,
        // and the join window explains the difference as it does for a typed address.
        return new InviteJoinDecision(true, null);
    }
}

using System;
using System.Globalization;

namespace Multiplayer.Common;

/// <summary>
/// Every player text of the colony sitter (D7), the operator log lines and the mail. A name that appears in a text is an
/// account or player name cleaned by <see cref="EventText.Clean"/>; no text typed by a sitter ever enters a message.
/// </summary>
public static class SitterTexts
{
    public const string Usage = "Usage: /sitter <name> [hours] | /sitter end | /sitter take | /sitter back | /sitter list";
    public const string Off = "Sitters are off on this server.";
    public const string NeedsHold = "Sitters need holdMaps = true and factions = \"Owned\" on this server.";
    public const string NoGrant = "Nobody has let you sit a colony.";
    public const string NotMemberRefusal = "Only a member of the colony or an admin can let someone sit.";
    public const string Spectators = "You are not in a colony of your own.";
    public const string SelfRefusal = "You cannot sit your own colony.";
    public const string ColonyHasSitter = "This colony has a sitter already. Type /sitter end first.";
    public const string SitterCannotGrant = "A sitter cannot let anyone sit.";
    public const string NoGrantToEnd = "This colony has no sitter grant.";
    public const string NeedsColonyId = "Name the colony: add its faction id at the end of the command.";
    public const string UnknownColony = "No colony with that faction id.";
    public const string NoGrantsListed = "You have no sitter grants.";
    public const string NotLoggedIn = "You are not logged in to an account. Join again first.";
    public const string RateLimited = "You typed too many table commands in the last minute. Try again in a minute.";
    public const string TableFull = "There are too many sitter grants on this server.";

    /// <summary>The words of the sitter's own hand-over: the reasons a message to the sitter is built with.</summary>
    public const string TheOwner = "the owner";

    public static string Clamped(int hours) =>
        $"The longest sit on this server is {hours} hours, so the sit is {hours} hours.";

    public static string AccountsOff(string name) =>
        $"Accounts are off on this server, so anyone who joins under the name {Name(name)} gets this.";

    public static string GrantedToOwner(string sitter, string colony, int hours, DateTime untilUtc) =>
        $"{Name(sitter)} may run {colony} for {Duration(hours * 3600L)}. The sit ends at {Time(untilUtc)} UTC, " +
        "when you are back in the game, or when you type /sitter end.";

    public static string GrantedToSitter(string by, string colony, DateTime untilUtc) =>
        $"{Name(by)} lets you run {colony} until {Time(untilUtc)} UTC. When the colony is away, type /sitter take. " +
        "/sitter back gives it up.";

    public static string NoMaps(string colony) => $"{colony} has no map to run.";

    public static string AlreadyMember(string name) => $"{Name(name)} is a member of this colony already.";

    public static string SitterBusy(string name) => $"{Name(name)} is a sitter for another colony already.";

    public static string UnknownPlayer(string name) => $"No player named {Name(name)} on this server.";

    /// <summary>
    /// What the sitter is told when the take works. The refusals named here are exactly the guards of SitterRules.RefusedNames
    /// and the launch rule: trades and gifts, tribute, ransom and the AI core request, quest hand-offs, pods and shuttles
    /// that give or attack, the loaded quest shuttle, loading a quest shuttle, the launch of the ship to the stars and of a
    /// gravship, a caravan entering another colony's map, a royal permit used on another colony's map, gear dropped on
    /// another colony's map, banishing, releasing prisoners,
    /// freeing slaves, abandoning, settling, attacking, changing relations, claiming pawns and changing the colony's storyteller
    /// or difficulty.
    /// </summary>
    public static string Take(string colony, DateTime untilUtc) =>
        $"You run {colony} until {Time(untilUtc)} UTC. Press play on a map to start it. You cannot trade, give gifts, " +
        "pay tribute, a ransom or the price of an AI core request, hand over quests, send pods or a shuttle to give " +
        "things to another faction or colony or to attack, send the loaded quest shuttle away, load a quest shuttle, " +
        "launch the ship to the stars, launch a gravship, enter another colony's map with a caravan, use a royal " +
        "permit on another colony's map, drop gear on another colony's map, banish, release prisoners, free slaves, " +
        "abandon, settle, attack a settlement, change the relations between colonies, claim pawns or change the colony's " +
        "storyteller or difficulty.";

    public static string AlreadyInside(string colony) => $"You run {colony} already.";

    // The reasons of a refused take, as the operator's log line says them.
    public const string WhyNotLoggedIn = "not logged in", WhyRateLimited = "too many requests";

    public static string OwnerHere(string colony) =>
        $"A member of {colony} is in the game, so the colony is not away. Try again when it is.";

    public static string Expired(string colony) => $"The sit of {colony} has ended: time ran out.";

    public static string Back(string colony) => $"You left {colony}. Your own colony is back in your hands.";

    public static string EndedToOwner(string sitter, string colony) => $"{Name(sitter)} no longer runs {colony}.";

    /// <summary>To the sitter when a sit ends: the colony and the reason as the sitter reads it.</summary>
    public static string Ended(string colony, string reason) => $"The sit of {colony} ended: {reason}.";

    public static string Refused(string? ownerName) =>
        $"A colony sitter cannot do this. {(string.IsNullOrEmpty(ownerName) ? TheOwner : Name(ownerName!))} can when they are back.";

    public static string RefusedLog(string what, int factionId) =>
        $"Sitter: refused {what} for a sitter in faction {factionId}.";

    public static string ListGiven(string sitter, string colony, long secondsLeft, bool inside) =>
        $"{Name(sitter)} {(inside ? "is running" : "may run")} {colony}: {Duration(secondsLeft)} left.";

    public static string ListReceived(string colony, long secondsLeft, bool inside) =>
        $"You {(inside ? "are running" : "may run")} {colony}: {Duration(secondsLeft)} left.";

    public static string EventStarted(string sitter, string colony, long secondsLeft) =>
        $"{Name(sitter)} is running {colony} for {Duration(secondsLeft)}.";

    public static string EventEnded(string sitter, string colony, long minutes, string reason) =>
        $"{Name(sitter)} ran {colony} for {Duration(minutes * 60)} ({reason}).";

    // ---- Operator log lines ----

    public static string GrantLog(string by, string sitter, int factionId, DateTime untilUtc) =>
        $"Sitter: {Name(by)} let {Name(sitter)} run faction {factionId} until {Time(untilUtc)} UTC.";

    public static string TakeLog(string sitter, int factionId) => $"Sitter: {Name(sitter)} took faction {factionId}.";

    public static string EndLog(string sitter, int factionId, string reason, long seconds) =>
        $"Sitter: the sit of {Name(sitter)} in faction {factionId} ended ({reason}) after {Duration(seconds)}.";

    public static string TakeRefusedLog(string player, int factionId, string why) =>
        $"Sitter: {Name(player)} could not take faction {factionId}: {why}";

    public static string LeftLog(string sitter, int factionId) =>
        $"Sitter: {Name(sitter)} left while running faction {factionId}. The grant stays.";

    public static string LoadedLog(int grants) => $"Sitter: loaded {grants} grants from Saved/{SitterTable.FileName}.";

    public static string ReadFailedLog(string reason) =>
        $"Sitter: could not read Saved/{SitterTable.FileName}: {reason}. The table starts empty.";

    public static string SetAsideLog(string problem) =>
        $"Sitter: Saved/{SitterTable.FileName} is unreadable ({problem}). It is kept as {SitterTable.FileName}.bad and the " +
        "table starts empty.";

    public static string NotSetAsideLog(string problem, string reason) =>
        $"Sitter: Saved/{SitterTable.FileName} is unreadable ({problem}) and could not be set aside: {reason}. The table " +
        "starts empty.";

    public static string SaveFailedLog(string reason) =>
        $"Could not save Saved/{SitterTable.FileName}: {reason}. The change is kept in memory and written at the next " +
        "change or at stop.";

    public static string SavedAgainLog => $"Saved/{SitterTable.FileName} was saved again.";

    /// <summary>The account key and the name a grant of the console carries as its giver.</summary>
    public const string ConsoleKey = "console", ServerName = "Server";

    public static string ForgottenLog(int factionId) =>
        $"Sitter: the grant of faction {factionId} was dropped, its sitter is a member now.";

    // ---- Mail ----

    public const string WhyMailboxFull = "the mailbox is full of unread mail", WhyNotStored = "the mail could not be stored";

    /// <summary>One log line when the summary of a sit reached fewer members than the colony has, naming the colony.</summary>
    public static string SummaryNotMailedLog(int factionId, int members, string why) =>
        $"Sitter: the summary of the sit of faction {factionId} was not mailed to {members} " +
        $"{(members == 1 ? "member" : "members")}: {why}.";

    public const int MailLimit = 200;

    public static string Reason(SitterEndReason reason, string sitter, string? by) => reason switch
    {
        SitterEndReason.Expired => "time ran out",
        SitterEndReason.OwnerBack => "a member was back",
        SitterEndReason.MemberEnded => $"{Name(by)} ended it",
        SitterEndReason.AdminEnded => "an admin ended it",
        SitterEndReason.SitterEnded => $"{Name(sitter)} ended it",
        SitterEndReason.NoMembers => "no members were left",
        _ => "sitters were turned off"
    };

    /// <summary>The reason as the sitter reads it.</summary>
    public static string ReasonToSitter(SitterEndReason reason, string? by) => reason switch
    {
        SitterEndReason.Expired => "time ran out",
        SitterEndReason.OwnerBack => "the owner was back",
        SitterEndReason.MemberEnded => $"{Name(by)} ended it",
        SitterEndReason.AdminEnded => "an admin ended it",
        SitterEndReason.SitterEnded => "you ended it",
        SitterEndReason.NoMembers => "no members were left",
        _ => "sitters were turned off"
    };

    /// <summary>"2 threats and 1 death", or "nothing".</summary>
    public static string Counts(int threats, int fallen)
    {
        if (threats <= 0 && fallen <= 0) return "nothing";
        return $"{threats} {(threats == 1 ? "threat" : "threats")} and {fallen} {(fallen == 1 ? "death" : "deaths")}";
    }

    /// <summary>
    /// The mail the colony's members read when a sit ends. The text stays within <see cref="MailLimit"/> characters: a long
    /// colony label and long names are cut in steps until it fits.
    /// </summary>
    public static string Mail(string sitter, string colony, bool taken, long minutes, SitterEndReason reason, string? by,
        int threats, int fallen)
    {
        var stages = new[] { (60, 40), (40, 40), (25, 30), (10, 25) };
        var text = "";
        foreach (var (labelMax, nameMax) in stages)
        {
            var s = Cut(sitter, nameMax);
            var c = Cut(colony, labelMax);
            var why = Reason(reason, s, by == null ? null : Cut(by, nameMax));
            text = taken
                ? $"{s} ran {c} for {Duration(minutes * 60)} ({why}). Reported by the colony's machines: " +
                  $"{Counts(threats, fallen)}. Your History tab has the rest."
                : $"{s} did not take {c}. The sit ended ({why}).";
            if (text.Length <= MailLimit) return text;
        }

        return text.Substring(0, MailLimit);
    }

    // ---- Wire words of the end reason (the data of the colony.sitter_ended event) ----

    public static string Wire(SitterEndReason reason) => reason switch
    {
        SitterEndReason.NoMembers => "no_members",
        SitterEndReason.Expired => "expired",
        SitterEndReason.OwnerBack => "owner_back",
        SitterEndReason.MemberEnded => "member",
        SitterEndReason.AdminEnded => "admin",
        SitterEndReason.SitterEnded => "sitter",
        _ => "disabled"
    };

    public static bool TryParseWire(string? word, out SitterEndReason reason)
    {
        foreach (SitterEndReason r in Enum.GetValues(typeof(SitterEndReason)))
            if (Wire(r) == word)
            {
                reason = r;
                return true;
            }

        reason = SitterEndReason.Disabled;
        return false;
    }

    // ---- Shapes ----

    /// <summary>"6 h 10 m", "45 m"; a time under a minute reads "1 m".</summary>
    public static string Duration(long seconds)
    {
        var minutes = Math.Max(1, seconds / 60);
        var h = minutes / 60;
        var m = minutes % 60;
        if (h == 0) return m.ToString(CultureInfo.InvariantCulture) + " m";
        return m == 0
            ? h.ToString(CultureInfo.InvariantCulture) + " h"
            : h.ToString(CultureInfo.InvariantCulture) + " h " + m.ToString(CultureInfo.InvariantCulture) + " m";
    }

    /// <summary>The time as year-month-day and hour:minute; the texts add "UTC".</summary>
    public static string Time(DateTime utc) =>
        utc.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string Name(string? name) => EventText.Clean(name, 40);

    private static string Cut(string? text, int max) => EventText.Clean(text, max);
}

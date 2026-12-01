namespace Multiplayer.Common.Social;

/// <summary>
/// The texts of the distress call. The lines are built from the chat prefixes; the label is a colony label made of
/// usernames. The server sends the lines raw, so no key of the game's language files is used.
/// </summary>
public static class SocialTexts
{
    public static string KindWord(ColonyReportKind kind)
    {
        switch (kind)
        {
            case ColonyReportKind.Raid: return "a raid";
            case ColonyReportKind.Siege: return "a siege";
            case ColonyReportKind.Manhunters: return "a manhunter pack";
            case ColonyReportKind.Mechs: return "a mechanoid cluster";
            case ColonyReportKind.Infestation: return "an infestation";
            default: return "a major threat";
        }
    }

    public static string DistressLine(string label, ColonyReportKind kind) =>
        ChatPrefixes.Distress + PlayerText.Show(label) + " is under attack: " + KindWord(kind) + ". Ask in chat if you can help.";

    public static string DistressManual(string label) => ChatPrefixes.Distress + PlayerText.Show(label) + " asks for help.";

    public const string DistressSent = "Your call went out.";
    public const string DistressLimited = "Your colony called a moment ago. The others have it.";
    public const string DistressNoColony = "Distress calls are for colony players.";

    public const string DistressDescription = "Asks the friends who are online for help.";
    public const string ReportDescription = "Used by the game to report a fallen colonist. Nothing to type.";

    public const string DiscordDescription = "Link your Discord user id so that friends can ping you, or unlink it.";

    public const string DiscordPending =
        "Waiting for the owner. Once the owner approves it, friends who knock or plan can ping you on Discord. " +
        "The id stays on the server and is never shown.";

    public const string DiscordWaitingState = "Waiting for the owner.";
    public const string DiscordNoLinks = "No Discord links.";

    /// <summary>A line of the owner's list: the account, the id and whether it is approved. For the host only.</summary>
    public static string DiscordListLine(string account, string id, bool approved) =>
        account + ": " + id + (approved ? " (approved)" : " (waiting for approval)");

    public static string DiscordApproved(string account) => "Approved the Discord link of " + account + ".";
    public static string DiscordRefused(string account) => "Removed the Discord link of " + account + ".";
    public static string DiscordNothingPending(string account) => "There is no Discord link of " + account + " to change.";

    public const string DiscordBadId =
        "That is not a Discord user id. It has 17 to 20 digits. In Discord turn on Developer Mode, right click your name, Copy User ID.";

    public const string DiscordUnlinked = "Unlinked.";
    public const string DiscordLinkedState = "Linked.";
    public const string DiscordNotLinkedState = "Not linked.";
    public const string DiscordFull = "This server cannot link more Discord ids.";
    public const string DiscordPlayersOnly = "Discord links are for players.";

    public const string KnockDescription = "Ask a friend to play, in chat, on Discord or as mail.";
    public const string KnockUsage = "Usage: /knock <name> [text]";
    public const string KnockSelf = "You cannot knock yourself.";
    public const string KnockMany = "You knocked a lot. Try again later.";
    public const string KnockMailOff = "Notes and mail are off on this server, so a knock cannot wait as mail.";
    public const string KnockDefaultText = "would like to play";

    /// <summary>The line a friend who is online reads: <c>[Knock] ben would like to play: text.</c></summary>
    public static string KnockLine(string from, string text) =>
        ChatPrefixes.Knock + PlayerText.Show(from) + " " +
        (text.Length == 0 ? KnockDefaultText : "would like to play: " + PlayerText.Show(text)) + ".";

    public static string KnockBusy(string name) => name + " has been knocked a lot already. Try again later.";
    public static string KnockToldInChat(string name) => name + " was told in chat.";
    public static string KnockPinged(string name) => name + " was pinged on Discord.";
    public static string KnockWaitsAsMail(string name) => name + " has no Discord link, so your knock waits as mail.";
    public static string KnockRecent(string name) => "You knocked " + name + " a moment ago.";

    /// <summary>The text of the knock.sent event and of the Discord message. It holds no Discord id.</summary>
    public static string KnockEvent(string from, string to, string text) =>
        PlayerText.Show(from) + " knocked for " + PlayerText.Show(to) + ": " +
        (text.Length == 0 ? KnockDefaultText : PlayerText.Show(text)) + ".";

    /// <summary>The text of a knock that waits as mail.</summary>
    public static string KnockMailText(string text) => text.Length == 0 ? "Knock knock: " + KnockDefaultText + "." : "Knock knock: " + text;

    /// <summary>The text of the distress.called event for a call that was typed.</summary>
    public static string DistressManualEvent(string label) => PlayerText.Show(label) + " asks for help.";

    /// <summary>The text of the distress.called event.</summary>
    public static string DistressEvent(string label, ColonyReportKind kind) =>
        PlayerText.Show(label) + " is under attack: " + KindWord(kind) + ".";
}

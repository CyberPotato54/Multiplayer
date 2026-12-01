namespace Multiplayer.Server.Notes;

/// <summary>Every text of the notes module in one place. Player text is never part of these lines.</summary>
public static class MailTexts
{
    public const string Off = "Notes and mail are off on this server.";
    public const string OffDone = "Notes and mail are off. Nothing is delivered until an admin types /notes on.";
    public const string OnDone = "Notes and mail are on.";
    public const string AdminOnly = "Only an admin can do that.";
    public const string NoteUsage = "Type some text after /note.";
    public const string MailUsage = "Type a name and some text: /mail <name> <text>.";
    public const string NotesUsage = "Usage: /notes | /notes remove <n> | /notes clear | /notes on | /notes off";
    public const string RateLimited = "You left 6 notes and mails in the last 10 minutes. Try again in a few minutes.";
    public const string NoNotes = "There are no notes.";
    public const string NoNotesToRemove = "There are no notes to remove.";
    public const string NoMail = "You have no mail. The server owner can read stored mail.";
    public const string ConsoleHasNoMailbox = "The console has no mailbox. Use /mail <name> <text>.";
    public const string Hint =
        "Type /note <text> to leave a note for everyone, or /mail <name> <text> for one player.";

    public const string NoteDescription = "Leaves a note that every other player reads at the next join.";
    public const string NotesDescription =
        "Lists the notes, or removes one. Admins can clear them and switch them off.";
    public const string MailDescription =
        "Leaves mail for one player, or lists your mail. The server owner can read stored mail.";

    public static string NoteLeft(bool droppedOwn, bool discord) =>
        "Note left. The others see it when they next join." +
        (droppedOwn ? " Your oldest note was removed to make room." : "") +
        (discord ? " It is also posted to the group's Discord." : "");

    public static string NoteRemoved(long id) => $"Note {id} removed.";
    public static string NoNote(long id) => $"There is no note {id}.";
    public static string CannotRemove(long id) => $"Only the author or an admin can remove note {id}.";
    public static string NotesCleared(int count) => $"All {count} {(count == 1 ? "note" : "notes")} removed.";
    public static string NoPlayer(string name) => $"No player named {name} on this server.";
    public static string MailboxFull(string name) =>
        $"{name} has {MailboxStore.MaxUnreadPerRecipient} unread mails. Try again after {name} has read them.";
    public static string MailKept(string name) => $"Mail kept for {name}. {name} reads it at the next join.";
    public static string MailSentOnline(string name) => $"Mail sent to {name}, who is online now.";

    public static string NotesHeader(int shown, int total) =>
        shown == total ? $"Notes ({total}):" : $"Notes ({shown} of {total}):";

    public static string NoteLine(long id, string ago, string author, string text) => $"#{id}, {ago}, {author}: {text}";
    public static string NotesSinceHeader(int count) => $"Notes since you left ({count}):";
    public static string NoteJoinLine(string ago, string author, string text) => $"[Note, {ago}] {author}: {text}";
    public static string NoteLiveLine(string author, string text) => $"[Note] {author}: {text}";
    public static string MoreNotes(int count) => $"{count} more {(count == 1 ? "note" : "notes")}: type /notes.";
    public static string MailForYouHeader(int count) => $"Mail for you ({count}):";
    public static string MailJoinLine(string ago, string from, string text) => $"[Mail, {ago}] from {from}: {text}";
    public static string MailLiveLine(string from, string text) => $"[Mail] from {from}: {text}";
    public static string MoreMail(int count) => $"{count} more: type /mail.";
    public static string MailListHeader(int total, int unread) => $"Your mail ({total}, {unread} unread):";

    public const string NobodyJoined = "Nobody has joined yet.";
    public const string SeenDescription = "Lists every account with its last visit and whether it is online now.";
    public static string SeenHeader(int n) => n == 1 ? "Seen (1 account):" : $"Seen ({n} accounts):";
    public static string SeenOnline(string name) => $"- {name}: online now";
    public static string SeenAway(string name, string ago, string utc) => $"- {name}: {ago} ({utc})";
    public static string SeenMore(int n) => $"{n} more not shown.";

    public static string NotePostedEvent(string author, string text) => $"{author} left a note: {text}";
    public static string MailSentEvent(string from, string to) => $"{from} left mail for {to}.";
}

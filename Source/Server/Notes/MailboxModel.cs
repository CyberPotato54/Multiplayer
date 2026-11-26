namespace Multiplayer.Server.Notes;

/// <summary>
/// A note for every account. The author key is the account key, or <see cref="MailboxStore.ConsoleKey"/>.
/// </summary>
public sealed class Note
{
    public long Id;
    public DateTime Utc;
    public string AuthorKey = "";
    public string AuthorName = "";
    public string Text = "";
}

/// <summary>Mail for one account.</summary>
public sealed class MailItem
{
    public long Id;
    public DateTime Utc;
    public string FromKey = "";
    public string FromName = "";
    public string ToKey = "";
    public string Text = "";
    public DateTime? ReadUtc;

    public bool Unread => ReadUtc == null;
}

/// <summary>
/// What the store keeps about one account: its shown name, the newest note it has been given and when.
/// </summary>
public sealed class MailAccount
{
    public string Key = "";
    public string Name = "";
    public long NotesMark;
    public DateTime FirstSeenUtc;
    public DateTime LastSeenUtc;
    public bool HintGiven;
}

using System.Globalization;
using System.Text;
using Multiplayer.Common;
using Tomlyn;
using Tomlyn.Model;

namespace Multiplayer.Server.Notes;

/// <summary>
/// The notes and mail of a standalone server, kept in mailbox.toml in the data directory (outside Saved/, so a rollback
/// leaves it alone). Every bound of the design holds on each change. The file is written on the server thread with a
/// short countdown, as the faction memory does, and once more at stop.
/// </summary>
public sealed class MailboxStore
{
    public const string FileName = "mailbox.toml";
    public const string ConsoleKey = "*console";

    /// <summary>The unread mail a mailbox may hold beyond MaxUnreadPerRecipient, for the server's own summaries of a sit only.</summary>
    public const int SummaryReserve = 3;
    public const string ConsoleName = "Server";

    public const int MaxNotes = 50, MaxNotesPerAuthor = 10, MaxNoteLength = 200, MaxUnreadPerRecipient = 30,
        MaxMail = 200, MaxAccounts = 256, MaxFileBytes = 256 * 1024, NoteDays = 30, UnreadMailDays = 30,
        ReadMailDays = 7, PostWriteSeconds = 5, MarkWriteSeconds = 10, FileVersion = 1, NewAccountVisibleNotes = 3;

    private const int MaxNameLength = 40, MaxKeyLength = 64;

    private readonly string path;
    private readonly Func<DateTime> utcNow;
    private readonly int maxFileBytes;
    private readonly List<Note> notes = [];
    private readonly List<MailItem> mails = [];
    private readonly Dictionary<string, MailAccount> accounts = new();
    private long nextId = 1;
    private int writeCountdown;
    private bool dirty;
    private bool writesBlocked;

    public MailboxStore(string path, Func<DateTime> utcNow, int maxFileBytes = MaxFileBytes)
    {
        this.path = path;
        this.utcNow = utcNow;
        this.maxFileBytes = maxFileBytes;
    }

    /// <summary>How Load reads the file. A test replaces it to make the read fail.</summary>
    public Func<string, string> ReadText { get; set; } = p => File.ReadAllText(p, Encoding.UTF8);

    public bool Enabled { get; private set; } = true;
    public bool WriteFailing { get; private set; }
    public IReadOnlyList<Note> Notes => notes;
    public IReadOnlyList<MailItem> Mails => mails;
    public IReadOnlyCollection<MailAccount> Accounts => accounts.Values;

    /// <summary>The newest id handed out so far, for a note or a mail.</summary>
    public long LastId => nextId - 1;

    public void SetEnabled(bool on)
    {
        if (Enabled == on) return;
        Enabled = on;
        MarkDirty(PostWriteSeconds);
    }

    // ---- Changes ----

    /// <summary>
    /// Adds a note with the cleaned text; null when nothing is left of the text. droppedOwn says that the author's
    /// oldest note was removed to make room.
    /// </summary>
    public Note? AddNote(string authorKey, string authorName, string text, out bool droppedOwn)
    {
        droppedOwn = false;
        var clean = CleanText(text);
        if (clean.Length == 0) return null;

        Prune();
        var own = notes.Where(n => n.AuthorKey == authorKey).ToList();
        if (own.Count >= MaxNotesPerAuthor)
        {
            notes.Remove(own[0]);
            droppedOwn = true;
        }

        var note = new Note
        {
            Id = nextId++, Utc = utcNow(), AuthorKey = authorKey, AuthorName = authorName, Text = clean
        };
        notes.Add(note);
        while (notes.Count > MaxNotes) notes.RemoveAt(0);
        MarkDirty(PostWriteSeconds);
        return note;
    }

    /// <summary>Adds mail with the cleaned text; null when nothing is left of the text.</summary>
    public MailItem? AddMail(string fromKey, string fromName, string toKey, string text)
    {
        var clean = CleanText(text);
        if (clean.Length == 0) return null;

        Prune();
        var mail = new MailItem
        {
            Id = nextId++, Utc = utcNow(), FromKey = fromKey, FromName = fromName, ToKey = toKey, Text = clean
        };
        mails.Add(mail);
        while (mails.Count > MaxMail)
        {
            // Read mail goes first. Then the oldest unread mail of a player; the server's own mail (the sit summaries) is kept
            // for last, so other senders cannot push an unread summary out.
            var victim = mails.FirstOrDefault(m => !m.Unread && m != mail) ??
                         mails.FirstOrDefault(m => m.FromKey != ConsoleKey && m != mail) ??
                         mails.First(m => m != mail);
            mails.Remove(victim);
        }

        MarkDirty(PostWriteSeconds);
        return mail;
    }

    public int UnreadFor(string key) => mails.Count(m => m.ToKey == key && m.Unread);

    public Note? FindNote(long id) => notes.FirstOrDefault(n => n.Id == id);

    public bool RemoveNote(long id)
    {
        var note = FindNote(id);
        if (note == null) return false;
        notes.Remove(note);
        MarkDirty(PostWriteSeconds);
        return true;
    }

    public int ClearNotes()
    {
        var count = notes.Count;
        if (count == 0) return 0;
        notes.Clear();
        MarkDirty(PostWriteSeconds);
        return count;
    }

    public void MarkRead(MailItem mail)
    {
        if (!mail.Unread) return;
        mail.ReadUtc = utcNow();
        MarkDirty(MarkWriteSeconds);
    }

    public MailAccount? Account(string key) => accounts.TryGetValue(key, out var account) ? account : null;

    /// <summary>
    /// Finds or creates the account and notes that it was seen now. A new account's notes mark leaves the newest
    /// three notes above it, so a new friend reads those.
    /// </summary>
    public MailAccount Touch(string key, string name, out bool isNew)
    {
        var now = utcNow();
        var shown = EventText.Clean(name, MaxNameLength);
        if (accounts.TryGetValue(key, out var account))
        {
            isNew = false;
            if (account.Name != shown || account.LastSeenUtc != now) MarkDirty(MarkWriteSeconds);
            account.Name = shown;
            account.LastSeenUtc = now;
            return account;
        }

        isNew = true;
        account = new MailAccount { Key = key, Name = shown, FirstSeenUtc = now, LastSeenUtc = now };
        if (notes.Count > NewAccountVisibleNotes)
            account.NotesMark = notes[notes.Count - 1 - NewAccountVisibleNotes].Id;
        accounts[key] = account;
        while (accounts.Count > MaxAccounts)
        {
            var oldest = accounts.Values.Where(a => a != account).OrderBy(a => a.LastSeenUtc).First();
            accounts.Remove(oldest.Key);
        }

        MarkDirty(MarkWriteSeconds);
        return account;
    }

    /// <summary>
    /// A player left: the matching account's last visit is now. No match, no change. The match is by the cleaned shown
    /// name, so two accounts with the same cleaned name share the update.
    /// </summary>
    public void NoteLeft(string name)
    {
        var shown = EventText.Clean(name, MaxNameLength);
        var account = accounts.Values.FirstOrDefault(a => a.Name == shown);
        if (account == null) return;
        account.LastSeenUtc = utcNow();
        MarkDirty(MarkWriteSeconds);
    }

    /// <summary>Makes sure a write happens within the given seconds.</summary>
    public void MarkDirty(int seconds)
    {
        if (!dirty || seconds < writeCountdown) writeCountdown = seconds;
        dirty = true;
    }

    /// <summary>Drops what outlived its time.</summary>
    public void Prune()
    {
        var now = utcNow();
        var before = notes.Count + mails.Count;
        notes.RemoveAll(n => now - n.Utc > TimeSpan.FromDays(NoteDays));
        mails.RemoveAll(m => m.ReadUtc is { } read
            ? now - read > TimeSpan.FromDays(ReadMailDays)
            : now - m.Utc > TimeSpan.FromDays(UnreadMailDays));
        if (notes.Count + mails.Count != before) MarkDirty(PostWriteSeconds);
    }

    // ---- File ----

    public void OnSecond()
    {
        if (dirty && writeCountdown > 0 && --writeCountdown == 0) WriteNow();
    }

    public void Flush()
    {
        if (dirty) WriteNow();
    }

    private void WriteNow()
    {
        if (writesBlocked)
        {
            dirty = false;
            return;
        }

        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            AtomicFile.WriteText(path, Serialize(), durable: true, secret: true);
            dirty = false;
            writeCountdown = 0;
            if (WriteFailing)
            {
                WriteFailing = false;
                ServerLog.Log($"Notes: {FileName} was saved again.");
            }
        }
        catch (Exception e)
        {
            var reason = e is IOException or UnauthorizedAccessException ? e.Message : e.GetType().Name;
            if (!WriteFailing)
                ServerLog.Error($"Notes: could not save {FileName}: {reason}. The change is kept in memory and " +
                                "written at the next change or at stop.");
            WriteFailing = true;
            dirty = true;
            writeCountdown = PostWriteSeconds;
        }
    }

    /// <summary>The file's text. A text over the cap prunes the oldest notes and mail first.</summary>
    public string Serialize()
    {
        var text = Build();
        while (Encoding.UTF8.GetByteCount(text) > maxFileBytes)
        {
            var oldestNote = notes.Count > 0 ? notes[0] : null;
            var oldestMail = mails.Count > 0 ? mails[0] : null;
            if (oldestNote == null && oldestMail == null) break;
            if (oldestMail == null || oldestNote != null && oldestNote.Id < oldestMail.Id) notes.RemoveAt(0);
            else mails.RemoveAt(0);
            text = Build();
        }

        return text;
    }

    private string Build()
    {
        var root = new TomlTable
        {
            ["version"] = (long)FileVersion,
            ["enabled"] = Enabled,
            ["nextId"] = nextId
        };

        var noteArray = new TomlTableArray();
        foreach (var n in notes)
            noteArray.Add(new TomlTable
            {
                ["id"] = n.Id, ["utc"] = EventText.Utc(n.Utc), ["authorKey"] = n.AuthorKey,
                ["authorName"] = n.AuthorName, ["text"] = n.Text
            });
        if (noteArray.Count > 0) root["note"] = noteArray;

        var mailArray = new TomlTableArray();
        foreach (var m in mails)
        {
            var table = new TomlTable
            {
                ["id"] = m.Id, ["utc"] = EventText.Utc(m.Utc), ["fromKey"] = m.FromKey, ["fromName"] = m.FromName,
                ["toKey"] = m.ToKey, ["text"] = m.Text
            };
            if (m.ReadUtc is { } read) table["read"] = EventText.Utc(read);
            mailArray.Add(table);
        }

        if (mailArray.Count > 0) root["mail"] = mailArray;

        var accountArray = new TomlTableArray();
        foreach (var a in accounts.Values.OrderBy(a => a.FirstSeenUtc).ThenBy(a => a.Key, StringComparer.Ordinal))
            accountArray.Add(new TomlTable
            {
                ["key"] = a.Key, ["name"] = a.Name, ["notesMark"] = a.NotesMark,
                ["firstSeen"] = EventText.Utc(a.FirstSeenUtc), ["lastSeen"] = EventText.Utc(a.LastSeenUtc),
                ["hintGiven"] = a.HintGiven
            });
        if (accountArray.Count > 0) root["account"] = accountArray;

        return "# mailbox.toml: notes and mail of this server. Written by the server; the server owner can read it.\n" +
               Toml.FromModel(root);
    }

    /// <summary>
    /// Reads the file. A missing file is an empty store. A file that does not parse or cannot be read is set aside as
    /// mailbox.toml.bad, and the store starts empty. When it cannot be set aside either, the store writes nothing until
    /// the next start, so the file is never replaced.
    /// </summary>
    public void Load()
    {
        if (!File.Exists(path)) return;

        string? problem;
        try
        {
            problem = TryParse(ReadText(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = "the file could not be read";
        }

        if (problem == null) return;

        notes.Clear();
        mails.Clear();
        accounts.Clear();
        nextId = 1;
        Enabled = true;
        ServerLog.Error($"Notes: {FileName} could not be read ({problem}). It is kept as {FileName}.bad.");
        try
        {
            File.Copy(path, path + ".bad", true);
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            writesBlocked = true;
            ServerLog.Error($"Notes: could not set {FileName} aside: {e.Message}. " +
                            "Nothing is written until the next start.");
        }
    }

    private string? TryParse(string text)
    {
        TomlTable root;
        try
        {
            root = Toml.ToModel(text);
        }
        catch (TomlException)
        {
            return "it does not parse";
        }

        try
        {
            if (!root.TryGetValue("version", out var version) || version is not long v || v != FileVersion)
                return "unknown version";
            if (!root.TryGetValue("nextId", out var next) || next is not long id || id < 1) return "bad nextId";
            var enabled = !root.TryGetValue("enabled", out var e) || e is not bool b || b;

            var newNotes = new List<Note>();
            foreach (var t in Tables(root, "note"))
                newNotes.Add(new Note
                {
                    Id = Int(t, "id"), Utc = Time(t, "utc"), AuthorKey = Str(t, "authorKey", MaxKeyLength),
                    AuthorName = Str(t, "authorName", MaxNameLength), Text = Str(t, "text", MaxNoteLength)
                });

            var newMails = new List<MailItem>();
            foreach (var t in Tables(root, "mail"))
                newMails.Add(new MailItem
                {
                    Id = Int(t, "id"), Utc = Time(t, "utc"), FromKey = Str(t, "fromKey", MaxKeyLength),
                    FromName = Str(t, "fromName", MaxNameLength), ToKey = Str(t, "toKey", MaxKeyLength),
                    Text = Str(t, "text", MaxNoteLength),
                    ReadUtc = t.ContainsKey("read") ? Time(t, "read") : null
                });

            var newAccounts = new List<MailAccount>();
            foreach (var t in Tables(root, "account"))
                newAccounts.Add(new MailAccount
                {
                    Key = Str(t, "key", MaxKeyLength), Name = Str(t, "name", MaxNameLength),
                    NotesMark = Int(t, "notesMark"), FirstSeenUtc = Time(t, "firstSeen"),
                    LastSeenUtc = Time(t, "lastSeen"),
                    HintGiven = t.TryGetValue("hintGiven", out var h) && h is true
                });

            var top = Math.Max(newNotes.Select(n => n.Id).DefaultIfEmpty(0).Max(),
                newMails.Select(m => m.Id).DefaultIfEmpty(0).Max());
            notes.Clear();
            notes.AddRange(newNotes.OrderBy(n => n.Id));
            mails.Clear();
            mails.AddRange(newMails.OrderBy(m => m.Id));
            accounts.Clear();
            foreach (var a in newAccounts) accounts[a.Key] = a;
            nextId = Math.Max(id, top + 1);
            Enabled = enabled;
            return null;
        }
        catch (FormatException ex)
        {
            return ex.Message;
        }
    }

    private static IEnumerable<TomlTable> Tables(TomlTable root, string key)
    {
        if (!root.TryGetValue(key, out var value)) return [];
        if (value is TomlTableArray array) return array;
        throw new FormatException($"{key} is not a table list");
    }

    private static long Int(TomlTable t, string key) =>
        t.TryGetValue(key, out var v) && v is long l
            ? l
            : throw new FormatException($"{key} is missing or not a number");

    private static string Str(TomlTable t, string key, int max) =>
        t.TryGetValue(key, out var v) && v is string s
            ? s.Length <= max * 2 ? s : s.Substring(0, max * 2)
            : throw new FormatException($"{key} is missing or not text");

    private static DateTime Time(TomlTable t, string key) =>
        DateTime.TryParseExact(Str(t, key, 40), "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc)
            ? utc
            : throw new FormatException($"{key} is not a time");

    /// <summary>The note and mail text as the store keeps it: cleaned, trimmed and cut.</summary>
    public static string CleanText(string? text) => EventText.Clean(text, MaxNoteLength).Trim();
}

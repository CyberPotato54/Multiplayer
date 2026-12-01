using System.Globalization;
using System.Text;
using Multiplayer.Common;
using Tomlyn;
using Tomlyn.Model;

namespace Multiplayer.Server.Notes;

public sealed record JournalEntry(DateTime Utc, string Kind, string Name, string Text);

/// <summary>
/// journal.toml: what happened on the server that friends would want to hear about, bounded and private. It sits in the
/// data directory outside Saved/, so a rollback leaves it alone. It is written with the same short countdown as
/// mailbox.toml and once more at stop. A missing or damaged file never stops the server: the journal starts empty.
/// </summary>
public sealed class JournalStore
{
    public const string FileName = "journal.toml";
    public const int MaxEntries = 200, MaxDays = 30, MaxFileBytes = 64 * 1024, FileVersion = 1, WriteSeconds = 10;
    /// <summary>The largest file Load reads: twice the size the server writes, as slack.</summary>
    public const int MaxLoadBytes = 2 * MaxFileBytes;
    private const int MaxNameLength = 40, MaxTextLength = 40;
    public static readonly string[] Kinds = ["joined", "started", "rollback", "mods", "distress"];

    private readonly string path;
    private readonly Func<DateTime> utcNow;
    private readonly List<JournalEntry> entries = [];
    private int writeCountdown;
    private bool dirty;
    private bool writesBlocked;
    private int pruneCountdown;

    public JournalStore(string path, Func<DateTime> utcNow)
    {
        this.path = path;
        this.utcNow = utcNow;
    }

    /// <summary>How Load reads the file. A test replaces it to make the read fail.</summary>
    public Func<string, string> ReadText { get; set; } = p => File.ReadAllText(p, Encoding.UTF8);

    public bool WriteFailing { get; private set; }
    public IReadOnlyList<JournalEntry> Entries => entries;

    /// <summary>Adds an entry of a known kind with cleaned name and text. An unknown kind is refused.</summary>
    public void Add(string kind, string name = "", string text = "")
    {
        if (Array.IndexOf(Kinds, kind) < 0) return;
        entries.Add(new JournalEntry(utcNow(), kind, EventText.Clean(name, MaxNameLength),
            EventText.Clean(text, MaxTextLength)));
        while (entries.Count > MaxEntries) entries.RemoveAt(0);
        MarkDirty(WriteSeconds);
    }

    /// <summary>Drops entries older than MaxDays.</summary>
    public void Prune()
    {
        var now = utcNow();
        if (entries.RemoveAll(e => now - e.Utc > TimeSpan.FromDays(MaxDays)) > 0) MarkDirty(WriteSeconds);
    }

    private void MarkDirty(int seconds)
    {
        if (!dirty || seconds < writeCountdown) writeCountdown = seconds;
        dirty = true;
    }

    public void OnSecond()
    {
        if (++pruneCountdown >= 60)
        {
            pruneCountdown = 0;
            Prune();
        }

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
            writeCountdown = WriteSeconds;
        }
    }

    /// <summary>The file's text. A text over the cap drops the oldest entries first.</summary>
    public string Serialize()
    {
        var text = Build();
        while (Encoding.UTF8.GetByteCount(text) > MaxFileBytes && entries.Count > 0)
        {
            entries.RemoveAt(0);
            text = Build();
        }

        return text;
    }

    private string Build()
    {
        var root = new TomlTable { ["version"] = (long)FileVersion };
        var array = new TomlTableArray();
        foreach (var e in entries)
        {
            var table = new TomlTable { ["utc"] = EventText.Utc(e.Utc), ["kind"] = e.Kind };
            if (e.Name.Length > 0) table["name"] = e.Name;
            if (e.Text.Length > 0) table["text"] = e.Text;
            array.Add(table);
        }

        if (array.Count > 0) root["entry"] = array;
        return "# journal.toml: what happened on this server, kept 30 days. Written by the server; " +
               "the server owner can read it.\n" + Toml.FromModel(root);
    }

    /// <summary>
    /// Reads the file. A missing file is an empty journal. A file that does not parse or cannot be read is set aside as
    /// journal.toml.bad and the journal starts empty, with one log line. When it cannot be set aside either, nothing is
    /// written until the next start, so the file is never replaced.
    /// </summary>
    public void Load()
    {
        if (!File.Exists(path)) return;

        string? problem;
        try
        {
            // The size is checked before the file is read, so a huge file never enters memory.
            problem = new FileInfo(path).Length > MaxLoadBytes ? "it is too large" : TryParse(ReadText(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = "the file could not be read";
        }

        if (problem == null) return;

        entries.Clear();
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

            var loaded = new List<JournalEntry>();
            if (root.TryGetValue("entry", out var value))
            {
                if (value is not TomlTableArray array) throw new FormatException("entry is not a table list");
                foreach (var t in array)
                {
                    var kind = Str(t, "kind", 16, required: true);
                    if (Array.IndexOf(Kinds, kind) < 0) continue;
                    loaded.Add(new JournalEntry(Time(t, "utc"), kind,
                        EventText.Clean(Str(t, "name", MaxNameLength * 2, false), MaxNameLength),
                        EventText.Clean(Str(t, "text", MaxTextLength * 2, false), MaxTextLength)));
                }
            }

            entries.Clear();
            entries.AddRange(loaded.OrderBy(e => e.Utc).TakeLast(MaxEntries));
            return null;
        }
        catch (FormatException ex)
        {
            return ex.Message;
        }
    }

    private static string Str(TomlTable t, string key, int max, bool required)
    {
        if (!t.TryGetValue(key, out var v))
            return required ? throw new FormatException($"{key} is missing") : "";
        if (v is not string s) throw new FormatException($"{key} is not text");
        return s.Length <= max ? s : s.Substring(0, max);
    }

    private static DateTime Time(TomlTable t, string key) =>
        DateTime.TryParseExact(Str(t, key, 40, true), "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc)
            ? utc
            : throw new FormatException($"{key} is not a time");
}

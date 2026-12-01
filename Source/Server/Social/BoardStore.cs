using System.Globalization;
using Multiplayer.Common;
using Multiplayer.Common.Social;
using Tomlyn.Model;

namespace Multiplayer.Server.Social;

/// <summary>
/// The lines of the board, kept in the [board] section of social.toml. A line goes 14 days after it was posted, or 24 hours
/// after it was marked filled. With the file over its size cap the oldest lines are dropped first. Memory only changes here.
/// </summary>
public sealed class BoardStore
{
    public const int MaxStored = 80, MaxNameLength = 40, MaxKeyLength = 64;

    private readonly SocialFile file;
    private readonly List<BoardLine> lines = [];
    private int nextId = 1;

    public BoardStore(SocialFile file)
    {
        this.file = file;
        file.Register("board", Build, Apply, () =>
        {
            lines.Clear();
            nextId = 1;
        }, ShrinkOne);
    }

    /// <summary>All lines, the oldest first.</summary>
    public IReadOnlyList<BoardLine> Lines => lines;

    public BoardLine Add(BoardKind kind, string key, string name, string text, DateTime nowUtc)
    {
        var line = new BoardLine
        {
            Id = nextId++, Kind = kind, Key = key, Name = PlayerText.Clean(name, MaxNameLength), Text = PlayerText.Clean(text, BoardRules.MaxText), CreatedUtc = nowUtc
        };
        lines.Add(line);
        file.MarkDirty();
        return line;
    }

    public bool Remove(BoardLine line)
    {
        if (!lines.Remove(line)) return false;
        file.MarkDirty();
        return true;
    }

    public void MarkFilled(BoardLine line, DateTime nowUtc)
    {
        line.FilledUtc = nowUtc;
        file.MarkDirty();
    }

    public int Prune(DateTime nowUtc)
    {
        var removed = lines.RemoveAll(l => BoardRules.Expired(l, nowUtc));
        if (removed > 0) file.MarkDirty();
        return removed;
    }

    private bool ShrinkOne()
    {
        if (lines.Count == 0) return false;
        lines.RemoveAt(0);
        return true;
    }

    private object? Build()
    {
        if (lines.Count == 0) return null;
        var array = new TomlTableArray();
        foreach (var l in lines)
        {
            var table = new TomlTable
            {
                ["id"] = (long)l.Id, ["kind"] = (long)l.Kind, ["key"] = l.Key, ["name"] = l.Name, ["text"] = l.Text,
                ["created"] = EventText.Utc(l.CreatedUtc)
            };
            if (l.FilledUtc is { } filled) table["filled"] = EventText.Utc(filled);
            array.Add(table);
        }

        return array;
    }

    private void Apply(object? value)
    {
        var loaded = new List<BoardLine>();
        if (value != null)
        {
            if (value is not TomlTableArray array || array.Count > MaxStored) throw new FormatException("board");
            foreach (var t in array)
            {
                var kind = Int(t, "kind", 1, 2);
                var line = new BoardLine
                {
                    Id = (int)Int(t, "id", 1, int.MaxValue), Kind = (BoardKind)kind, Key = Text(t, "key", MaxKeyLength, false),
                    Name = PlayerText.Clean(Text(t, "name", MaxNameLength * 2, true), MaxNameLength),
                    Text = PlayerText.Clean(Text(t, "text", BoardRules.MaxText * 2, false), BoardRules.MaxText),
                    CreatedUtc = Time(Text(t, "created", 40, false), "created")
                };
                if (t.ContainsKey("filled")) line.FilledUtc = Time(Text(t, "filled", 40, false), "filled");
                loaded.Add(line);
            }
        }

        lines.Clear();
        lines.AddRange(loaded.OrderBy(l => l.Id));
        nextId = lines.Count == 0 ? 1 : lines.Max(l => l.Id) + 1;
    }

    private static long Int(TomlTable t, string key, long min, long max) =>
        t.TryGetValue(key, out var v) && v is long n && n >= min && n <= max ? n : throw new FormatException(key);

    private static string Text(TomlTable t, string key, int max, bool allowEmpty)
    {
        if (!t.TryGetValue(key, out var v) || v is not string s || s.Length > max) throw new FormatException(key);
        if (s.Length == 0 && !allowEmpty) throw new FormatException(key);
        return s;
    }

    private static DateTime Time(string text, string key) =>
        DateTime.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc)
            ? utc
            : throw new FormatException(key);
}

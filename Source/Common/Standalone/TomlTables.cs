using System;
using System.Collections.Generic;
using System.Linq;
using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Syntax;

namespace Multiplayer.Common;

/// <summary>
/// Reads the tables of a settings file. A reader claims a table by name and reads its keys; Finish then reports the
/// keys and tables that nobody read. Every problem names the file, the line, the table and the key, never a value.
/// </summary>
public sealed class TomlTables
{
    private readonly string fileName;
    private readonly TomlTable root;
    private readonly Dictionary<string, int> lines = new();
    private readonly Dictionary<string, TableReader> claimed = new();
    private readonly List<string> claimOrder = new();

    internal TomlTable Root => root;

    /// <summary>The first problem recorded so far.</summary>
    public SettingsProblem? Problem { get; private set; }

    private TomlTables(string fileName, TomlTable root)
    {
        this.fileName = fileName;
        this.root = root;
    }

    public static TomlTables Create(string text, string fileName = "settings.toml")
    {
        var doc = Toml.Parse(text);
        if (doc.HasErrors)
        {
            var tables = new TomlTables(fileName, new TomlTable());
            tables.Problem = new SettingsProblem(fileName, FirstErrorLine(doc), null, null,
                SettingsProblemKind.SyntaxError);
            return tables;
        }

        TomlTable model;
        try
        {
            model = Toml.ToModel(text);
        }
        catch (TomlException)
        {
            var failed = new TomlTables(fileName, new TomlTable());
            failed.Problem = new SettingsProblem(fileName, null, null, null, SettingsProblemKind.SyntaxError);
            return failed;
        }

        var result = new TomlTables(fileName, model);
        result.MapLines(doc);
        return result;
    }

    private static int? FirstErrorLine(DocumentSyntax doc)
    {
        foreach (var message in doc.Diagnostics)
            return message.Span.Start.Line + 1;
        return null;
    }

    private void MapLines(DocumentSyntax doc)
    {
        // A root key with a dotted name or an inline table value makes a root table too: map its first segment.
        foreach (var kv in doc.KeyValues)
        {
            var key = KeyText(kv.Key);
            if (key == null) continue;
            var line = kv.Span.Start.Line + 1;
            if (!lines.ContainsKey(key)) lines[key] = line;
            var head = key.Split('.')[0];
            if (!lines.ContainsKey(head)) lines[head] = line;
        }

        foreach (var table in doc.Tables)
        {
            var name = KeyText(table.Name);
            if (name == null) continue;
            if (!lines.ContainsKey(name)) lines[name] = table.Span.Start.Line + 1;
            // A table that exists only through a dotted header, such as [foo.bar] with no [foo].
            var tableHead = name.Split('.')[0];
            if (!lines.ContainsKey(tableHead)) lines[tableHead] = table.Span.Start.Line + 1;
            foreach (var item in table.Items)
            {
                if (item is not KeyValueSyntax kv) continue;
                var key = KeyText(kv.Key);
                if (key == null) continue;
                var full = name + "." + key;
                if (!lines.ContainsKey(full)) lines[full] = kv.Span.Start.Line + 1;
            }
        }
    }

    private static string? KeyText(KeySyntax? key)
    {
        if (key == null) return null;
        var text = key.ToString().Trim();
        return text.Length == 0 ? null : text.Replace("\"", "");
    }

    internal int? LineOf(string path) => lines.TryGetValue(path, out var line) ? line : null;

    internal void Record(SettingsProblem problem) => Problem ??= problem;

    /// <summary>Says whether the file has a table of this name. It claims nothing.</summary>
    public bool HasTable(string name) => root.TryGetValue(name, out var value) && value is TomlTable;

    /// <summary>Claims the table. A missing table reads as empty.</summary>
    public TableReader Table(string name)
    {
        if (claimed.TryGetValue(name, out var existing)) return existing;

        TomlTable table;
        if (root.TryGetValue(name, out var value))
        {
            if (value is TomlTable t)
            {
                table = t;
            }
            else
            {
                Record(new SettingsProblem(fileName, null, name, null, SettingsProblemKind.WrongType));
                table = new TomlTable();
            }
        }
        else
        {
            table = new TomlTable();
        }

        var reader = new TableReader(this, fileName, name, table);
        claimed[name] = reader;
        claimOrder.Add(name);
        return reader;
    }

    /// <summary>Adds unknown keys and unclaimed tables to the problem. Returns <see cref="Problem"/>.</summary>
    public SettingsProblem? Finish()
    {
        if (Problem != null) return Problem;

        SettingsProblem? best = null;
        var bestLine = int.MaxValue;

        void Consider(SettingsProblem candidate)
        {
            var line = candidate.Line ?? int.MaxValue;
            if (best == null || line < bestLine)
            {
                best = candidate;
                bestLine = line;
            }
        }

        foreach (var name in claimOrder)
        {
            var reader = claimed[name];
            var unread = reader.FirstUnreadKey();
            if (unread == null) continue;
            var line = LineOf(name + "." + unread) ?? LineOf(name);
            Consider(new SettingsProblem(fileName, line, name, null, SettingsProblemKind.UnknownKey));
        }

        foreach (var pair in root)
        {
            if (claimed.ContainsKey(pair.Key)) continue;
            if (pair.Value is not (TomlTable or TomlTableArray)) continue;
            Consider(new SettingsProblem(fileName, LineOf(pair.Key), null, null, SettingsProblemKind.UnknownTable));
        }

        if (best != null) Record(best);
        return Problem;
    }
}

/// <summary>
/// Reads the keys of one table. The methods String and Enum shadow System.String and System.Enum in this class, so
/// the body writes string.Join and System.Enum.GetNames.
/// </summary>
public sealed class TableReader
{
    private readonly TomlTables owner;
    private readonly string file;
    private readonly string name;
    private readonly TomlTable table;
    private readonly HashSet<string> read = new();

    internal TableReader(TomlTables owner, string file, string name, TomlTable table)
    {
        this.owner = owner;
        this.file = file;
        this.name = name;
        this.table = table;
    }

    internal string? FirstUnreadKey() => table.Keys.FirstOrDefault(k => !read.Contains(k));

    /// <summary>Says whether the table holds the key. It marks nothing as read.</summary>
    public bool Has(string key) => table.ContainsKey(key);

    public void Problem(string key, SettingsProblemKind kind) =>
        owner.Record(new SettingsProblem(file, null, name, key, kind));

    private bool TryGet(string key, out object? value)
    {
        read.Add(key);
        value = null;
        if (owner.Problem != null) return false;
        return table.TryGetValue(key, out value);
    }

    public bool Bool(string key, bool def)
    {
        if (!TryGet(key, out var value)) return def;
        if (value is bool b) return b;
        Problem(key, SettingsProblemKind.WrongType);
        return def;
    }

    public int Int(string key, int def, int min, int max)
    {
        if (!TryGet(key, out var value)) return def;
        if (value is not long n)
        {
            Problem(key, SettingsProblemKind.WrongType);
            return def;
        }

        if (n < min || n > max)
        {
            Problem(key, SettingsProblemKind.OutOfRange);
            return def;
        }

        return (int)n;
    }

    public string String(string key, string def)
    {
        if (!TryGet(key, out var value)) return def;
        if (value is string s) return s;
        Problem(key, SettingsProblemKind.WrongType);
        return def;
    }

    public T Enum<T>(string key, T def) where T : struct, Enum
    {
        if (!TryGet(key, out var value)) return def;
        if (value is not string s)
        {
            Problem(key, SettingsProblemKind.WrongType);
            return def;
        }

        foreach (var name in System.Enum.GetNames(typeof(T)))
            if (string.Equals(name, s, StringComparison.OrdinalIgnoreCase))
                return (T)System.Enum.Parse(typeof(T), name);

        Problem(key, SettingsProblemKind.ValueNotAllowed);
        return def;
    }

    public IReadOnlyList<string> Strings(string key, int maxCount, int maxLength)
    {
        if (!TryGet(key, out var value)) return Array.Empty<string>();
        if (value is not TomlArray array)
        {
            Problem(key, SettingsProblemKind.WrongType);
            return Array.Empty<string>();
        }

        if (array.Count > maxCount)
        {
            Problem(key, SettingsProblemKind.TooManyEntries);
            return Array.Empty<string>();
        }

        var result = new List<string>();
        foreach (var element in array)
        {
            if (element is not string s)
            {
                Problem(key, SettingsProblemKind.WrongType);
                return Array.Empty<string>();
            }

            if (s.Length > maxLength)
            {
                Problem(key, SettingsProblemKind.TooLong);
                return Array.Empty<string>();
            }

            result.Add(s);
        }

        return result;
    }
}

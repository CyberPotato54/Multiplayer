using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Syntax;

namespace Multiplayer.Common;

/// <summary>Reads and writes players.toml. A problem names the file, the line, the entry and the key, never a value.</summary>
public static class AccountFile
{
    public const string FileName = "players.toml";
    public const int Version = 1, MaxEntries = 256, MaxBanReasonLength = 100, MaxDevices = 8;
    public static readonly Regex KeyPattern = new("^[a-z0-9_]{3,15}\\z");

    private const int MaxDateLength = 32;

    private static readonly string[] KnownKeys =
        { "name", "hash", "passwordSet", "devices", "admin", "banned", "banReason", "created" };

    public static bool IsValidBanReason(string? reason)
    {
        if (reason == null) return true;
        if (reason.Length > MaxBanReasonLength) return false;
        foreach (var c in reason)
            if (char.IsControl(c)) return false;
        return true;
    }

    public static SettingsProblem? Parse(string text, out List<Account> accounts)
    {
        accounts = new List<Account>();

        var doc = Toml.Parse(text);
        if (doc.HasErrors)
        {
            int? errorLine = null;
            foreach (var message in doc.Diagnostics)
            {
                errorLine = message.Span.Start.Line + 1;
                break;
            }

            return Problem(errorLine, null, null, SettingsProblemKind.SyntaxError);
        }

        TomlTable root;
        try
        {
            root = Toml.ToModel(text);
        }
        catch (TomlException)
        {
            return Problem(null, null, null, SettingsProblemKind.SyntaxError);
        }

        var lines = MapLines(doc);
        int? LineOf(string path) => lines.TryGetValue(path, out var line) ? line : null;

        // File level, in file order: the first problem by line.
        var fileLevel = new List<(int? Line, SettingsProblem Problem)>();
        foreach (var pair in root)
        {
            var line = LineOf(pair.Key);
            if (pair.Key == "version")
            {
                if (pair.Value is long v)
                {
                    if (v != Version)
                        fileLevel.Add((line, Problem(line, null, "version", SettingsProblemKind.UnsupportedVersion)));
                }
                else
                {
                    fileLevel.Add((line, Problem(line, null, "version", SettingsProblemKind.WrongType)));
                }
            }
            else if (pair.Key == "players")
            {
                if (pair.Value is not TomlTable)
                    fileLevel.Add((line, Problem(line, null, "players", SettingsProblemKind.WrongType)));
            }
            else
            {
                var kind = pair.Value is TomlTable ? SettingsProblemKind.UnknownTable : SettingsProblemKind.UnknownKey;
                fileLevel.Add((line, Problem(line, null, null, kind)));
            }
        }

        if (fileLevel.Count > 0)
            return fileLevel.OrderBy(p => p.Line ?? int.MaxValue).First().Problem;

        root.TryGetValue("players", out var playersValue);
        var players = playersValue as TomlTable ?? new TomlTable();
        if (players.Count > MaxEntries)
            return Problem(null, null, null, SettingsProblemKind.TooManyEntries);

        var parsed = new List<Account>();
        foreach (var name in players.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var path = "players." + name;
            var entryLine = LineOf(path);
            if (!KeyPattern.IsMatch(name))
                return Problem(entryLine, null, null, SettingsProblemKind.NameDoesNotMatchTable);
            if (players[name] is not TomlTable entry)
                return Problem(entryLine, null, null, SettingsProblemKind.WrongType);

            var problem = ParseEntry(name, path, entry, LineOf, out var account);
            if (problem != null) return problem;
            parsed.Add(account!);
        }

        accounts = parsed;
        return null;
    }

    private static SettingsProblem? ParseEntry(string key, string path, TomlTable entry, Func<string, int?> lineOf,
        out Account? account)
    {
        account = null;

        SettingsProblem Bad(string? field, SettingsProblemKind kind) =>
            Problem(field == null ? lineOf(path) : lineOf(path + "." + field), path, field, kind);

        // Unknown keys, in file order (by line, then by position in the table).
        var unknown = entry.Keys.Where(k => Array.IndexOf(KnownKeys, k) < 0)
            .Select((k, i) => (Key: k, Line: lineOf(path + "." + k), Index: i))
            .OrderBy(x => x.Line ?? int.MaxValue).ThenBy(x => x.Index).ToList();
        if (unknown.Count > 0)
            return Problem(unknown[0].Line, path, null, SettingsProblemKind.UnknownKey);

        var name = key;
        if (entry.TryGetValue("name", out var nameValue))
        {
            if (nameValue is not string n) return Bad("name", SettingsProblemKind.WrongType);
            if (!Account.IsValidName(n)) return Bad("name", SettingsProblemKind.ValueNotAllowed);
            if (Account.KeyOf(n) != key) return Bad("name", SettingsProblemKind.NameDoesNotMatchTable);
            name = n;
        }

        string? hash = null;
        if (entry.TryGetValue("hash", out var hashValue))
        {
            if (hashValue is not string h) return Bad("hash", SettingsProblemKind.WrongType);
            if (!PasswordHash.TryParse(h, out _, out _, out _)) return Bad("hash", SettingsProblemKind.HashDoesNotParse);
            hash = h;
        }

        string? passwordSet = null;
        if (entry.TryGetValue("passwordSet", out var setValue))
        {
            if (setValue is not string s) return Bad("passwordSet", SettingsProblemKind.WrongType);
            if (!IsPlainText(s, MaxDateLength) || hash == null)
                return Bad("passwordSet", SettingsProblemKind.ValueNotAllowed);
            passwordSet = s;
        }

        var devices = new List<string>();
        if (entry.TryGetValue("devices", out var devicesValue))
        {
            if (devicesValue is not TomlArray array) return Bad("devices", SettingsProblemKind.WrongType);
            if (array.Count > MaxDevices) return Bad("devices", SettingsProblemKind.TooManyEntries);
            foreach (var item in array)
            {
                if (item is not string d) return Bad("devices", SettingsProblemKind.WrongType);
                if (!IsDeviceHash(d)) return Bad("devices", SettingsProblemKind.ValueNotAllowed);
                devices.Add(d);
            }

            if (hash == null) devices.Clear();
        }

        var admin = false;
        if (entry.TryGetValue("admin", out var adminValue))
        {
            if (adminValue is not bool a) return Bad("admin", SettingsProblemKind.WrongType);
            if (a && hash == null) return Bad("admin", SettingsProblemKind.AdminWithoutLogin);
            admin = a;
        }

        var banned = false;
        if (entry.TryGetValue("banned", out var bannedValue))
        {
            if (bannedValue is not bool b) return Bad("banned", SettingsProblemKind.WrongType);
            banned = b;
        }

        string? banReason = null;
        if (entry.TryGetValue("banReason", out var reasonValue))
        {
            if (reasonValue is not string r) return Bad("banReason", SettingsProblemKind.WrongType);
            if (r.Length > MaxBanReasonLength) return Bad("banReason", SettingsProblemKind.TooLong);
            if (!IsValidBanReason(r)) return Bad("banReason", SettingsProblemKind.ValueNotAllowed);
            banReason = r;
        }

        string? created = null;
        if (entry.TryGetValue("created", out var createdValue))
        {
            if (createdValue is not string c) return Bad("created", SettingsProblemKind.WrongType);
            if (!IsPlainText(c, MaxDateLength)) return Bad("created", SettingsProblemKind.ValueNotAllowed);
            created = c;
        }

        account = new Account(key, name, hash, passwordSet, admin, banned, banReason, created,
            devices.Count == 0 ? null : devices.ToArray());
        return null;
    }

    private static bool IsPlainText(string text, int maxLength)
    {
        if (text.Length > maxLength) return false;
        foreach (var c in text)
            if (char.IsControl(c)) return false;
        return true;
    }

    private static bool IsDeviceHash(string text)
    {
        if (text.Length != 44) return false;
        try
        {
            return Convert.FromBase64String(text).Length == 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static SettingsProblem Problem(int? line, string? table, string? key, SettingsProblemKind kind) =>
        new(FileName, line, table, key, kind);

    internal static Dictionary<string, int> MapLines(DocumentSyntax doc)
    {
        var lines = new Dictionary<string, int>(StringComparer.Ordinal);

        void Add(string path, int line)
        {
            if (!lines.ContainsKey(path)) lines[path] = line;
        }

        foreach (var kv in doc.KeyValues)
        {
            var key = KeyText(kv.Key);
            if (key == null) continue;
            var line = kv.Span.Start.Line + 1;
            Add(key, line);
            Add(key.Split('.')[0], line);
        }

        foreach (var table in doc.Tables)
        {
            var name = KeyText(table.Name);
            if (name == null) continue;
            var line = table.Span.Start.Line + 1;
            Add(name, line);
            var parts = name.Split('.');
            for (var i = 1; i < parts.Length; i++) Add(string.Join(".", parts, 0, i), line);
            foreach (var item in table.Items)
            {
                if (item is not KeyValueSyntax kv) continue;
                var key = KeyText(kv.Key);
                if (key != null) Add(name + "." + key, kv.Span.Start.Line + 1);
            }
        }

        return lines;
    }

    private static string? KeyText(KeySyntax? key)
    {
        if (key == null) return null;
        var text = key.ToString().Trim();
        return text.Length == 0 ? null : text.Replace("\"", "");
    }

    public static string Serialize(IReadOnlyList<Account> accounts)
    {
        var sb = new StringBuilder();
        sb.Append("# players.toml: one entry per player. The server rewrites this file.\n");
        sb.Append("# Hand edits: see \"Editing players.toml\" in docs/hosting-unraid.md.\n");
        sb.Append("version = 1\n\n");

        foreach (var a in accounts.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            sb.Append("[players.").Append(a.Key).Append("]\n");
            sb.Append("name = ").Append(Quote(a.Name)).Append('\n');
            if (a.Hash != null)
            {
                sb.Append("hash = ").Append(Quote(a.Hash)).Append('\n');
                if (a.PasswordSet != null) sb.Append("passwordSet = ").Append(Quote(a.PasswordSet)).Append('\n');
                if (a.Devices.Count > 0)
                    sb.Append("devices = [").Append(string.Join(", ", a.Devices.Select(Quote))).Append("]\n");
            }

            if (a.Admin) sb.Append("admin = true\n");
            if (a.Banned) sb.Append("banned = true\n");
            if (a.BanReason != null) sb.Append("banReason = ").Append(Quote(a.BanReason)).Append('\n');
            if (a.Created != null) sb.Append("created = ").Append(Quote(a.Created)).Append('\n');
            sb.Append('\n');
        }

        return sb.ToString();
    }

    private static string Quote(string value)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in value)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                default:
                    if (char.IsControl(c)) sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }

        return sb.Append('"').ToString();
    }
}

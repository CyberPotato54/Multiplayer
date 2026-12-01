using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Tomlyn;
using Tomlyn.Model;

namespace Multiplayer.Common;

/// <summary>
/// Reads and writes invites.toml. It holds verifiers only, never a code. A problem names the file, the line, the entry
/// and the key, never a value.
/// </summary>
public static class InviteFile
{
    public const string FileName = "invites.toml";
    public const int Version = 1, MaxEntries = 64;
    public const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    private static readonly string[] KnownKeys = { "created", "expires", "verifier" };

    /// <summary>One live or expired invite. ToString prints no verifier.</summary>
    public sealed record Invite(string Key, string Name, DateTime Created, DateTime Expires, string Verifier)
    {
        public override string ToString() =>
            "Invite { Key = " + Key + ", Expires = " + Expires.ToString(TimeFormat, CultureInfo.InvariantCulture) + " }";
    }

    public static SettingsProblem? Parse(string text, out List<Invite> invites)
    {
        invites = new List<Invite>();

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

        var lines = AccountFile.MapLines(doc);
        int? LineOf(string path) => lines.TryGetValue(path, out var line) ? line : null;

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
            else if (pair.Key == "invites")
            {
                if (pair.Value is not TomlTable)
                    fileLevel.Add((line, Problem(line, null, "invites", SettingsProblemKind.WrongType)));
            }
            else
            {
                var kind = pair.Value is TomlTable ? SettingsProblemKind.UnknownTable : SettingsProblemKind.UnknownKey;
                fileLevel.Add((line, Problem(line, null, null, kind)));
            }
        }

        if (fileLevel.Count > 0)
            return fileLevel.OrderBy(p => p.Line ?? int.MaxValue).First().Problem;

        // The version key is required: a file without it is not one this server wrote.
        if (!root.ContainsKey("version"))
            return Problem(null, null, "version", SettingsProblemKind.UnsupportedVersion);

        root.TryGetValue("invites", out var tableValue);
        var table = tableValue as TomlTable ?? new TomlTable();
        if (table.Count > MaxEntries)
            return Problem(null, null, null, SettingsProblemKind.TooManyEntries);

        var parsed = new List<Invite>();
        foreach (var key in table.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var path = "invites." + key;
            var entryLine = LineOf(path);
            if (!AccountFile.KeyPattern.IsMatch(key))
                return Problem(entryLine, null, null, SettingsProblemKind.NameDoesNotMatchTable);
            if (table[key] is not TomlTable entry)
                return Problem(entryLine, null, null, SettingsProblemKind.WrongType);

            var problem = ParseEntry(key, path, entry, LineOf, out var invite);
            if (problem != null) return problem;
            parsed.Add(invite!);
        }

        invites = parsed;
        return null;
    }

    private static SettingsProblem? ParseEntry(string key, string path, TomlTable entry, Func<string, int?> lineOf,
        out Invite? invite)
    {
        invite = null;

        SettingsProblem Bad(string field, SettingsProblemKind kind) =>
            Problem(lineOf(path + "." + field) ?? lineOf(path), path, field, kind);

        var unknown = entry.Keys.Where(k => Array.IndexOf(KnownKeys, k) < 0)
            .Select((k, i) => (Key: k, Line: lineOf(path + "." + k), Index: i))
            .OrderBy(x => x.Line ?? int.MaxValue).ThenBy(x => x.Index).ToList();
        if (unknown.Count > 0)
            return Problem(unknown[0].Line, path, null, SettingsProblemKind.UnknownKey);

        if (!TryTime(entry, "created", out var created, out var kindCreated)) return Bad("created", kindCreated);
        if (!TryTime(entry, "expires", out var expires, out var kindExpires)) return Bad("expires", kindExpires);

        if (!entry.TryGetValue("verifier", out var verifierValue))
            return Bad("verifier", SettingsProblemKind.VerifierDoesNotParse);
        if (verifierValue is not string text) return Bad("verifier", SettingsProblemKind.WrongType);
        if (!ScramVerifier.TryParse(text, out var verifier) || verifier!.Iterations < PasswordHash.MinIterations
            || verifier.Iterations > PasswordHash.MaxIterations)
            return Bad("verifier", SettingsProblemKind.VerifierDoesNotParse);

        invite = new Invite(key, key, created, expires, verifier.Format());
        return null;
    }

    private static bool TryTime(TomlTable entry, string field, out DateTime time, out SettingsProblemKind kind)
    {
        time = default;
        kind = SettingsProblemKind.ValueNotAllowed;
        if (!entry.TryGetValue(field, out var value)) return false;
        if (value is not string text)
        {
            kind = SettingsProblemKind.WrongType;
            return false;
        }

        return DateTime.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time);
    }

    private static SettingsProblem Problem(int? line, string? table, string? key, SettingsProblemKind kind) =>
        new(FileName, line, table, key, kind);

    public static string Serialize(IReadOnlyList<Invite> invites)
    {
        var sb = new StringBuilder();
        sb.Append("# invites.toml: one entry per live invite. The server rewrites this file. It holds verifiers only, never a code.\n");
        sb.Append("version = 1\n\n");

        foreach (var invite in invites.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            sb.Append("[invites.").Append(invite.Key).Append("]\n");
            sb.Append("created = ").Append(Quote(invite.Created.ToString(TimeFormat, CultureInfo.InvariantCulture))).Append('\n');
            sb.Append("expires = ").Append(Quote(invite.Expires.ToString(TimeFormat, CultureInfo.InvariantCulture))).Append('\n');
            sb.Append("verifier = ").Append(Quote(invite.Verifier)).Append('\n');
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

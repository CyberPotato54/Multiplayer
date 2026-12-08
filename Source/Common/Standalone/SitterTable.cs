using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Multiplayer.Common.Social;
using Tomlyn;
using Tomlyn.Model;

namespace Multiplayer.Common;

/// <summary>One colony's grant: who may sit it, who gave it, until when, and what the sit has counted so far.</summary>
public sealed class SitterGrant
{
    public int Faction;

    /// <summary>The sitter's account key and name, and the key and name of whoever gave the grant.</summary>
    public string Sitter = "", SitterName = "", By = "", ByName = "";

    public DateTime GrantedUtc, UntilUtc;

    /// <summary>When the sitter first entered the colony; null while the grant is unused.</summary>
    public DateTime? TakenUtc;

    /// <summary>The new threat and death reports of the colony's machines while the sit ran, and the seconds the sitter was inside.</summary>
    public int Threats, Fallen;

    public long Seconds;

    public bool IsActive(DateTime now) => now < UntilUtc;
}

/// <summary>
/// The grants of the colony sitters, one per colony and one per sitter, in faction order. The table is the server's world
/// state: it is kept in Saved/sitters.toml (version 1, one [[sitter]] table per grant, times as seconds since 1970 UTC).
/// </summary>
public sealed class SitterTable
{
    public const int MaxGrants = 64, FileVersion = 1, MaxNameLength = 40;
    public const string FileName = "sitters.toml";

    private readonly SortedDictionary<int, SitterGrant> grants = new();

    public int Count => grants.Count;

    public IReadOnlyList<SitterGrant> Grants => grants.Values.ToList();

    public SitterGrant? ForFaction(int faction) => grants.TryGetValue(faction, out var g) ? g : null;

    public SitterGrant? ForSitter(string key) => grants.Values.FirstOrDefault(g => g.Sitter == key);

    /// <summary>False when the table is full or the colony or the sitter has a grant already.</summary>
    public bool Add(SitterGrant grant)
    {
        if (grants.Count >= MaxGrants || grants.ContainsKey(grant.Faction) || ForSitter(grant.Sitter) != null)
            return false;
        grants[grant.Faction] = grant;
        return true;
    }

    public bool Remove(int faction) => grants.Remove(faction);

    /// <summary>The sitter's grant when it is still running, marked as taken (the first take keeps its time); else null.</summary>
    public SitterGrant? Take(string key, DateTime now)
    {
        var grant = ForSitter(key);
        if (grant == null || !grant.IsActive(now)) return null;
        grant.TakenUtc ??= now;
        return grant;
    }

    /// <summary>Counts one new report of the colony while its sit is on (taken and not past its end). True when it counted.</summary>
    public bool NoteReport(int faction, ColonyReportKind kind, DateTime now)
    {
        var grant = ForFaction(faction);
        if (grant == null || grant.TakenUtc == null || !grant.IsActive(now)) return false;
        if (ColonyReportKinds.IsThreat(kind)) grant.Threats = Math.Min(grant.Threats + 1, 99999);
        else grant.Fallen = Math.Min(grant.Fallen + 1, 99999);
        return true;
    }

    public void AddSeconds(int faction, int seconds)
    {
        if (grants.TryGetValue(faction, out var g) && seconds > 0) g.Seconds += seconds;
    }

    // ---- File ----

    private static long Unix(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

    private static string Quote(string text) =>
        "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    public string ToText()
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("# Saved/sitters.toml: the colony sitters' grants. Written by the server. It belongs to this world.\n");
        sb.Append("version = 1\n");
        foreach (var g in grants.Values)
        {
            sb.Append("\n[[sitter]]\n");
            sb.Append("faction = ").Append(g.Faction.ToString(inv)).Append('\n');
            sb.Append("sitter = ").Append(Quote(g.Sitter)).Append('\n');
            sb.Append("sitterName = ").Append(Quote(g.SitterName)).Append('\n');
            sb.Append("by = ").Append(Quote(g.By)).Append('\n');
            sb.Append("byName = ").Append(Quote(g.ByName)).Append('\n');
            sb.Append("grantedUtc = ").Append(Unix(g.GrantedUtc).ToString(inv)).Append('\n');
            sb.Append("untilUtc = ").Append(Unix(g.UntilUtc).ToString(inv)).Append('\n');
            if (g.TakenUtc is { } taken) sb.Append("takenUtc = ").Append(Unix(taken).ToString(inv)).Append('\n');
            sb.Append("threats = ").Append(g.Threats.ToString(inv)).Append('\n');
            sb.Append("fallen = ").Append(g.Fallen.ToString(inv)).Append('\n');
            sb.Append("seconds = ").Append(g.Seconds.ToString(inv)).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>Reads the file text. A damaged value, a duplicate colony or sitter, or more than MaxGrants grants throws a FormatException.</summary>
    public static SitterTable Parse(string text)
    {
        TomlTable root;
        try
        {
            root = Toml.ToModel(text);
        }
        catch (TomlException e)
        {
            throw new FormatException("sitters.toml: " + e.Message);
        }

        if (root.TryGetValue("version", out var version) && !(version is long v && v == FileVersion))
            throw new FormatException("sitters.toml: version");

        var table = new SitterTable();
        if (!root.TryGetValue("sitter", out var value)) return table;
        if (value is not TomlTableArray array) throw new FormatException("sitters.toml: sitter");
        if (array.Count > MaxGrants) throw new FormatException("sitters.toml: more than " + MaxGrants + " grants");

        foreach (var row in array)
        {
            var grant = new SitterGrant
            {
                Faction = ReadInt(row, "faction", int.MaxValue),
                Sitter = ReadKey(row, "sitter"),
                SitterName = ReadName(row, "sitterName"),
                By = ReadKey(row, "by"),
                ByName = ReadName(row, "byName"),
                GrantedUtc = ReadTime(row, "grantedUtc"),
                UntilUtc = ReadTime(row, "untilUtc"),
                Threats = ReadInt(row, "threats", 99999),
                Fallen = ReadInt(row, "fallen", 99999),
                Seconds = ReadLong(row, "seconds", 10_000_000_000)
            };
            if (row.ContainsKey("takenUtc")) grant.TakenUtc = ReadTime(row, "takenUtc");
            if (grant.UntilUtc < grant.GrantedUtc) throw new FormatException("sitters.toml: untilUtc");
            // A hand-edited end far in the future would never run out whatever sitterMaxHours says: no grant outlasts the ceiling.
            // A grant time so late that the ceiling cannot be computed (AddHours would throw out of Parse) is a damaged row.
            if (grant.GrantedUtc > DateTime.MaxValue.AddHours(-SitterRules.CeilingHours))
                throw new FormatException("sitters.toml: grantedUtc");
            var ceiling = grant.GrantedUtc.AddHours(SitterRules.CeilingHours);
            if (grant.UntilUtc > ceiling) grant.UntilUtc = ceiling;
            if (!table.Add(grant)) throw new FormatException("sitters.toml: duplicate colony or sitter");
        }

        return table;
    }

    private static long ReadLong(TomlTable row, string key, long max)
    {
        if (!row.TryGetValue(key, out var value) || value is not long n || n < 0 || n > max)
            throw new FormatException("sitters.toml: " + key);
        return n;
    }

    private static int ReadInt(TomlTable row, string key, int max) => (int)ReadLong(row, key, max);

    private static DateTime ReadTime(TomlTable row, string key)
    {
        var seconds = ReadLong(row, key, 253_402_300_799);
        return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
    }

    private static string ReadKey(TomlTable row, string key)
    {
        if (!row.TryGetValue(key, out var value) || value is not string s || !AccountFile.KeyPattern.IsMatch(s))
            throw new FormatException("sitters.toml: " + key);
        return s;
    }

    private static string ReadName(TomlTable row, string key)
    {
        if (!row.TryGetValue(key, out var value) || value is not string s || s.Length == 0 || s.Length > MaxNameLength)
            throw new FormatException("sitters.toml: " + key);
        return s;
    }
}

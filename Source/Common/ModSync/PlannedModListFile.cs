using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Multiplayer.Common;

/// <summary>One mod of the owner's planned list: its package id (already mapped) and, from an .rml file, its name.</summary>
public sealed record PlannedMod(string PackageId, string? Name);

/// <summary>
/// What reading the planned list file gave: the mods in file order, one line per thing the owner should know, and the
/// reason the whole file was refused, if it was.
/// </summary>
public sealed record PlannedListRead(IReadOnlyList<PlannedMod> Mods, IReadOnlyList<string> Lines, string? Refusal)
{
    public bool Refused => Refusal != null;
}

/// <summary>
/// Reads the mod list the owner exports from RimPy or the game (ModsConfig.xml "ModsConfigData" or a ".rml"
/// "savedModList"). The file is a plan only: the server takes package ids and names from it and nothing else, and
/// never loads a DTD or an external entity.
/// </summary>
public static class PlannedModListFile
{
    public const string FileName = "modlist-planned.xml";
    public const int MaxBytes = 1 << 20;
    public const int MaxEntries = 1000;
    public const int MaxPackageIdChars = 60;
    public const int MaxNameBytes = 256;

    // A skip line shows up to this many characters, more than MaxPackageIdChars so a too long id shows its overflow.
    private const int LogIdChars = 64;

    private const string DtdRefusal = "it holds a DTD, which the server does not read";

    // The game's ModMetaData.PackageIdFormatRegex, with \z for $ so a trailing newline does not pass. The id is
    // trimmed first, so a trailing newline in the file never reaches this check. The length comes from
    // MaxPackageIdChars, so the two cannot drift apart.
    private static readonly Regex PackageIdRegex = new(
        @"^(?=.{1," + MaxPackageIdChars + @"}\z)(?!\.)(?!.*\.\.)(?=.*\.)[A-Za-z0-9.]*[A-Za-z0-9]\z",
        RegexOptions.CultureInvariant);

    public static PlannedListRead Parse(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) return Refuse("it is over 1 MiB");
        if (HoldsDtd(bytes)) return Refuse(DtdRefusal);

        XmlDocument doc;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxBytes,
                IgnoreComments = true
            };
            doc = new XmlDocument { XmlResolver = null };
            using var stream = new MemoryStream(bytes, false);
            using var reader = XmlReader.Create(stream, settings);
            doc.Load(reader);
        }
        catch (XmlException e)
        {
            return Refuse(e.Message.IndexOf("DTD", StringComparison.OrdinalIgnoreCase) >= 0
                ? DtdRefusal
                : "it is not XML the server can read");
        }

        var root = doc.DocumentElement;
        XmlNodeList? ids;
        XmlNodeList? names = null;
        switch (root?.Name)
        {
            case "ModsConfigData":
                ids = root.SelectNodes("activeMods/li");
                break;
            case "savedModList":
                ids = root.SelectNodes("modList/ids/li");
                names = root.SelectNodes("modList/names/li");
                break;
            default:
                return Refuse($"its root element is {HistoryText.Clean(root?.Name, LogIdChars)}, " +
                              "not ModsConfigData or savedModList");
        }

        var count = ids?.Count ?? 0;
        if (count > MaxEntries) return Refuse($"it lists more than {MaxEntries} mods");

        var mods = new List<PlannedMod>();
        var lines = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var saidUpstream = false;
        for (var i = 0; i < count; i++)
        {
            var n = i + 1;
            var entry = ids![i]!;
            if (HoldsElements(entry)) return Refuse($"entry {n} holds XML elements");
            var raw = entry.InnerText.Trim();
            var id = Normalize(raw, out var mapped);
            if (id == null)
            {
                // A double quote in the text would end the quoted part early, so the line shows it as a single quote.
                lines.Add($"Mods: the planned list skips entry {n}: " +
                          $"\"{HistoryText.Clean(raw, LogIdChars).Replace('"', '\'')}\" is not a package id.");
                continue;
            }

            if (mapped && !saidUpstream)
            {
                saidUpstream = true;
                lines.Add($"Mods: the planned list names {ForkIds.UpstreamPackageIdLower}. " +
                          $"This server's Multiplayer mod is {ForkIds.PackageId}, so the list uses that.");
            }

            if (!seen.Add(id))
            {
                lines.Add($"Mods: the planned list names {id} again at entry {n}. The first entry stays.");
                continue;
            }

            string? name = null;
            if (names != null && i < names.Count)
            {
                if (HoldsElements(names[i]!)) return Refuse($"name {n} holds XML elements");
                // Tabs and line breaks become spaces before the other control characters are replaced.
                var spaced = names[i]!.InnerText.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
                var cut = CutName(HistoryText.Clean(spaced, MaxNameBytes));
                if (cut.Length > 0) name = cut;
            }

            mods.Add(new PlannedMod(id, name));
        }

        return new PlannedListRead(mods, lines, mods.Count == 0 ? "it lists no mods" : null);
    }

    /// <summary>
    /// Trims the id, drops a trailing _steam, maps the upstream Multiplayer id to this fork's and returns it, or null
    /// when the result is not a package id.
    /// </summary>
    public static string? Normalize(string raw, out bool mappedUpstream)
    {
        mappedUpstream = false;
        var id = raw.Trim();
        if (id.EndsWith(ModSyncRules.SteamPostfix, StringComparison.OrdinalIgnoreCase))
            id = id.Substring(0, id.Length - ModSyncRules.SteamPostfix.Length);
        if (string.Equals(id, ForkIds.UpstreamPackageIdLower, StringComparison.OrdinalIgnoreCase))
        {
            mappedUpstream = true;
            id = ForkIds.PackageId;
        }

        return IsPackageId(id) ? id : null;
    }

    public static bool IsPackageId(string id) => PackageIdRegex.IsMatch(id);

    /// <summary>The longest start of the name within MaxNameBytes in UTF-8 that does not end inside a surrogate pair.</summary>
    public static string CutName(string name)
    {
        var bytes = 0;
        var i = 0;
        while (i < name.Length)
        {
            var c = name[i];
            int size, chars;
            if (char.IsHighSurrogate(c) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]))
            {
                size = 4;
                chars = 2;
            }
            else
            {
                // A lone surrogate is written as U+FFFD, three bytes.
                size = c < 0x80 ? 1 : c < 0x800 ? 2 : 3;
                chars = 1;
            }

            if (bytes + size > MaxNameBytes) break;
            bytes += size;
            i += chars;
        }

        return i == name.Length ? name : name.Substring(0, i);
    }

    private static PlannedListRead Refuse(string reason) =>
        new(Array.Empty<PlannedMod>(), Array.Empty<string>(), reason);

    // XmlNode.InnerText recurses once per level of nested elements, and a file under the size cap can nest about
    // 140,000 of them in one entry, enough to overflow a small stack. An entry or a name holds text only, so one with
    // an element inside is refused before its text is read.
    private static bool HoldsElements(XmlNode node)
    {
        for (var child = node.FirstChild; child != null; child = child.NextSibling)
            if (child.NodeType == XmlNodeType.Element)
                return true;
        return false;
    }

    // The bytes are checked as UTF-8 and, when a UTF-16 byte order mark or a zero byte shows, as UTF-16 of both orders.
    private static bool HoldsDtd(byte[] bytes)
    {
        if (Contains(Encoding.UTF8.GetString(bytes))) return true;
        var utf16 = bytes.Length >= 2 && (bytes[0] == 0xFF && bytes[1] == 0xFE || bytes[0] == 0xFE && bytes[1] == 0xFF);
        if (!utf16 && Array.IndexOf(bytes, (byte)0) < 0) return false;
        return Contains(Encoding.Unicode.GetString(bytes)) || Contains(Encoding.BigEndianUnicode.GetString(bytes));

        static bool Contains(string text) => text.IndexOf("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}

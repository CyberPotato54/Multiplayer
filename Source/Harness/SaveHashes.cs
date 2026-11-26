using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// One reviewed line of save-ignore.txt (G61): why the element may differ, and the pattern over its path.
public sealed record IgnoreEntry(string Why, Regex Pattern);

public sealed class SaveIgnoreException(int line, string reason) : Exception($"line {line}: {reason}");

/// tools/harness/save-ignore.txt (G61): `<why> | <regex over the element path>`, blank and `#` lines are comments.
/// A person reviews every addition, as for known-errors.txt.
public sealed class SaveIgnoreList
{
    public const string FileName = "save-ignore.txt";

    private SaveIgnoreList(IReadOnlyList<IgnoreEntry> entries) => Entries = entries;

    public IReadOnlyList<IgnoreEntry> Entries { get; }

    public static SaveIgnoreList Parse(string text)
    {
        var entries = new List<IgnoreEntry>();
        var number = 0;
        foreach (var raw in text.Split('\n'))
        {
            number++;
            var line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var bar = line.IndexOf('|');
            if (bar < 0) throw new SaveIgnoreException(number, "expected '<why> | <regex>'");
            var why = line.Substring(0, bar).Trim();
            var pattern = line.Substring(bar + 1).Trim();
            if (why.Length == 0) throw new SaveIgnoreException(number, "the reason is empty");
            if (pattern.Length == 0) throw new SaveIgnoreException(number, "the pattern is empty");
            try
            {
                entries.Add(new IgnoreEntry(why, new Regex(pattern, RegexOptions.CultureInvariant)));
            }
            catch (ArgumentException e)
            {
                throw new SaveIgnoreException(number, "the pattern does not compile: " + e.Message);
            }
        }

        return new SaveIgnoreList(entries);
    }

    /// A missing file is an empty list.
    public static SaveIgnoreList Load(string path) =>
        File.Exists(path) ? Parse(File.ReadAllText(path, Encoding.UTF8)) : Parse("");

    public bool Ignores(string path) => Entries.Any(e => e.Pattern.IsMatch(path));
}

/// Comparisons of canonical save hash files (spec 3.2, G60).
public static class SaveHashes
{
    private const int TextLimit = 200;

    /// The paths whose hash differs, in a's order, then the paths only b holds. Ignored paths are left out.
    public static IReadOnlyList<string> Differs(IReadOnlyList<KeyValuePair<string, string>> a,
        IReadOnlyList<KeyValuePair<string, string>> b, SaveIgnoreList ignore)
    {
        var bMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in b) bMap[pair.Key] = pair.Value;
        var aKeys = new HashSet<string>(StringComparer.Ordinal);

        var result = new List<string>();
        foreach (var pair in a)
        {
            aKeys.Add(pair.Key);
            if (ignore.Ignores(pair.Key)) continue;
            if (!bMap.TryGetValue(pair.Key, out var other) || !string.Equals(other, pair.Value, StringComparison.Ordinal))
                result.Add(pair.Key);
        }

        foreach (var pair in b)
            if (!aKeys.Contains(pair.Key) && !ignore.Ignores(pair.Key))
                result.Add(pair.Key);
        return result;
    }

    /// G62: the item for one tick whose save-<tick>.sha lies in two harness folders, or null when neither side holds
    /// it (the tick was never reached). A one-sided file is an item with Missing set to the side that lacks it.
    public static CheckpointItem? CompareAt(string harnessA, string harnessB, int tick, SaveIgnoreList ignore)
    {
        var pathA = Path.Combine(harnessA, SaveFiles.Sha(tick));
        var pathB = Path.Combine(harnessB, SaveFiles.Sha(tick));
        var hasA = File.Exists(pathA);
        var hasB = File.Exists(pathB);
        if (!hasA && !hasB) return null;
        if (!hasA || !hasB) return new CheckpointItem(tick, false, hasA ? "b" : "a", Array.Empty<string>());

        var differs = Differs(SaveElements.ReadSha(File.ReadAllText(pathA)),
            SaveElements.ReadSha(File.ReadAllText(pathB)), ignore);
        return new CheckpointItem(tick, differs.Count == 0, null, differs);
    }

    /// The first difference under the element a G60 path names, as "<descendant>: <a> | <b>", else null. The
    /// descendant path starts with the element's own name and numbers repeated siblings from the second on.
    public static string? FirstXmlDifference(XmlDocument a, XmlDocument b, string elementPath)
    {
        var left = Find(a, elementPath);
        var right = Find(b, elementPath);
        if (left == null && right == null) return null;
        var name = elementPath.Substring(elementPath.LastIndexOf('/') + 1);
        if (left == null || right == null)
            return $"{name}: {(left == null ? "(absent)" : Cut(left.OuterXml))} | " +
                   $"{(right == null ? "(absent)" : Cut(right.OuterXml))}";
        return Compare(left, right, left.Name);
    }

    private static string? Compare(XmlElement a, XmlElement b, string path)
    {
        var attributesA = Attributes(a);
        var attributesB = Attributes(b);
        if (attributesA != attributesB)
            return $"{path}: {Cut(attributesA)} | {Cut(attributesB)}";

        var childrenA = ChildElements(a);
        var childrenB = ChildElements(b);
        if (childrenA.Count == 0 && childrenB.Count == 0)
        {
            return string.Equals(a.InnerText, b.InnerText, StringComparison.Ordinal)
                ? null
                : $"{path}: {Cut(a.InnerText)} | {Cut(b.InnerText)}";
        }

        var countsA = new Dictionary<string, int>();
        var countsB = new Dictionary<string, int>();
        for (var i = 0; i < Math.Max(childrenA.Count, childrenB.Count); i++)
        {
            var ca = i < childrenA.Count ? childrenA[i] : null;
            var cb = i < childrenB.Count ? childrenB[i] : null;
            if (ca == null || cb == null || ca.Name != cb.Name)
            {
                var at = ca ?? cb!;
                return $"{path}/{at.Name}: {(ca == null ? "(absent)" : Cut(ca.OuterXml))} | " +
                       $"{(cb == null ? "(absent)" : Cut(cb.OuterXml))}";
            }

            var seen = Count(countsA, ca.Name);
            Count(countsB, cb.Name);
            var step = seen == 0 ? ca.Name : $"{ca.Name}[{seen}]";
            var found = Compare(ca, cb, $"{path}/{step}");
            if (found != null) return found;
        }

        return null;
    }

    private static int Count(Dictionary<string, int> counts, string name)
    {
        counts.TryGetValue(name, out var seen);
        counts[name] = seen + 1;
        return seen;
    }

    private static string Attributes(XmlElement e)
    {
        var text = new StringBuilder();
        foreach (XmlAttribute attribute in e.Attributes)
            text.Append(attribute.Name).Append('=').Append(attribute.Value).Append(' ');
        return text.ToString();
    }

    private static List<XmlElement> ChildElements(XmlElement e)
    {
        var list = new List<XmlElement>();
        foreach (XmlNode child in e.ChildNodes)
            if (child is XmlElement element)
                list.Add(element);
        return list;
    }

    private static string Cut(string text) => text.Length <= TextLimit ? text : text.Substring(0, TextLimit);

    // Finds the element a G60 path names: game/<child>, world/<child> or maps/<uniqueID>/<child>, with [i] on a
    // repeated name from its second occurrence on.
    private static XmlElement? Find(XmlDocument doc, string path)
    {
        var game = doc.DocumentElement?["game"];
        if (game == null) return null;
        var parts = path.Split('/');
        if (parts.Length == 2 && parts[0] == "game")
            return Nth(game, parts[1], skip: name => name is "world" or "maps");
        if (parts.Length == 2 && parts[0] == "world")
            return game["world"] is { } world ? Nth(world, parts[1], null) : null;
        if (parts.Length == 3 && parts[0] == "maps" && game["maps"] is { } maps)
        {
            foreach (var map in ChildElements(maps))
                if ((map["uniqueID"]?.InnerText ?? "?") == parts[1])
                    return Nth(map, parts[2], null);
        }

        return null;
    }

    private static XmlElement? Nth(XmlElement parent, string segment, Func<string, bool>? skip)
    {
        var name = segment;
        var index = 0;
        var bracket = segment.IndexOf('[');
        if (bracket > 0 && segment.EndsWith("]", StringComparison.Ordinal)
                        && int.TryParse(segment.Substring(bracket + 1, segment.Length - bracket - 2),
                            NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            name = segment.Substring(0, bracket);
            index = parsed;
        }

        var seen = 0;
        foreach (var child in ChildElements(parent))
        {
            if (skip != null && skip(child.Name)) continue;
            if (child.Name != name) continue;
            if (seen == index) return child;
            seen++;
        }

        return null;
    }
}

/// G62: checkpoints are trusted for a mod build when a replay-h2 run of that build passed.
public static class CheckpointTrust
{
    public static bool IsTrusted(RunLayout layout, string modSha)
    {
        if (!Directory.Exists(layout.RunsDir)) return false;
        foreach (var dir in Directory.GetDirectories(layout.RunsDir))
        {
            var path = Path.Combine(dir, "verdict.json");
            if (!File.Exists(path)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                if (root.TryGetProperty("scenario", out var scenario) && scenario.GetString() == "replay-h2"
                    && root.TryGetProperty("result", out var result) && result.GetString() == "pass"
                    && root.TryGetProperty("build", out var build) && build.ValueKind == JsonValueKind.Object
                    && build.TryGetProperty("mod", out var mod) && mod.GetString() == modSha)
                    return true;
            }
            catch (Exception e) when (e is JsonException or IOException or InvalidOperationException
                                          or UnauthorizedAccessException)
            {
                // A verdict that cannot be read is no proof.
            }
        }

        return false;
    }
}

/// The savediff verb: mp-harness savediff <a.sha> <b.sha> [<a.xml.gz> <b.xml.gz>] (spec 3.12).
public static class SaveDiffVerb
{
    public const string Usage = "compare two canonical save hash files: savediff <a.sha> <b.sha> [<a.xml.gz> <b.xml.gz>]";

    public static int Execute(HarnessArgs args, TextWriter output)
    {
        var files = args.Positional;
        if (files.Count != 2 && files.Count != 4)
        {
            output.WriteLine("usage: " + Usage);
            return ExitCodes.Error;
        }

        foreach (var path in files)
            if (!File.Exists(path))
            {
                output.WriteLine($"cannot read {path}");
                return ExitCodes.Error;
            }

        SaveIgnoreList ignore;
        IReadOnlyList<KeyValuePair<string, string>> a, b;
        XmlDocument? docA = null, docB = null;
        try
        {
            ignore = SaveIgnoreList.Load(Path.Combine(AppContext.BaseDirectory, SaveIgnoreList.FileName));
            a = SaveElements.ReadSha(File.ReadAllText(files[0]));
            b = SaveElements.ReadSha(File.ReadAllText(files[1]));
            if (files.Count == 4)
            {
                docA = ReadDump(files[2]);
                docB = ReadDump(files[3]);
            }
        }
        catch (Exception e) when (e is SaveIgnoreException or IOException or InvalidDataException or XmlException)
        {
            output.WriteLine($"cannot read the inputs: {e.Message}");
            return ExitCodes.Error;
        }

        var differs = SaveHashes.Differs(a, b, ignore);
        if (differs.Count > 0)
        {
            foreach (var path in differs)
            {
                var detail = docA != null && docB != null ? SaveHashes.FirstXmlDifference(docA, docB, path) : null;
                output.WriteLine(detail == null ? $"differs {path}" : $"differs {path}: {detail}");
            }

            return ExitCodes.Desync;
        }

        var union = new HashSet<string>(a.Select(p => p.Key).Concat(b.Select(p => p.Key)), StringComparer.Ordinal);
        var ignored = union.Count(ignore.Ignores);
        output.WriteLine($"equal over {union.Count - ignored} elements ({ignored} ignored)");
        return ExitCodes.Pass;
    }

    private static XmlDocument ReadDump(string path)
    {
        using var file = File.OpenRead(path);
        using var gz = new GZipStream(file, CompressionMode.Decompress);
        var doc = new XmlDocument();
        doc.Load(gz);
        return doc;
    }
}

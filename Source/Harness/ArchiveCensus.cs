using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// The census of the spectator's archive in one save document (world news design 8.3, row WM4). It reads the
/// document's text only: the spectator (world/mpWorldComp/spectatorFaction), the installed faction (currentFactionId,
/// whose archive lies under game/history/archive), the other factions' archives (factionData/keys/li with
/// factionData/values/li/history/archive/archivables/li), the world objects and the maps.
///
/// A real colony is a player faction other than the spectator: the installed faction and every factionData key.
/// Each look target resolves in the dump as follows. A world object names its faction. A thing names its faction,
/// else a prisoner's host faction, else the world object or the map that holds it. A cell names its map. A map names
/// the faction of its parent world object. A tile names the faction of the first world object on it that is a real
/// colony's. An entry names the first real colony one of its targets resolves to; when none does it names none, or ?
/// when a target is missing from the dump.
public static class ArchiveCensus
{
    private const string Game = "/savegame/game";
    private const string WorldComp = Game + "/world/mpWorldComp";
    private const string FactionPrefix = "Faction_";

    /// One line per entry of the spectator's archive created at or after since (every entry when since is null),
    /// "&lt;class&gt; id=&lt;id&gt; tick=&lt;created tick&gt; targets=&lt;refs&gt; quest=&lt;ref or -&gt;
    /// colony=&lt;faction id, none or ?&gt;", and a last line "spectator entries=&lt;n&gt; since=&lt;tick or -&gt;
    /// naming a colony=&lt;k&gt;". The created tick is the game tick the entry saved (a message's startingTick, a
    /// letter's arrivalTick, a dialog's createdTick).
    public static IReadOnlyList<string> Lines(XmlDocument dump, int? since)
    {
        var lines = new List<string>();
        var entries = SpectatorEntries(dump);
        var listed = 0;
        var naming = 0;
        if (entries == null)
            lines.Add("no spectator archive in the dump");
        else
        {
            var census = new Resolver(dump);
            foreach (var entry in entries)
            {
                var tick = CreatedTick(entry);
                if (since != null && tick < since.Value) continue;
                var targets = Texts(entry.SelectNodes("lookTargets/targets/li"));
                var colony = census.ColonyOf(targets);
                listed++;
                if (colony is not ("none" or "?")) naming++;
                var quest = Text(entry["quest"]);
                lines.Add((entry.GetAttribute("Class") is { Length: > 0 } cls ? cls : entry.Name) +
                          " id=" + Number(IntOf(entry["ID"]) ?? 0) +
                          " tick=" + Number(tick) +
                          " targets=" + (targets.Count == 0 ? "-" : string.Join(";", targets.Select(NoSpaces))) +
                          " quest=" + (quest is null or "null" or "" ? "-" : quest) +
                          " colony=" + colony);
            }
        }

        lines.Add("spectator entries=" + Number(listed) + " since=" + (since == null ? "-" : Number(since.Value)) +
                  " naming a colony=" + Number(naming));
        return lines;
    }

    /// "tick=&lt;game tick&gt; timer=&lt;timer&gt;" of the dump: game/tickManager/ticksGame and the world comp's timer,
    /// each - when the dump has none.
    public static string Clock(XmlDocument dump)
    {
        var tick = IntOf(dump.SelectSingleNode(Game + "/tickManager/ticksGame"));
        var timer = IntOf(dump.SelectSingleNode(WorldComp + "/timer"));
        return "tick=" + (tick == null ? "-" : Number(tick.Value)) +
               " timer=" + (timer == null ? "-" : Number(timer.Value));
    }

    // The entries of the spectator's archive, or null when the dump names no spectator or holds no archive of it.
    private static List<XmlElement>? SpectatorEntries(XmlDocument dump)
    {
        var spectator = FactionId(Text(dump.SelectSingleNode(WorldComp + "/spectatorFaction")));
        if (spectator == null) return null;
        XmlNode? archive = null;
        if (IntOf(dump.SelectSingleNode(WorldComp + "/currentFactionId")) == spectator)
            archive = dump.SelectSingleNode(Game + "/history/archive/archivables");
        else
        {
            var keys = dump.SelectNodes(WorldComp + "/factionData/keys/li");
            var values = dump.SelectNodes(WorldComp + "/factionData/values/li");
            if (keys != null && values != null)
                for (var i = 0; i < keys.Count && i < values.Count; i++)
                    if (IntOf(keys[i]) == spectator)
                        archive = values[i]!.SelectSingleNode("history/archive/archivables");
        }

        return archive?.ChildNodes.OfType<XmlElement>().ToList();
    }

    private static int CreatedTick(XmlElement entry) =>
        IntOf(entry["startingTick"]) ?? IntOf(entry["arrivalTick"]) ?? IntOf(entry["createdTick"]) ?? 0;

    private sealed class Resolver
    {
        private readonly XmlDocument dump;
        private readonly HashSet<int> colonies = new();
        private readonly List<XmlElement> worldObjects;

        public Resolver(XmlDocument dump)
        {
            this.dump = dump;
            var spectator = FactionId(Text(dump.SelectSingleNode(WorldComp + "/spectatorFaction")));
            if (IntOf(dump.SelectSingleNode(WorldComp + "/currentFactionId")) is { } current)
                colonies.Add(current);
            foreach (var key in Texts(dump.SelectNodes(WorldComp + "/factionData/keys/li")))
                if (IntOf(key) is { } id)
                    colonies.Add(id);
            if (spectator != null)
                colonies.Remove(spectator.Value);
            worldObjects = dump.SelectNodes(Game + "/world/worldObjects/worldObjects/li")?.OfType<XmlElement>()
                .ToList() ?? new List<XmlElement>();
        }

        // The first real colony the targets name, else none, or ? when a target is missing from the dump.
        public string ColonyOf(IReadOnlyList<string> targets)
        {
            var missing = false;
            foreach (var target in targets)
            {
                var colony = Resolve(target.Trim(), out var found);
                if (colony != null) return Number(colony.Value);
                missing |= !found;
            }

            return missing ? "?" : "none";
        }

        // The real colony one target names (found true and null when it names none; found false when the dump lacks
        // what it refers to).
        private int? Resolve(string target, out bool found)
        {
            found = true;
            if (target.Length == 0 || target == "null") return null;
            if (target[0] == '@')
                return WorldObject(target.Substring(1), out found) is { } wo ? Colony(wo["faction"]) : null;
            if (target[0] == '(')
            {
                var comma = target.LastIndexOf(',');
                return MapColony(target.Substring(comma + 1).Trim(), out found);
            }

            if (target.StartsWith("Thing_", StringComparison.Ordinal))
                return ThingColony(target.Substring("Thing_".Length), out found);
            foreach (var wo in worldObjects)
                if (NoSpaces(Text(wo["tile"]) ?? "") == NoSpaces(target) && Colony(wo["faction"]) is { } colony)
                    return colony;
            return null;
        }

        private XmlElement? WorldObject(string loadId, out bool found)
        {
            var id = loadId.StartsWith("WorldObject_", StringComparison.Ordinal)
                ? IntOf(loadId.Substring("WorldObject_".Length))
                : null;
            var wo = id == null ? null : worldObjects.FirstOrDefault(w => IntOf(w["ID"]) == id);
            found = wo != null;
            return wo;
        }

        private int? MapColony(string mapLoadId, out bool found)
        {
            found = false;
            if (!mapLoadId.StartsWith("Map_", StringComparison.Ordinal)) return null;
            var id = IntOf(mapLoadId.Substring("Map_".Length));
            var map = dump.SelectNodes(Game + "/maps/li")?.OfType<XmlElement>()
                .FirstOrDefault(m => id != null && IntOf(m["uniqueID"]) == id);
            if (map == null) return null;
            return MapParentColony(map, out found);
        }

        private int? MapParentColony(XmlElement map, out bool found)
        {
            var parent = Text(map.SelectSingleNode("mapInfo/parent"));
            if (parent == null || parent == "null")
            {
                found = true;
                return null;
            }

            return WorldObject(parent, out found) is { } wo ? Colony(wo["faction"]) : null;
        }

        private int? ThingColony(string thingId, out bool found)
        {
            found = false;
            if (thingId.Contains('\'')) return null;
            if (dump.SelectSingleNode(Game + "//*[id='" + thingId + "']") is not XmlElement thing) return null;
            found = true;
            if (Colony(thing["faction"]) is { } own) return own;
            if (Colony(thing.SelectSingleNode("guest/hostFaction")) is { } host) return host;
            for (var node = thing.ParentNode; node is XmlElement holder; node = holder.ParentNode)
            {
                var parent = holder.ParentNode;
                if (parent?.Name == "worldObjects" && parent.ParentNode?.Name == "worldObjects")
                    return Colony(holder["faction"]);
                if (parent?.Name == "maps" && parent.ParentNode?.Name == "game")
                    return MapParentColony(holder, out found);
            }

            return null;
        }

        private int? Colony(XmlNode? factionRef) =>
            FactionId(Text(factionRef)) is { } id && colonies.Contains(id) ? id : null;
    }

    private static int? FactionId(string? loadId) =>
        loadId != null && loadId.StartsWith(FactionPrefix, StringComparison.Ordinal)
            ? IntOf(loadId.Substring(FactionPrefix.Length))
            : null;

    private static List<string> Texts(XmlNodeList? nodes) =>
        nodes?.OfType<XmlNode>().Select(n => n.InnerText).ToList() ?? new List<string>();

    private static string? Text(XmlNode? node) => node?.InnerText;

    private static int? IntOf(XmlNode? node) => IntOf(node?.InnerText);

    private static int? IntOf(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private static string NoSpaces(string text) => text.Replace(" ", "");

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// The archive-census verb: mp-harness archive-census &lt;dump, run folder or seed zip&gt; [since tick]. Report-only.
public static class ArchiveCensusVerb
{
    public const string Usage =
        "archive-census <dump, run folder or seed zip> [since tick]: list the spectator's archive entries and the " +
        "colony each one names";

    private const string SeedSave = "world/000_save";

    /// Prints "dump &lt;path&gt; &lt;clock&gt;" and the census lines for each save it reads: one save-*.xml.gz dump,
    /// a seed's zip (its world/000_save), the server's Saved/world.dat, or under a run folder every save-*.xml.gz dump
    /// (by path, ordinal) and then server/Saved/world.dat. A run folder may also be named by its name under runs.
    /// Exits 0 whatever the entries name; exits 3 on a bad argument, a path with no save and a save it cannot read.
    public static int Execute(HarnessArgs args, TextWriter output)
    {
        var unknown = args.UnknownFlags([]);
        if (unknown.Count > 0) return UsageError(output, $"unknown flag: --{unknown[0]}");
        if (args.Positional.Count is < 1 or > 2) return UsageError(output, "archive-census needs a path");
        int? since = null;
        if (args.Positional.Count == 2)
        {
            if (!int.TryParse(args.Positional[1], NumberStyles.None, CultureInfo.InvariantCulture, out var tick))
                return UsageError(output, $"since must be a game tick of 0 or more, got '{args.Positional[1]}'");
            since = tick;
        }

        var path = args.Positional[0];
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            var named = Path.Combine(new RunLayout(args.Root).RunsDir, path);
            if (!Directory.Exists(named))
            {
                output.WriteLine($"no dump or run folder {path}");
                return ExitCodes.Error;
            }
            path = named;
        }

        var saves = new List<(string Shown, string Path)>();
        if (File.Exists(path))
            saves.Add((path, path));
        else
        {
            foreach (var file in Directory.GetFiles(path, "save-*", SearchOption.AllDirectories)
                         .Where(f => f.EndsWith(".xml.gz", StringComparison.Ordinal)
                                     && SaveFiles.IsSaveFile(Path.GetFileName(f)))
                         .Select(f => Path.GetRelativePath(path, f))
                         .OrderBy(f => f, StringComparer.Ordinal))
                saves.Add((file, Path.Combine(path, file)));
            var world = Path.Combine("server", "Saved", "world.dat");
            if (File.Exists(Path.Combine(path, world)))
                saves.Add((world, Path.Combine(path, world)));
        }

        if (saves.Count == 0)
        {
            output.WriteLine($"no dump under {path}");
            return ExitCodes.Error;
        }

        var code = ExitCodes.Pass;
        foreach (var (shown, file) in saves)
        {
            XmlDocument doc;
            try
            {
                doc = Read(file);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or XmlException
                                          or UnauthorizedAccessException)
            {
                output.WriteLine($"dump {shown}: unreadable: {e.Message}");
                code = ExitCodes.Error;
                continue;
            }

            output.WriteLine("dump " + shown + " " + ArchiveCensus.Clock(doc));
            foreach (var line in ArchiveCensus.Lines(doc, since))
                output.WriteLine(line);
        }

        return code;
    }

    // A seed zip's world/000_save, or a gzip of save text (a dump or Saved/world.dat).
    private static XmlDocument Read(string file)
    {
        var doc = new XmlDocument();
        if (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(file);
            var entry = zip.GetEntry(SeedSave) ?? throw new InvalidDataException($"the zip holds no {SeedSave}");
            using var stream = entry.Open();
            doc.Load(stream);
            return doc;
        }

        using var gz = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
        using var reader = new StreamReader(gz, new UTF8Encoding(false));
        doc.Load(reader);
        return doc;
    }

    private static int UsageError(TextWriter output, string message)
    {
        output.WriteLine("usage: " + Usage);
        output.WriteLine(message);
        return ExitCodes.Error;
    }
}

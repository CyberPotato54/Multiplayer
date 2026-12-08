using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using Multiplayer.Common;

namespace Multiplayer.Harness;

/// What a scenario needs to know about a seed replay zip: the "info" entry and the "maps/000_<id>_save" entries.
/// StartTimer is the timer the server loads the seed at, which is the first timer of a run that plays it: the later end
/// of the last section of the info entry, as StandalonePersistence reads it. A seed written by SavedExport holds one
/// section that starts and ends at the timer of its Saved directory, so the figure is exact there. The marks of an
/// economy plan count from it. StartTick is the world's game tick in the seed's world save (WorldTick), or null. World is what the world save says of its
/// storytellers and of the 0.1.3 repair marker (UpgradeSeed.Inspect), null when the seed holds no world save or a very large one.
public sealed record SeedInfo(string Name, bool Multifaction, bool AsyncTime, int HostFactionId, IReadOnlyList<int> MapIds,
    IReadOnlyList<SeedColony>? Colonies = null, int StartTimer = 0, int? StartTick = null, SeedWorld? World = null)
{
    private static readonly Regex ColonyLine = new(@"^faction=(-?\d+) map=(-?\d+)$", RegexOptions.CultureInvariant);

    private static readonly Regex MapEntry = new(@"^maps/\d+_(\d+)_save$", RegexOptions.CultureInvariant);

    public static SeedInfo FromZip(string name, string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var entry = zip.GetEntry("info") ?? throw new InvalidDataException($"{zipPath} has no 'info' entry");
        byte[] bytes;
        using (var s = entry.Open())
        using (var ms = new MemoryStream())
        {
            s.CopyTo(ms);
            bytes = ms.ToArray();
        }

        var info = ReplayInfo.Read(bytes);
        var maps = new SortedSet<int>();
        foreach (var e in zip.Entries)
        {
            var m = MapEntry.Match(e.FullName);
            if (m.Success)
                maps.Add(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
        }

        var mapList = maps.ToList();
        var colonies = new List<SeedColony>();
        var colEntry = zip.GetEntry(SavedExport.ColoniesEntry);
        if (colEntry != null)
        {
            string text;
            using (var reader = new StreamReader(colEntry.Open()))
                text = reader.ReadToEnd();
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length == 0 && i == lines.Length - 1) break;
                var m = ColonyLine.Match(lines[i]);
                if (!m.Success)
                    throw new InvalidDataException(
                        $"{SavedExport.ColoniesEntry} line {i + 1}: expected faction=<id> map=<id>");
                colonies.Add(new SeedColony(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                    int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)));
            }
        }
        else if (mapList.Count > 0)
            colonies.Add(new SeedColony(info.playerFaction, mapList[0]));

        var start = info.sections.Count > 0 ? Math.Max(info.sections[^1].start, info.sections[^1].end) : 0;
        return new SeedInfo(name, info.multifaction, info.asyncTime, info.playerFaction, mapList, colonies, start,
            WorldTick(zip), UpgradeSeed.Inspect(zip));
    }

    /// The world save's game tick, game/tickManager/ticksGame of the zip's world/000_save: the tick the `dump` line of
    /// archive-census prints for the seed (its T). The client sets the world's clock to it when it loads the save
    /// (AsyncWorldTimeComp.ExposeData), so every run on the seed starts the world there, and an entry raised in the
    /// world tick during a run carries a tick at or after it. Null when the zip has no world save, the save is no XML
    /// or it holds no such tick. The reader stops at the tick, which the game writes before the world and the maps.
    private static int? WorldTick(ZipArchive zip)
    {
        var entry = zip.GetEntry(WorldSave);
        if (entry == null) return null;
        try
        {
            using var stream = entry.Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true, IgnoreWhitespace = true
            });
            string[] path = ["savegame", "game", "tickManager", "ticksGame"];
            if (!reader.Read()) return null;
            while (!reader.EOF)
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    reader.Read();
                    continue;
                }

                var depth = reader.Depth;
                if (depth >= path.Length || reader.Name != path[depth])
                {
                    reader.Skip();
                    continue;
                }

                if (depth < path.Length - 1)
                {
                    if (reader.IsEmptyElement) return null;
                    reader.Read();
                    continue;
                }

                return int.TryParse(reader.ReadElementContentAsString(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var tick)
                    ? tick
                    : null;
            }

            return null;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private const string WorldSave = "world/000_save";
}

using System.Globalization;
using System.IO.Compression;
using System.Text;
using Multiplayer.Common;

namespace Multiplayer.Harness;

public sealed record SeedColony(int FactionId, int MapId);

public sealed record ExportResult(int Tick, IReadOnlyList<int> Maps, int WorldCommands, int MapCommands);

public sealed class SavedExportException(string message) : Exception(message);

/// The inverse of StandalonePersistence.SeedFromSaveZip: writes a Saved directory as a replay zip that seeds a server.
public static class SavedExport
{
    public const string ColoniesEntry = "harness/colonies.txt";

    /// <summary>The tick of the world a Saved directory holds (state.bin), or null when the file is missing or not four
    /// bytes. The tick is the seed's start timer once the directory is exported.</summary>
    public static int? StoredTick(string savedDir)
    {
        try
        {
            var state = File.ReadAllBytes(Path.Combine(savedDir, "state.bin"));
            return state.Length == 4 ? BitConverter.ToInt32(state, 0) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static ExportResult ToReplayZip(string savedDir, string zipPath, IReadOnlyList<SeedColony>? colonies = null)
    {
        string P(string name) => Path.Combine(savedDir, name);

        if (File.Exists(P("joinpoint.incomplete")))
            throw new SavedExportException("Saved/joinpoint.incomplete exists: a join point was not completely written");
        if (File.Exists(P("cut.bin")))
            throw new SavedExportException("Saved/cut.bin exists: start the server once to finish its repair");
        if (!File.Exists(P("world.dat")))
            throw new SavedExportException("Saved/world.dat is missing or unreadable");

        int tick;
        try
        {
            var state = File.ReadAllBytes(P("state.bin"));
            if (state.Length != 4) throw new IOException("state.bin is not four bytes");
            tick = BitConverter.ToInt32(state, 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new SavedExportException("Saved/state.bin is missing or unreadable");
        }

        ReplayInfo info;
        try
        {
            info = ReplayInfo.Read(File.ReadAllBytes(P("info.xml")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            throw new SavedExportException("Saved/info.xml is missing or unreadable");
        }

        info.sections = [new ReplaySection(tick, tick)];

        var mapsDir = P("maps");
        var saves = new SortedDictionary<int, string>();
        var cmds = new SortedDictionary<int, string>();
        if (Directory.Exists(mapsDir))
            foreach (var path in Directory.GetFiles(mapsDir, "*.dat"))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (name.EndsWith("_cmds", StringComparison.Ordinal))
                {
                    if (int.TryParse(name.AsSpan(0, name.Length - 5), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                        cmds[id] = path;
                }
                else if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                    saves[id] = path;
            }

        var worldCmds = 0;
        var mapCmds = 0;
        var tmp = zipPath + ".tmp";
        try
        {
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                Add(zip, "world/000_save", Gunzip(File.ReadAllBytes(P("world.dat")), "Saved/world.dat"));
                if (File.Exists(P("world_cmds.dat")))
                {
                    var bytes = File.ReadAllBytes(P("world_cmds.dat"));
                    worldCmds = Count(bytes);
                    Add(zip, "world/000_cmds", bytes);
                }

                foreach (var (id, path) in saves)
                    Add(zip, $"maps/000_{id}_save", Gunzip(File.ReadAllBytes(path), $"Saved/maps/{id}.dat"));
                foreach (var (id, path) in cmds)
                {
                    var bytes = File.ReadAllBytes(path);
                    mapCmds += Count(bytes);
                    Add(zip, $"maps/000_{id}_cmds", bytes);
                }

                Add(zip, "info", ReplayInfo.Write(info));
                if (colonies != null)
                    Add(zip, ColoniesEntry, ColoniesText(colonies));
            }

            File.Move(tmp, zipPath, true);
        }
        catch
        {
            try { File.Delete(tmp); } catch (IOException) { }
            throw;
        }

        return new ExportResult(tick, saves.Keys.ToList(), worldCmds, mapCmds);
    }

    public static void WriteColonies(string zipPath, IReadOnlyList<SeedColony> colonies)
    {
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Update);
        zip.GetEntry(ColoniesEntry)?.Delete();
        Add(zip, ColoniesEntry, ColoniesText(colonies));
    }

    private static byte[] ColoniesText(IReadOnlyList<SeedColony> colonies)
    {
        var text = new StringBuilder();
        foreach (var c in colonies)
            text.Append(CultureInfo.InvariantCulture, $"faction={c.FactionId} map={c.MapId}\n");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static void Add(ZipArchive zip, string name, byte[] bytes)
    {
        using var s = zip.CreateEntry(name).Open();
        s.Write(bytes, 0, bytes.Length);
    }

    private static int Count(byte[] file) => file.Length >= 4 ? BitConverter.ToInt32(file, 0) : 0;

    private static byte[] Gunzip(byte[] gz, string name)
    {
        try
        {
            using var input = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress);
            using var output = new MemoryStream();
            input.CopyTo(output);
            return output.ToArray();
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
        {
            throw new SavedExportException($"{name} is not a gzip file: {e.Message}");
        }
    }
}

/// export-seed --saved DIR --out ZIP [--colonies f:m,f:m]
public static class ExportSeedVerb
{
    public const string Usage = "write a Saved directory as a seed zip: export-seed --saved <dir> --out <zip> [--colonies f:m,f:m]";

    public static int Execute(HarnessArgs args, TextWriter output)
    {
        var saved = args.Option("saved");
        var zip = args.Option("out");
        if (string.IsNullOrEmpty(saved) || string.IsNullOrEmpty(zip) || args.Positional.Count != 0)
            return Fail(output);

        List<SeedColony>? colonies = null;
        var text = args.Option("colonies");
        if (text != null)
        {
            colonies = [];
            foreach (var part in text.Split(','))
            {
                var pair = part.Split(':');
                if (pair.Length != 2
                    || !int.TryParse(pair[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var f)
                    || !int.TryParse(pair[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m))
                    return Fail(output);
                colonies.Add(new SeedColony(f, m));
            }
        }

        try
        {
            var r = SavedExport.ToReplayZip(saved, zip, colonies);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"exported tick {r.Tick}, maps {string.Join(",", r.Maps)}, {r.WorldCommands} world and {r.MapCommands} map commands to {zip}"));
            return ExitCodes.Pass;
        }
        catch (SavedExportException e)
        {
            output.WriteLine(e.Message);
            return ExitCodes.Error;
        }
    }

    private static int Fail(TextWriter output)
    {
        output.WriteLine("usage: " + Usage);
        return ExitCodes.Error;
    }
}

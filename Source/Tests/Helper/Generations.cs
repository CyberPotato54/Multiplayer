using System.Text;
using Multiplayer.Common;

namespace Tests;

public static class Generations
{
    // history/<id>/ with the given files (default: world.dat [1]) and a valid generation.toml; declaredBytes > 0
    // makes the manifest claim that size for world.dat (index and budget only; such a generation fails its check).
    public static string Write(string dataDir, int seq, DateTime utc, string kind = "joinpoint", long declaredBytes = 0,
        bool staged = false, string request = "", IReadOnlyDictionary<string, byte[]>? files = null, int tick = 100, string issuerState = "",
        string modsHash = "", string label = "")
    {
        files ??= new Dictionary<string, byte[]> { ["world.dat"] = [1] };
        var id = GenerationId.Format(seq, utc);
        var dir = Path.Combine(dataDir, "history", id);
        Directory.CreateDirectory(dir);
        var listed = new List<ManifestFile>();
        foreach (var (path, data) in files)
        {
            var full = Path.Combine(dir, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, data);
            var bytes = declaredBytes > 0 && path == "world.dat" ? declaredBytes : data.LongLength;
            listed.Add(new ManifestFile(path, bytes, HistoryText.Sha256Hex(data)));
        }
        var manifest = new GenerationManifest(1, id, seq, kind, staged, utc, tick, "", issuerState, MpVersion.Version, modsHash, request,
            listed.Sum(f => f.Bytes), listed, label);
        File.WriteAllBytes(Path.Combine(dir, GenerationManifest.FileName), new UTF8Encoding(false).GetBytes(manifest.ToToml()));
        return id;
    }

    // LoadIndex done.
    public static StandaloneHistory History(MultiplayerServer server, string dataDir, long? free = null)
    {
        var history = new StandaloneHistory(server, dataDir) { FreeBytes = _ => free };
        history.LoadIndex();
        return history;
    }

    public sealed record StartRun(MultiplayerServer Server, StandaloneHistory History);

    // Mirrors Server.cs and HistoryModule for this plan: a new standalone server on dataDir (UtcNow = () => utc ??
    // Worlds.Now.AddHours(1), settings when given), persistence.CleanupTempFiles(), the history with FreeBytes =
    // freeBytes when given, else _ => free, Files.FailFrom = failFrom, Files.FailOnly = failOnly, Files.FailName =
    // failName and Files.FailDeleteName = failDeleteName, PrepareForLoad(envRestore); then LoadInto when world.dat
    // exists, else SeedFromSaveZip and LoadInto when save.zip exists; then AdoptIfUnknown when a world loaded.
    // ServerStartException and InconsistentSavedException propagate. started, when given, gets the history before
    // PrepareForLoad runs, so a test can read StartEvents of a start that stops.
    // The faults belong to this start: the history is returned with none armed (probe F4).
    public static StartRun Start(string dataDir, string? envRestore = null, int failFrom = 0, int failOnly = 0,
        long? free = null, DateTime? utc = null, HistorySettings? settings = null, Func<string, long?>? freeBytes = null,
        string? failName = null, string? failDeleteName = null, Action<StandaloneHistory>? started = null)
    {
        var server = TestServers.Standalone(dataDir);
        server.UtcNow = () => utc ?? Worlds.Now.AddHours(1);
        if (settings != null) HistoryTestSettings.Set(server, settings);
        var persistence = server.persistence!;
        persistence.CleanupTempFiles();

        var history = new StandaloneHistory(server, dataDir) { FreeBytes = freeBytes ?? (_ => free) };
        history.Files.FailFrom = failFrom;
        history.Files.FailOnly = failOnly;
        history.Files.FailName = failName;
        history.Files.FailDeleteName = failDeleteName;
        started?.Invoke(history);
        try
        {
            history.PrepareForLoad(envRestore);

            var saveZip = Path.Combine(dataDir, "save.zip");
            var loaded = false;
            if (persistence.HasValidState())
            {
                persistence.LoadInto(server);
                loaded = true;
            }
            else if (File.Exists(saveZip))
            {
                ServerLog.Log($"Seeding Saved/ directory from {saveZip}...");
                persistence.SeedFromSaveZip(saveZip);
                persistence.LoadInto(server);
                loaded = true;
            }
            if (loaded) history.AdoptIfUnknown(server.worldData);
        }
        finally
        {
            history.Files.FailFrom = 0;
            history.Files.FailOnly = 0;
            history.Files.FailName = null;
            history.Files.FailDeleteName = null;
        }
        return new StartRun(server, history);
    }

    // Saved/ holds the world of Worlds.Server (seeded at 100, command log at 150) and factions.toml "a = 1"; history/
    // holds one kept generation g of another world: world [7], session [4], map 5 only, tick 100, issuer dylan,
    // the same factions.toml. Returns the history (index loaded) and g.
    public static (StandaloneHistory History, string G) Prepare(string dataDir)
    {
        var other = Worlds.Server(dataDir);
        other.worldData.savedGame = [7];
        other.worldData.mapData.Clear();
        other.worldData.mapData[5] = [15];
        other.worldData.mapCmds.Clear();
        other.worldData.mapCmds[ScheduledCommand.Global] = [Worlds.Cmd(100)];
        other.worldData.mapCmds[5] = [];

        var server = Worlds.Server(dataDir);
        Worlds.Seed(server);
        File.WriteAllBytes(Path.Combine(dataDir, "Saved", "factions.toml"), Encoding.UTF8.GetBytes("a = 1\n"));
        var history = History(server, dataDir);
        var result = history.StoreJoinPoint(other.worldData, 100, new JoinPointMeta("dylan", "ok"));
        if (result.Outcome != JoinPointWrite.Kept) throw new InvalidOperationException("fixture generation not kept");
        return (history, result.Id!);
    }
}

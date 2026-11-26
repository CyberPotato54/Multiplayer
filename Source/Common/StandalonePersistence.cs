using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// Manages the Saved/ directory for standalone server durable persistence.
/// Uses atomic temp-file + rename pattern for crash safety.
/// </summary>
public class StandalonePersistence
{
    public string SavedDir { get; }

    private string MapsDir => Path.Combine(SavedDir, "maps");
    private string WorldPath => Path.Combine(SavedDir, "world.dat");
    private string WorldCmdsPath => Path.Combine(SavedDir, "world_cmds.dat");
    private string SessionPath => Path.Combine(SavedDir, "session.dat");
    private string InfoPath => Path.Combine(SavedDir, "info.xml");
    private string StatePath => Path.Combine(SavedDir, "state.bin");
    private string CutPath => Path.Combine(SavedDir, "cut.bin");
    private string IncompletePath => Path.Combine(SavedDir, IncompleteJoinPointMarker);

    private string MapCmdsPath(int mapId) => Path.Combine(MapsDir, $"{mapId}_cmds.dat");

    public StandalonePersistence(string baseDir)
    {
        SavedDir = Path.Combine(baseDir, "Saved");
    }

    public const string IncompleteJoinPointMarker = "joinpoint.incomplete";

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(SavedDir);
        Directory.CreateDirectory(MapsDir);
    }

    public bool HasValidState()
    {
        return File.Exists(WorldPath);
    }

    /// <summary>
    /// Seed the Saved/ directory from a save.zip (replay format).
    /// </summary>
    public void SeedFromSaveZip(string zipPath)
    {
        EnsureDirectories();

        // The seed replaces the whole set, so nothing an earlier seed or world left behind may be loaded next to it.
        foreach (var dir in new[] { SavedDir, MapsDir })
            foreach (var file in Directory.GetFiles(dir))
                File.Delete(file);

        using var zip = ZipFile.OpenRead(zipPath);

        // World save, written last: HasValidState checks world.dat, so a seed that stops early is seeded again.
        var worldEntry = zip.GetEntry("world/000_save");
        var worldSave = worldEntry != null ? Compress(ReadEntry(worldEntry)) : null;

        // The newest tick of any seeded command. A replay zip's section tick is the client's timer, while the commands
        // in it carry the server's tick and can be ahead of it, so the seed takes the later of the two.
        var newestCmdTick = 0;

        // World commands
        var worldCmdsEntry = zip.GetEntry("world/000_cmds");
        if (worldCmdsEntry != null)
        {
            var worldCmdBytes = ReadEntry(worldCmdsEntry);
            newestCmdTick = Math.Max(newestCmdTick, NewestTickIn(worldCmdBytes, ScheduledCommand.Global));
            AtomicFile.Write(WorldCmdsPath, worldCmdBytes);
        }

        // Map saves and commands
        foreach (var entry in zip.Entries)
        {
            if (!entry.FullName.StartsWith("maps/")) continue;

            var parts = entry.FullName.Replace("maps/", "").Split('_');
            if (parts.Length < 3) continue;

            if (!int.TryParse(parts[1], out int mapId)) continue;

            if (entry.FullName.EndsWith("_save"))
                AtomicFile.Write(Path.Combine(MapsDir, $"{mapId}.dat"), Compress(ReadEntry(entry)));
            else if (entry.FullName.EndsWith("_cmds"))
            {
                var mapCmdBytes = ReadEntry(entry);
                newestCmdTick = Math.Max(newestCmdTick, NewestTickIn(mapCmdBytes, mapId));
                AtomicFile.Write(Path.Combine(MapsDir, $"{mapId}_cmds.dat"), mapCmdBytes);
            }
        }

        // Info/metadata
        var infoTick = 0;
        var infoEntry = zip.GetEntry("info");
        if (infoEntry != null)
        {
            var infoBytes = ReadEntry(infoEntry);
            AtomicFile.Write(InfoPath, infoBytes);

            try
            {
                infoTick = GetLatestTick(ReplayInfo.Read(infoBytes));
            }
            catch (Exception e)
            {
                ServerLog.Error($"Failed to seed persisted tick from info.xml: {e.Message}");
            }
        }

        // A seeded save never holds commands after its saved tick, so LoadInto's torn-save cut only fires on a real
        // interrupted save.
        WritePersistedTick(Math.Max(infoTick, newestCmdTick));

        // Session data (empty for replay format, but create the file)
        AtomicFile.Write(SessionPath, Array.Empty<byte>());

        if (worldSave != null)
            AtomicFile.Write(WorldPath, worldSave);

        ServerLog.Log($"Seeded Saved/ directory from {zipPath}");
    }

    /// <summary>
    /// Load persisted state into WorldData and return ReplayInfo if available.
    /// </summary>
    public ReplayInfo? LoadInto(MultiplayerServer server)
    {
        // A join point write that did not finish left the new world save next to older map saves and command files,
        // a world nobody played. Loading it would make it the base of every later save and backup.
        if (File.Exists(IncompletePath))
            throw new InconsistentSavedException(
                $"Saved/{IncompleteJoinPointMarker} exists: a join point was not completely written, so Saved/ holds " +
                "files of mixed age. The server does not load it. Restore Saved/ from the appdata backup (see " +
                "\"Restoring Saved/ from the appdata backup\" in docs/hosting-unraid.md).");

        if (!File.Exists(WorldPath))
            return null;

        server.worldData.savedGame = File.ReadAllBytes(WorldPath);

        server.worldData.sessionData = File.Exists(SessionPath) ? File.ReadAllBytes(SessionPath) : Array.Empty<byte>();

        var cmdFiles = new List<StoredCmdFile>();

        // Load maps
        if (Directory.Exists(MapsDir))
        {
            foreach (var mapFile in Directory.GetFiles(MapsDir, "*.dat"))
            {
                var fileName = Path.GetFileNameWithoutExtension(mapFile);
                if (fileName.EndsWith("_cmds")) continue;

                if (int.TryParse(fileName, out int mapId))
                {
                    server.worldData.mapData[mapId] = File.ReadAllBytes(mapFile);

                    var cmdsPath = MapCmdsPath(mapId);
                    if (File.Exists(cmdsPath))
                    {
                        server.worldData.mapCmds[mapId] = ReadStoredCmds(cmdsPath, mapId, cmdFiles);
                    }
                    else
                    {
                        server.worldData.mapCmds[mapId] = new List<byte[]>();
                    }
                }
            }
        }

        // Load world commands
        if (File.Exists(WorldCmdsPath))
        {
            server.worldData.mapCmds[-1] = ReadStoredCmds(WorldCmdsPath, ScheduledCommand.Global, cmdFiles);
        }
        else
        {
            server.worldData.mapCmds[-1] = new List<byte[]>();
        }

        // Command files of maps without a save belong to maps created after the last join point; the replayed world
        // commands recreate those maps.
        if (Directory.Exists(MapsDir))
        {
            foreach (var cmdsFile in Directory.GetFiles(MapsDir, "*_cmds.dat"))
            {
                var fileName = Path.GetFileNameWithoutExtension(cmdsFile);
                if (!int.TryParse(fileName[..^5], out int mapId) || mapId < 0) continue;
                if (server.worldData.mapCmds.ContainsKey(mapId)) continue;

                server.worldData.mapCmds[mapId] = ReadStoredCmds(cmdsFile, mapId, cmdFiles);
            }
        }

        // Load replay info for metadata
        ReplayInfo? info = null;
        if (File.Exists(InfoPath))
        {
            try { info = ReplayInfo.Read(File.ReadAllBytes(InfoPath)); }
            catch (Exception e) { ServerLog.Error($"Failed to read info.xml: {e.Message}"); }
        }

        var loadedTick = CutToConsistentPrefix(cmdFiles, ReadPersistedTick(), GetLatestTick(info));
        server.commands.ContinueOrderAfterLoad();

        var worldCmdCount = server.worldData.mapCmds[ScheduledCommand.Global].Count;
        var mapCmdCount = server.worldData.mapCmds.Where(kv => kv.Key >= 0).Sum(kv => kv.Value.Count);
        ServerLog.Log($"Loaded the command log from Saved/: {worldCmdCount} world and {mapCmdCount} map commands.");

        server.gameTimer = loadedTick;
        server.startingTimer = loadedTick;
        server.worldData.standaloneWorldSnapshot.tick = loadedTick;
        server.worldData.NoteLoadedWorldSize();

        foreach (var mapId in server.worldData.mapData.Keys)
        {
            server.worldData.standaloneMapSnapshots[mapId] = new StandaloneMapSnapshotState
            {
                tick = loadedTick,
            };
        }

        ServerLog.Log($"Loaded state from Saved/ directory ({server.worldData.mapData.Count} maps) at tick {loadedTick}");
        return info;
    }

    /// <summary>
    /// Writes a join point: the world save, the session, the map saves (deleting those of maps the save does not
    /// hold), every command file and the tick. Each file is replaced atomically but the set is not, so a marker file
    /// is written (flushed) first and deleted last: while it exists Saved/ may hold files of mixed age, and LoadInto
    /// refuses it. If the marker cannot be written, nothing else is touched and the old set stays whole.
    /// </summary>
    public void WriteJoinPoint(WorldData worldData, int tick)
    {
        EnsureDirectories();
        AtomicFile.Write(IncompletePath, BitConverter.GetBytes(tick));

        if (worldData.savedGame != null)
            AtomicFile.Write(WorldPath, worldData.savedGame);

        AtomicFile.Write(SessionPath, worldData.sessionData ?? Array.Empty<byte>());

        DeleteStaleMapSaves(worldData.mapData.Keys.ToHashSet());

        foreach (var (mapId, mapData) in worldData.mapData)
            AtomicFile.Write(Path.Combine(MapsDir, $"{mapId}.dat"), mapData);

        WriteCommandFiles(worldData);

        WritePersistedTick(tick);
        DeletePendingCut();
        File.Delete(IncompletePath);
    }

    /// <summary>
    /// The files a join point puts into Saved/, as relative paths with their bytes: world.dat (when a save exists),
    /// session.dat, world_cmds.dat, maps/id.dat for each map with a save, maps/id_cmds.dat for each map id in mapCmds
    /// (those without a save: the lowest MaxUnsavedMapLogs, the rest listed in LeftOutMapLogs), state.bin last. The
    /// bytes are those WriteJoinPoint writes.
    /// </summary>
    public static JoinPointFileSet JoinPointFiles(WorldData worldData, int tick)
    {
        var files = new List<(string Path, byte[] Data)>();
        if (worldData.savedGame != null)
            files.Add(("world.dat", worldData.savedGame));
        files.Add(("session.dat", worldData.sessionData ?? Array.Empty<byte>()));
        files.Add(("world_cmds.dat",
            SerializeStoredCmds(worldData.mapCmds.GetValueOrDefault(ScheduledCommand.Global) ?? [])));

        foreach (var mapId in worldData.mapData.Keys.OrderBy(id => id))
            files.Add(($"maps/{mapId}.dat", worldData.mapData[mapId]));

        var leftOut = new List<int>();
        var unsaved = 0;
        foreach (var mapId in worldData.mapCmds.Keys.Where(id => id >= 0).OrderBy(id => id))
        {
            if (!worldData.mapData.ContainsKey(mapId))
            {
                if (unsaved >= HistoryLimits.MaxUnsavedMapLogs)
                {
                    leftOut.Add(mapId);
                    continue;
                }
                unsaved++;
            }
            files.Add(($"maps/{mapId}_cmds.dat", SerializeStoredCmds(worldData.mapCmds[mapId])));
        }

        files.Add(("state.bin", BitConverter.GetBytes(tick)));
        return new JoinPointFileSet(files, leftOut);
    }

    /// <summary>
    /// Write the command log (world and map commands) and the tick next to the last join point's save. The save files
    /// stay as they are. state.bin goes last. An interrupted write leaves command files of mixed age next to an older
    /// state.bin: LoadInto drops every command at or after state.bin's tick from every file, which leaves a prefix of
    /// the history that was played. Every command file is written from memory here, so once state.bin is written a cut
    /// that an earlier load left pending in cut.bin no longer applies, and it is deleted.
    /// </summary>
    public void WriteCommandLog(WorldData worldData, int tick)
    {
        EnsureDirectories();

        WriteCommandFiles(worldData);

        WritePersistedTick(tick);
        DeletePendingCut();
    }

    /// <summary>
    /// Writes world_cmds.dat and one command file for every map id in mapCmds, also maps that have no save yet (created
    /// after the join point began), and deletes the command files of map ids no longer in mapCmds, so a cleared or
    /// replaced map log is not loaded again.
    /// </summary>
    private void WriteCommandFiles(WorldData worldData)
    {
        AtomicFile.Write(WorldCmdsPath, SerializeStoredCmds(worldData.mapCmds.GetValueOrDefault(ScheduledCommand.Global) ?? []));

        foreach (var (mapId, cmds) in worldData.mapCmds)
        {
            if (mapId >= 0)
                AtomicFile.Write(MapCmdsPath(mapId), SerializeStoredCmds(cmds));
        }

        foreach (var cmdsFile in Directory.GetFiles(MapsDir, "*_cmds.dat"))
        {
            var fileName = Path.GetFileNameWithoutExtension(cmdsFile);
            if (int.TryParse(fileName[..^5], out int mapId) && mapId >= 0 && !worldData.mapCmds.ContainsKey(mapId))
                File.Delete(cmdsFile);
        }
    }

    /// <summary>
    /// Cleanup any leftover .tmp files from interrupted writes.
    /// </summary>
    public void CleanupTempFiles()
    {
        if (!Directory.Exists(SavedDir)) return;

        foreach (var tmp in Directory.GetFiles(SavedDir, "*.tmp", SearchOption.AllDirectories))
        {
            try
            {
                File.Delete(tmp);
                ServerLog.Detail($"Cleaned up leftover temp file: {tmp}");
            }
            catch (Exception e)
            {
                ServerLog.Error($"Failed to clean temp file {tmp}: {e.Message}");
            }
        }
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static byte[] Compress(byte[] input)
    {
        using var result = new MemoryStream();
        using (var gz = new GZipStream(result, CompressionMode.Compress))
        {
            gz.Write(input, 0, input.Length);
            gz.Flush();
        }
        return result.ToArray();
    }

    // Map saves only; WriteCommandFiles handles the command files.
    private void DeleteStaleMapSaves(HashSet<int> currentMapIds)
    {
        if (!Directory.Exists(MapsDir))
            return;

        foreach (var path in Directory.GetFiles(MapsDir, "*.dat"))
        {
            var fileName = Path.GetFileNameWithoutExtension(path);
            if (!fileName.EndsWith("_cmds") && int.TryParse(fileName, out var mapId) && !currentMapIds.Contains(mapId))
                File.Delete(path);
        }
    }

    private void WritePersistedTick(int tick)
    {
        AtomicFile.Write(StatePath, BitConverter.GetBytes(tick));
    }

    /// <summary>
    /// cut.bin holds a repair that LoadInto has started and not finished: the tick from which every command is dropped
    /// and the tick to resume at. It is written (flushed, atomically) before the first file of the repair is rewritten
    /// and deleted after state.bin, so a load that finds it reaches the same cut whichever files the earlier pass
    /// reached. WriteCommandLog and WriteJoinPoint delete it too, after their own state.bin.
    /// </summary>
    private (int DropFrom, int Resume)? ReadPendingCut()
    {
        if (!File.Exists(CutPath))
            return null;

        try
        {
            var data = File.ReadAllBytes(CutPath);
            if (data.Length == 2 * sizeof(int))
                return (BitConverter.ToInt32(data, 0), BitConverter.ToInt32(data, sizeof(int)));
        }
        catch (Exception e)
        {
            ServerLog.Error($"Failed to read Saved/cut.bin: {e.Message}");
            return null;
        }

        ServerLog.Error("Saved/cut.bin is unreadable and is ignored.");
        return null;
    }

    private void WritePendingCut(int dropFrom, int resume)
    {
        var data = new byte[2 * sizeof(int)];
        BitConverter.GetBytes(dropFrom).CopyTo(data, 0);
        BitConverter.GetBytes(resume).CopyTo(data, sizeof(int));
        AtomicFile.Write(CutPath, data);
    }

    private void DeletePendingCut()
    {
        if (File.Exists(CutPath))
            File.Delete(CutPath);
    }

    private int? ReadPersistedTick()
    {
        if (!File.Exists(StatePath))
            return null;

        var data = File.ReadAllBytes(StatePath);
        return data.Length >= sizeof(int) ? BitConverter.ToInt32(data, 0) : null;
    }

    private static int GetLatestTick(ReplayInfo? info)
    {
        if (info?.sections.Count > 0)
        {
            var section = info.sections.Last();
            return Math.Max(section.start, section.end);
        }

        return 0;
    }

    /// <summary>
    /// Reads a stored command file one whole command at a time. The stored count is never used to allocate, each
    /// command frame is capped by the bytes left in the file, and a frame whose own data length exceeds the frame is
    /// damage. A file is also damaged if a command's tick is lower than the previous one's, if a command belongs to a
    /// different map than the file, or if bytes are left after the declared commands. On damage the whole commands
    /// before it are kept in memory, the original is copied to {path}.bad and flushed, and the reason and L3 are
    /// logged. Nothing is rewritten here: the file stays damaged on disk until CutToConsistentPrefix has rewritten
    /// every other file, so an interrupted repair is recomputed by the next load.
    /// </summary>
    private List<byte[]> ReadStoredCmds(string path, int expectedMapId, List<StoredCmdFile> files)
    {
        var file = new StoredCmdFile(path, expectedMapId);
        file.Cmds = ReadStoredCmdsCore(file);
        files.Add(file);
        return file.Cmds;
    }

    private List<byte[]> ReadStoredCmdsCore(StoredCmdFile file)
    {
        var path = file.Path;
        var expectedMapId = file.MapId;
        var kept = new List<byte[]>();
        var original = File.ReadAllBytes(path);
        long count = 0;
        string reason;

        try
        {
            var reader = new ByteReader(original);
            if (original.Length < sizeof(int))
                throw new ReaderException("the command count is unreadable");

            count = reader.ReadInt32();
            if (count < 0)
                throw new ReaderException("the command count is unreadable");

            var previousTick = int.MinValue;
            for (long i = 0; i < count; i++)
            {
                byte[] raw;
                try
                {
                    // maxLen is the bytes left, so a damaged length cannot make ByteReader allocate more than the file holds.
                    raw = reader.ReadPrefixedBytes(reader.Left) ?? throw new ReaderException("");
                }
                catch (Exception)
                {
                    throw new ReaderException("the file ends inside a command");
                }

                previousTick = ParseFrame(raw, expectedMapId, previousTick);

                try { kept.Add(ScheduledCommand.Serialize(ScheduledCommand.Deserialize(new ByteReader(raw)))); }
                catch (Exception) { throw new ReaderException("a command does not parse"); }
            }

            if (reader.Left != 0)
                throw new ReaderException($"{reader.Left} bytes follow the last command");

            return kept;
        }
        catch (Exception e)
        {
            // Dropping the damaged tail is safe for determinism: every client loads the same files from the server.
            reason = e is ReaderException ? e.Message : "a command does not parse";
        }

        var relative = Relative(path);
        var badName = Path.GetFileName(path) + ".bad";
        file.Damaged = true;

        try
        {
            KeepBadCopy(path, original);
            file.BadKept = true;
        }
        catch (Exception e)
        {
            ServerLog.Error($"Saved/{relative} is damaged ({reason}) but could not be kept as {badName}: {e.Message}. The file is not rewritten until a copy is kept.");
            return kept;
        }

        ServerLog.Error($"Saved/{relative}: {reason}.");
        ServerLog.Error($"Saved/{relative} is truncated: kept {kept.Count} of {count} commands. The original is kept as {badName}.");
        return kept;
    }

    /// <summary>
    /// Checks one stored command frame the way the loader accepts it and returns its tick. Throws a ReaderException
    /// whose message is the reason when the frame is damaged.
    /// </summary>
    private static int ParseFrame(byte[] raw, int expectedMapId, int previousTick)
    {
        int tick, mapId, dataLength, left;
        try
        {
            // Check the frame before ScheduledCommand.Deserialize reads its uncapped data length.
            var frame = new ByteReader(raw);
            frame.ReadEnum<CommandType>();
            tick = frame.ReadInt32();
            frame.ReadInt32(); // faction
            mapId = frame.ReadInt32();
            frame.ReadInt32(); // player
            dataLength = frame.ReadInt32();
            left = frame.Left;
        }
        catch (Exception)
        {
            throw new ReaderException("a command does not parse");
        }

        if (dataLength < 0 || dataLength > left)
            throw new ReaderException("a command's data length is beyond its frame");
        if (tick < previousTick)
            throw new ReaderException("a command's tick is lower than the previous one's");
        if (mapId != expectedMapId)
            throw new ReaderException($"a command belongs to map {mapId} in the file of map {expectedMapId}");

        return tick;
    }

    /// <summary>
    /// Copies a command file's original to {path}.bad, flushed, before it is cut. A .bad file that already exists is
    /// the first evidence of an earlier repair and is kept as it is.
    /// </summary>
    private void KeepBadCopy(string path, byte[] original)
    {
        var badPath = path + ".bad";
        if (File.Exists(badPath))
        {
            ServerLog.Error($"Saved/{Relative(badPath)} already holds a copy from an earlier repair and is not replaced.");
            return;
        }

        AtomicFile.WriteFlushed(badPath, original);
    }

    private class StoredCmdFile(string path, int mapId)
    {
        public string Path { get; } = path;
        public int MapId { get; } = mapId;
        public List<byte[]> Cmds = new();
        public bool Damaged;
        public bool BadKept; // the original was kept as .bad in this load
    }

    private string Relative(string path) =>
        path.Substring(SavedDir.Length + 1).Replace(System.IO.Path.DirectorySeparatorChar, '/');

    private static int TickOf(byte[] cmd) => ScheduledCommand.Deserialize(new ByteReader(cmd)).ticks;

    /// <summary>
    /// The newest tick among the commands at the start of a command file that the loader would accept (same frame,
    /// map and tick-order checks); 0 if there are none.
    /// </summary>
    private static int NewestTickIn(byte[] file, int expectedMapId)
    {
        var newest = 0;
        try
        {
            var reader = new ByteReader(file);
            var count = reader.ReadInt32();
            var previousTick = int.MinValue;
            for (long i = 0; i < count; i++)
            {
                var raw = reader.ReadPrefixedBytes(reader.Left) ?? throw new ReaderException("");
                previousTick = ParseFrame(raw, expectedMapId, previousTick);
                newest = Math.Max(newest, previousTick);
            }
        }
        catch (Exception)
        {
            // The loader reports the damage; the seed only needs the ticks it would accept.
        }

        return newest;
    }

    /// <summary>
    /// The command files are one history, interleaved by tick: CommandHandler.Send stamps world and map commands with
    /// the same gameTimer and a client runs the world queue before the map queues on each timer value. Cutting each
    /// damaged file on its own would hand joiners a history that was never played, so the files are cut together to a
    /// prefix of it. savedTick is null when state.bin is missing or unreadable. Returns the tick to resume at.
    /// </summary>
    private int CutToConsistentPrefix(List<StoredCmdFile> files, int? savedTick, int fallbackTick)
    {
        var changed = new HashSet<StoredCmdFile>();

        // Every cut drops the commands at or after a tick, so the cuts of one load add up to one such tick.
        int? dropFrom = null;
        void CutAt(int tick) => dropFrom = dropFrom is { } d ? Math.Min(d, tick) : tick;
        static string Where(int tick) => tick == int.MinValue ? "to empty" : $"to before tick {tick}";

        // 1. Damage cut. C is the smallest, over the damaged files, of the tick of the last command kept (before
        // everything if a file kept nothing). Strictly before C is deliberate: at tick C a lost command may have run
        // before the kept commands of the same tick in another file.
        var damaged = files.Where(f => f.Damaged).ToList();
        var damageCut = damaged.Count > 0;
        if (damageCut)
        {
            var setter = damaged.OrderBy(f => f.Cmds.Count == 0 ? int.MinValue : TickOf(f.Cmds[f.Cmds.Count - 1])).First();
            var cutTick = setter.Cmds.Count == 0 ? int.MinValue : TickOf(setter.Cmds[setter.Cmds.Count - 1]);
            var dropped = DropFrom(files, tick => tick >= cutTick, changed);
            CutAt(cutTick);
            if (dropped > 0)
                ServerLog.Error($"Saved/: cut every command file {Where(cutTick)} because {Relative(setter.Path)} is damaged. Dropped {dropped} more commands.");
        }

        // 2. A cut that an earlier load computed and did not finish writing. Its pass may have rewritten some files: a
        // rewritten file no longer reads as damaged and may have held the only commands after the saved tick, so the
        // other cuts can come out later than that load's. Its tick applied again gives that load's files back, since a
        // file it had rewritten holds nothing at or after that tick and every other file is still as that load read it.
        var pending = ReadPendingCut();
        if (pending is { } p)
        {
            var dropped = DropFrom(files, tick => tick >= p.DropFrom, changed);
            CutAt(p.DropFrom);
            ServerLog.Error($"Saved/cut.bin: an earlier start did not finish its repair. Cut every command file {Where(p.DropFrom)} and resuming at tick {p.Resume}. Dropped {dropped} more commands.");
        }

        // 3. Torn-save cut. state.bin is written last, so a command after its tick means the save was interrupted.
        // Commands stamped exactly at the saved tick can arrive after a save in the same tick, so after an interrupted
        // later save the files disagree about that tick too: everything at or after it goes. The clock is not raised.
        // Without a readable state.bin there is nothing to compare with, so this cut is skipped.
        if (savedTick is { } saved)
        {
            var newest = files.SelectMany(f => f.Cmds).Select(TickOf).DefaultIfEmpty(int.MinValue).Max();
            if (newest > saved)
            {
                var dropped = DropFrom(files, tick => tick >= saved, changed);
                CutAt(saved);
                ServerLog.Error($"Saved/ holds commands after the saved tick {saved}, up to tick {newest}: an interrupted save. Dropped {dropped} commands at or after tick {saved}.");
            }
        }

        // 4. Resume tick. When no cut of this load went below the pending one, the files are those of the load that
        // wrote it, and so is the resume tick.
        var newestKept = files.SelectMany(f => f.Cmds).Select(TickOf).DefaultIfEmpty(int.MinValue).Max();
        int resumeTick;
        if (pending is { } same && dropFrom == same.DropFrom)
        {
            resumeTick = same.Resume;
        }
        else if (savedTick is { } known)
        {
            resumeTick = known;
            if (damageCut && newestKept != int.MinValue) resumeTick = newestKept;
        }
        else
        {
            // The fallback (the replay info's tick) is only written at seed time and is stale after any join point, so
            // never resume below a command the server has stamped.
            resumeTick = Math.Max(fallbackTick, newestKept == int.MinValue ? fallbackTick : newestKept);
        }

        if (savedTick is null)
            ServerLog.Error($"Saved/state.bin is missing or unreadable. Skipped the interrupted-save check and resuming at tick {resumeTick}.");

        // 5. Rewrite in one pass. cut.bin goes first, flushed, so a crash or a failed write anywhere after it makes the
        // next load reach this load's files and resume tick, whichever files the pass had reached. Then the changed
        // files that are not damaged (each after its original is kept as .bad), the damaged files, state.bin, and last
        // the deletion of cut.bin. If a write fails the pass stops, the rest stays as it is and the next start
        // finishes it.
        var pass = files.Where(f => changed.Contains(f) && !f.Damaged)
            .Concat(files.Where(f => f.Damaged)).ToList();
        try
        {
            if (pass.Count > 0 && dropFrom is { } cut && pending != (cut, resumeTick))
                WritePendingCut(cut, resumeTick);

            foreach (var file in pass)
            {
                if (!file.BadKept)
                {
                    KeepBadCopy(file.Path, File.ReadAllBytes(file.Path));
                    file.BadKept = true;
                }

                AtomicFile.Write(file.Path, SerializeStoredCmds(file.Cmds));
            }

            if (savedTick is not { } current || resumeTick != current)
                WritePersistedTick(resumeTick);

            DeletePendingCut();
        }
        catch (Exception e)
        {
            ServerLog.Error($"Failed to rewrite Saved/ after the cut ({e.Message}). The rest of the repair is left for the next start; loading continues with the cut log.");
        }

        return resumeTick;
    }

    private static int DropFrom(List<StoredCmdFile> files, Func<int, bool> drop, HashSet<StoredCmdFile> changed)
    {
        var total = 0;
        foreach (var file in files)
        {
            var removed = file.Cmds.RemoveAll(cmd => drop(TickOf(cmd)));
            if (removed > 0) changed.Add(file);
            total += removed;
        }

        return total;
    }

    private static byte[] SerializeStoredCmds(List<byte[]> cmds)
    {
        var writer = new ByteWriter();
        writer.WriteInt32(cmds.Count);
        foreach (var cmd in cmds)
            writer.WritePrefixedBytes(cmd);
        return writer.ToArray();
    }
}

public sealed record JoinPointFileSet(IReadOnlyList<(string Path, byte[] Data)> Files, IReadOnlyList<int> LeftOutMapLogs);

/// <summary>
/// Saved/ holds files of mixed age that no load can pair safely, so the server must not load it.
/// </summary>
public class InconsistentSavedException(string message) : ServerStartException(message);

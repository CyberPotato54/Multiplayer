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
    private string SetAsidePath => Path.Combine(SavedDir, SetAsideTickFile);
    private string BuildPath => Path.Combine(SavedDir, BuildRecordFile);
    private string FactionsPath => Path.Combine(SavedDir, FactionListFile.FileName);
    private string IncompletePath => Path.Combine(SavedDir, IncompleteJoinPointMarker);

    private string MapCmdsPath(int mapId) => Path.Combine(MapsDir, $"{mapId}_cmds.dat");

    public StandalonePersistence(string baseDir)
    {
        SavedDir = Path.Combine(baseDir, "Saved");
    }

    public const string IncompleteJoinPointMarker = "joinpoint.incomplete";

    /// <summary>
    /// The build that wrote the command files next to it: two lines, the protocol and the full build string (the
    /// version with its git hash). A stored command names its handler by a position in the build's own registration
    /// lists (a Sync command holds a syncId), so only the build that wrote a log can replay it.
    /// </summary>
    public const string BuildRecordFile = "build.txt";

    /// <summary>
    /// The ticks S and L (two ints) of a start that set player commands aside: the tick of the earliest command it set
    /// aside, and the tick it resumed at. The server's tables of colonies and map claims were written while those
    /// commands ran, and the colonies and maps they made do not exist in the replayed world; what was recorded in
    /// [S, L] is suspect, and what was recorded after L came from commands that replay. The file stays until the tables
    /// are cut by it (FinishSetAside), so a crash in between loses nothing, and one that stays by an error cuts only
    /// that range. A file of four bytes (S only, an earlier form) reads as [S, the resume tick of the start that reads it].
    /// </summary>
    public const string SetAsideTickFile = "setaside.bin";

    /// <summary>The earliest tick of a player command that this load, or an earlier load that was not cleared, set aside.</summary>
    public int? SetAsideFromTick { get; private set; }

    /// <summary>The tick the start resumed at when it set commands aside (L); the cut stops there, L included.</summary>
    public int SetAsideToTick { get; private set; } = int.MaxValue;

    /// <summary>
    /// Whether a colony id was made by a command that is set aside: the id is at or above the faction counter of the join
    /// point world (the list its upload carried). A colony the world had then (a claim or a membership recorded in the
    /// span for it) stays. Without the list nothing says which is which, and every id counts as new.
    /// </summary>
    public static bool ColonyMadeBySetAside(MultiplayerServer server, int factionId) =>
        server.worldData.factionList is not { } list || factionId >= list.NextId;

    /// <summary>
    /// Whether a colony id certainly did not exist at the join point: a list says so and the id is at or above its
    /// counter. Without a list (every 0.1.2 log) nothing is known, and no claim is judged by its faction.
    /// </summary>
    public bool ColonyKnownNewSinceJoinPoint(MultiplayerServer server, int factionId) =>
        (server.worldData.factionList is { } list && factionId >= list.NextId) || droppedColonies.Contains(factionId);

    private readonly HashSet<int> droppedColonies = new();

    /// <summary>
    /// The identity module hands over the colony ids the faction memory dropped at this start. Without a faction list
    /// (every 0.1.2 log) they are what stands for "a colony the span made": a claim or dispute by one is cut as well.
    /// </summary>
    public void NoteDroppedColonies(IEnumerable<int> ids) => droppedColonies.UnionWith(ids);

    /// <summary>
    /// Whether a map was made by a command that is set aside: the join point world has no save of it. The server has no
    /// map id counter, but every map of the world is in a join point as a map save.
    /// </summary>
    public static bool MapMadeBySetAside(MultiplayerServer server, int mapId) => !server.worldData.mapData.ContainsKey(mapId);

    private readonly Dictionary<string, bool> tablesCut = new();

    /// <summary>A module reports that it cut its table at SetAsideFromTick and that the table is written (intact).</summary>
    public void NoteTableCut(string table, bool intact) => tablesCut[table] = intact;

    /// <summary>
    /// Deletes setaside.bin once both tables, the colonies (factions.toml) and the map claims (mapowners.toml), are cut
    /// and written, or have nothing to cut (no file). The file stays when one could not be read or written: the table
    /// is retried at the next start, which cuts it again. Only what was recorded in [S, L] is cut, so the file does no
    /// harm to the entries a later run records (a table that could not be read can still be written by the run).
    /// </summary>
    public void FinishSetAside()
    {
        if (SetAsideFromTick == null) return;
        if (tablesCut.GetValueOrDefault("factions") && tablesCut.GetValueOrDefault("mapowners"))
            ClearSetAsideTick();
        else
            ServerLog.Error($"Saved/{SetAsideTickFile} is kept: a table of colonies or map claims could not be cut and written. The next start cuts it again.");
    }

    /// <summary>
    /// Forgets the tick. A file that cannot be deleted is overwritten with nothing, so a later start finds no tick and
    /// cuts none of the entries a later run recorded.
    /// </summary>
    public void ClearSetAsideTick()
    {
        SetAsideFromTick = null;
        SetAsideToTick = int.MaxValue;
        ForgetSetAsideFile(SavedDir);
    }

    /// <summary>
    /// Deletes Saved/setaside.bin; a file that cannot be deleted is emptied, which reads as no tick. Never throws, so a
    /// join point or a restore that calls it cannot fail on it.
    /// </summary>
    public static void ForgetSetAsideFile(string savedDir)
    {
        var path = Path.Combine(savedDir, SetAsideTickFile);
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.WriteAllBytes(path, Array.Empty<byte>()); }
            catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException)
            {
                ServerLog.Error($"Could not delete or empty Saved/{SetAsideTickFile}: {e2.Message}. The next start cuts the tables at it again, in the range it holds.");
            }
        }
    }

    /// <summary>S and L of the file, or null when there is none, it is empty or damaged, or it cannot be read (logged).</summary>
    private (int From, int? To)? ReadSetAsideTick()
    {
        try
        {
            if (!File.Exists(SetAsidePath)) return null;
            var bytes = File.ReadAllBytes(SetAsidePath);
            if (bytes.Length == sizeof(int)) return (BitConverter.ToInt32(bytes, 0), null);
            if (bytes.Length == 2 * sizeof(int)) return (BitConverter.ToInt32(bytes, 0), BitConverter.ToInt32(bytes, sizeof(int)));
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ServerLog.Error($"Could not read Saved/{SetAsideTickFile}: {e.Message}. This start cuts the tables of colonies and map claims by nothing.");
            return null;
        }
    }

    /// <summary>The suffix of the copies LoadInto keeps of a command file whose client commands it set aside.</summary>
    public const string OtherBuildSuffix = ".otherbuild";

    /// <summary>The record of the running build. The full build string (not only the protocol) is compared: the
    /// protocol is not raised by every change of a handler table, and a build with another git hash is another
    /// table until proven otherwise. A build without a hash (no MP_GIT_HASH) compares by its version alone.</summary>
    public static string CurrentBuildRecord() => $"protocol={MpVersion.Protocol}\nbuild={MpVersion.Version}\n";

    /// <summary>
    /// The commands a stored log keeps when another build wrote it: those only the server sends, whose payloads do not
    /// name a handler by position (PauseAll, CreateJoinPoint, InitPlayerData, UnsafeActions, Sitters), and PlayerCount
    /// (the viewer baselines of a join point, two ints that only set VTR, relayed and rewritten by the server). The
    /// ViewerBaseline closing logic reads only these. A client command (Sync, Designator and DebugTools name
    /// handlers by position) is set aside, and so is a time command (TimeSpeedVote, GlobalTimeSpeed, MapTimeSpeed) of a
    /// player. The same three types issued by the server itself (playerId NoPlayer: the pause on the last leave, a
    /// reset of the votes, the hold pauses) stay: their payloads are a vote byte and an int, or one speed byte, as in
    /// 0.1.2 (checked against lr-v0.1.2), so the pause survives the span.
    ///
    /// A server-only type added later survives here by itself (CommandGate.IsServerOnly). Its payload must then not
    /// depend on a position in a handler table of the build, or it has to be set aside here instead.
    /// </summary>
    public static bool SurvivesAnotherBuild(ScheduledCommand cmd) =>
        cmd.type == CommandType.PlayerCount || CommandGate.IsServerOnly(cmd.type) ||
        (cmd.playerId == ScheduledCommand.NoPlayer &&
         cmd.type is CommandType.TimeSpeedVote or CommandType.GlobalTimeSpeed or CommandType.MapTimeSpeed);

    /// <summary>Writes the record of the running build next to the command files.</summary>
    public void WriteBuildRecord()
    {
        EnsureDirectories();
        AtomicFile.Write(BuildPath, System.Text.Encoding.UTF8.GetBytes(CurrentBuildRecord()));
    }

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

        // The seeded commands are the ones this server was given to replay: they count as this build's.
        WriteBuildRecord();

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
        // A start, a rollback or restore applied at start, and a seeded save.zip all load the world here. Its faction
        // list belongs to the world it was sent with, and an older world has a lower id counter.
        server.worldData.ForgetFactionList();
        LoadFactionList(server.worldData);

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
        SetAsideOtherBuildCommands(server, cmdFiles, loadedTick);
        server.commands.ContinueOrderAfterLoad();

        var worldCmdCount = server.worldData.mapCmds[ScheduledCommand.Global].Count;
        var mapCmdCount = server.worldData.mapCmds.Where(kv => kv.Key >= 0).Sum(kv => kv.Value.Count);
        ServerLog.Log($"Loaded the command log from Saved/: {worldCmdCount} world and {mapCmdCount} map commands.");

        server.gameTimer = loadedTick;
        server.startingTimer = loadedTick;

        // The viewer counts are in no save and no player is connected at start. The stored PlayerCount commands stay, as
        // every client that replays the log must replay the history that was played (the counts set VTR, the rate at which
        // the things of a map tick). A view the log leaves open (the server was killed, or cut) is closed at the loaded
        // tick, the first tick of the new run, so that a client counts nobody from there on. The closing commands are
        // stored and relayed like any other: a joiner and a client that reconnects both apply them at this tick.
        var closing = ViewerBaseline.ClosingPayloads(server.worldData.mapCmds[ScheduledCommand.Global]);
        foreach (var payload in closing)
            server.commands.Send(CommandType.PlayerCount, ScheduledCommand.NoFaction, ScheduledCommand.Global, payload);
        if (closing.Count > 0)
            ServerLog.Log($"Closed {closing.Count} open views at the loaded tick {loadedTick}.");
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
    /// The build record of Saved/ as text, or null when there is none (a log of 0.1.2, which wrote none) or it cannot
    /// be read.
    /// </summary>
    private string? ReadBuildRecord()
    {
        try { return File.Exists(BuildPath) ? File.ReadAllText(BuildPath) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string DescribeBuild(string? record)
    {
        if (record == null) return "no build record";
        var line = record.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("build=", StringComparison.Ordinal));
        return line != null ? line.Substring("build=".Length) : "an unreadable build record";
    }

    /// <summary>
    /// A stored command log is replayed by every client that joins, through the handler tables of the client's own
    /// build; a command written by another build (or by none that recorded itself: 0.1.2) may name a different handler.
    /// When the record is not the running build's, the client commands are taken out of the loaded log (the copies of
    /// the files as they were are kept next to them as *.otherbuild, flushed first), the files are rewritten without
    /// them and the record is written last, so a start that stops in between does it again. A log with no client
    /// command is left as it is and gets the record with its next save. The server's own commands
    /// stay (see SurvivesAnotherBuild). The world itself is not touched: it loads as before. The server still resumes at
    /// the tick of its last command-log save, so a joiner replays from the join point to that tick without the players' orders.
    /// </summary>
    private void SetAsideOtherBuildCommands(MultiplayerServer server, List<StoredCmdFile> files, int resumeTick)
    {
        if (ReadSetAsideTick() is { } held0)
        {
            SetAsideFromTick = held0.From;
            SetAsideToTick = held0.To ?? resumeTick;
        }
        var recorded = ReadBuildRecord();
        var current = CurrentBuildRecord();
        if (recorded != null && recorded.Replace("\r\n", "\n") == current) return;

        static bool ClientCmd(byte[] raw) => !SurvivesAnotherBuild(ScheduledCommand.Deserialize(new ByteReader(raw)));
        var affected = files.Where(f => f.Cmds.Any(ClientCmd)).ToList();
        var removed = affected.Sum(f => f.Cmds.Count(ClientCmd));
        var kept = files.Sum(f => f.Cmds.Count) - removed;
        var keptCopies = true;

        try
        {
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);
            foreach (var file in affected)
                AtomicFile.WriteFlushed($"{file.Path}.{stamp}{OtherBuildSuffix}", File.ReadAllBytes(file.Path));
        }
        catch (Exception e)
        {
            keptCopies = false;
            ServerLog.Error($"Could not keep a copy of the stored command files ({e.Message}). The client commands are left out of this run's log; the files stay as they are until the next save of the command log, and a start before it does the set-aside again.");
        }

        if (removed > 0)
        {
            var earliest = affected.SelectMany(f => f.Cmds.Where(ClientCmd)).Min(c => TickOf(c));
            SetAsideFromTick = SetAsideFromTick is { } held ? Math.Min(held, earliest) : earliest;
            SetAsideToTick = SetAsideToTick == int.MaxValue ? resumeTick : Math.Max(SetAsideToTick, resumeTick);
            try
            {
                AtomicFile.WriteFlushed(SetAsidePath,
                    BitConverter.GetBytes(SetAsideFromTick.Value).Concat(BitConverter.GetBytes(SetAsideToTick)).ToArray());
            }
            catch (Exception e)
            {
                ServerLog.Error($"Could not write Saved/{SetAsideTickFile} ({e.Message}). A crash before the tables are cut loses it.");
            }
        }

        foreach (var file in affected)
            file.Cmds.RemoveAll(ClientCmd);

        // The log of a map with no save that is left empty is not kept: it was made by commands that are set aside, and
        // an empty one would hold one of the MaxUnsavedMapIds slots until the next join point. A map that is gone from
        // mapCmds is the same as a map that never had commands, and the files are deleted only for ids with no save.
        var emptied = affected.Where(f => f.MapId >= 0 && f.Cmds.Count == 0 && !server.worldData.mapData.ContainsKey(f.MapId)).ToList();
        foreach (var file in emptied)
            server.worldData.mapCmds.Remove(file.MapId);

        if (keptCopies)
        {
            try
            {
                foreach (var file in affected)
                {
                    if (emptied.Contains(file)) File.Delete(file.Path);
                    else AtomicFile.Write(file.Path, SerializeStoredCmds(file.Cmds));
                }
                // Only a log that lost commands is rewritten. One that held none of the player's has nothing to protect, and
                // the record then comes with the next save of the files, which are all this build's from here on.
                if (removed > 0) WriteBuildRecord();
            }
            catch (Exception e)
            {
                ServerLog.Error($"Failed to rewrite Saved/ without the commands of another build ({e.Message}). The next start does it again.");
            }
        }

        if (removed > 0)
            ServerLog.Log($"The stored command log was written by another build ({DescribeBuild(recorded)}); this is {MpVersion.Version}: " +
                          $"set aside {removed} player commands of it (kept {kept} server commands). The world loads from its last join point, but the server resumes at tick {resumeTick}, " +
                          $"so a player who joins replays the time up to there without the players' orders and the colonists run unattended. " +
                          $"The commands are kept as Saved/*{OtherBuildSuffix} for diagnosis.");
    }

    /// <summary>
    /// Reads Saved/factions.bin into the world data, for the world save just loaded. A missing file is no list (as for a
    /// world no join point of this version has written); a file that cannot be used, or that another world's save
    /// left behind, is no list either, with one log line.
    /// </summary>
    private void LoadFactionList(WorldData worldData)
    {
        if (!File.Exists(FactionsPath)) return;
        string? reason;
        FactionList? list;
        try
        {
            list = FactionListFile.TryRead(File.ReadAllBytes(FactionsPath), worldData.savedGame!, out reason);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or IndexOutOfRangeException or ArgumentException)
        {
            // A list file must never stop a start.
            list = null;
            reason = e.Message;
        }

        if (list == null)
        {
            ServerLog.Log(FactionTexts.ListFileIgnoredLog(reason ?? "it cannot be read"));
            return;
        }

        worldData.factionList = list;
        ServerLog.Log(FactionTexts.ListLoadedLog(list.IsPlayerById.Count, list.IsPlayerById.Count(f => f.Value), list.NextId));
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

        // The faction list belongs to the world save written above: a world without one leaves no list file behind.
        if (worldData is { savedGame: { } world, factionList: { } list })
            AtomicFile.Write(FactionsPath, FactionListFile.Write(world, list));
        else if (File.Exists(FactionsPath))
            File.Delete(FactionsPath);

        AtomicFile.Write(SessionPath, worldData.sessionData ?? Array.Empty<byte>());

        DeleteStaleMapSaves(worldData.mapData.Keys.ToHashSet());

        foreach (var (mapId, mapData) in worldData.mapData)
            AtomicFile.Write(Path.Combine(MapsDir, $"{mapId}.dat"), mapData);

        WriteCommandFiles(worldData);

        WritePersistedTick(tick);
        DeletePendingCut();
        ClearSetAsideTick(); // the tables are those of the new world from here
        File.Delete(IncompletePath);
    }

    /// <summary>
    /// The files a join point puts into Saved/, as relative paths with their bytes: world.dat (when a save exists),
    /// session.dat, factions.bin (when the world has a faction list), world_cmds.dat, maps/id.dat for each map with a save, maps/id_cmds.dat for each map id in mapCmds
    /// (those without a save: the lowest MaxUnsavedMapLogs, the rest listed in LeftOutMapLogs), state.bin last. The
    /// bytes are those WriteJoinPoint writes.
    /// </summary>
    public static JoinPointFileSet JoinPointFiles(WorldData worldData, int tick)
    {
        var files = new List<(string Path, byte[] Data)>();
        if (worldData.savedGame != null)
            files.Add(("world.dat", worldData.savedGame));
        files.Add(("session.dat", worldData.sessionData ?? Array.Empty<byte>()));
        if (worldData is { savedGame: { } world, factionList: { } list })
            files.Add((FactionListFile.FileName, FactionListFile.Write(world, list)));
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

        // Last: a write that stops before this leaves files of this build under an older record, and the next start
        // sets aside commands it could have replayed, never the other way round.
        WriteBuildRecord();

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

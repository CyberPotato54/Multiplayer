namespace Multiplayer.Harness;

/// ReplayGame: the game version a replay was made on (its info's rwVersion). A copy of that version is not stale for
/// the replay, even when Steam has moved on (spec 3.12).
public sealed record GuardRequest(int Instances, bool Windowed, int PlannedMinutes, string VersionFolder,
    string? ReplayGame = null);

/// The checks before any game launch (spec 3.12, G36). Check returns one line per refusal, in a fixed order.
public static class Guard
{
    /// G35: the key under HKCU that the game's Unity player writes its preferences to.
    public const string UnityKey = @"Software\Ludeon Studios\RimWorld by Ludeon Studios";

    internal const string GameName = "RimWorldWin64";

    /// A run of this many ticks at 50 ticks a second, rounded up to whole minutes, plus 2 minutes for start and end.
    public static int PlannedMinutes(int ticks) => (int)Math.Ceiling(ticks / 50.0 / 60.0) + 2;

    /// The checks for a run that has no pid files yet: one line per refusal, in the fixed order (BUSY file, config,
    /// busy processes, foreign games, game copy, instances, owner window). Every game outside the harness root, or
    /// with no readable image, is refused.
    public static IReadOnlyList<string> Check(RunLayout layout, HarnessConfig? config, GuardRequest request,
        IProcessTable processes, DateTime localNow) =>
        Check(layout, config, request, processes, localNow, Array.Empty<string>());

    /// The check with the run's own pid files. Busy lines follow the order of config.BusyProcesses and name a process
    /// once, however many spellings of its name the config lists. A listed game counts as the run's own only while
    /// its image cannot be read and its start time, when readable, lies within 1 s of the pid row's (IsOwnEnded). A
    /// rerun's check runs right after the first phase killed its games, and a killed game can stay listed for a
    /// moment with no readable image. Any other game outside the harness root, or with no readable image, is refused.
    public static IReadOnlyList<string> Check(RunLayout layout, HarnessConfig? config, GuardRequest request,
        IProcessTable processes, DateTime localNow, IReadOnlyList<string> ownPidsPaths)
    {
        var lines = new List<string>();
        if (File.Exists(layout.BusyPath)) lines.Add($"BUSY exists at {layout.BusyPath}");
        if (config == null)
        {
            lines.Add($"harness.toml is missing at {layout.ConfigPath}");
            return lines;
        }

        var reported = new HashSet<int>();
        foreach (var busyName in config.BusyProcesses)
            foreach (var process in processes.Named(busyName))
                if (reported.Add(process.Id))
                    lines.Add($"a busy process runs: {process.Name} (pid {process.Id})");

        var own = ownPidsPaths.SelectMany(path => PidFile.Read(path)).ToList();
        foreach (var process in processes.Named(GameName))
        {
            if (IsOwnEnded(process, own)) continue;
            if (process.ImagePath == null || !IsUnder(process.ImagePath, layout.Root))
                lines.Add(Describe(process, config));
        }

        var copy = layout.GameDir(request.VersionFolder);
        if (!Directory.Exists(copy)) lines.Add($"the game copy is missing: {copy}");
        else
        {
            var copyVersion = ReadVersion(Path.Combine(copy, "Version.txt"));
            var steamVersion = ReadVersion(Path.Combine(config.SteamGame, "Version.txt"));
            var replayOnCopy = request.ReplayGame != null && copyVersion != null
                && string.Equals(request.ReplayGame.Trim(), copyVersion, StringComparison.Ordinal);
            if (copyVersion != steamVersion && !replayOnCopy)
                lines.Add($"the game copy is stale: copy {copyVersion ?? "unreadable"}, Steam {steamVersion ?? "unreadable"}");
            if (File.Exists(Path.Combine(copy, "steam_appid.txt"))) lines.Add("the game copy holds steam_appid.txt");
        }

        if (request.Instances > config.MaxInstances)
            lines.Add($"{request.Instances} instances asked, maxInstances is {config.MaxInstances}");

        var window = config.OwnerWindow;
        var inWindow = window != null && window.Contains(localNow);
        var windowText = window == null ? "none" : $"{window.From:hh\\:mm}-{window.To:hh\\:mm}";
        if (request.Windowed && !inWindow) lines.Add($"a windowed run needs the owner window ({windowText})");
        if (request.PlannedMinutes > config.MaxMinutes && !inWindow)
            lines.Add($"a run of {request.PlannedMinutes} minutes needs the owner window ({windowText}); maxMinutes is {config.MaxMinutes}");
        return lines;
    }

    /// How often a run looks for a foreign game while it plays (A63): the run stops its instances at the first look
    /// that finds one.
    public static readonly TimeSpan OwnerCheckInterval = TimeSpan.FromSeconds(1);

    /// The refusal line for a RimWorldWin64 process that is not under the harness root. The owner's Steam game gets
    /// its own wording, because the registry values it reads and writes are the ones a run changes (G35, G36).
    public static string Describe(ProcessInfo process, HarnessConfig config)
    {
        if (process.ImagePath == null) return $"another rig's game runs: unreadable image (pid {process.Id})";
        if (IsUnder(process.ImagePath, config.SteamGame)) return $"the owner's game runs: {process.ImagePath}";
        return $"another rig's game runs: {process.ImagePath} (pid {process.Id})";
    }

    /// The description of the first RimWorldWin64 process that is not the run's own (IsOwnEnded: the pid file lists it,
    /// its image cannot be read, and its start time is unreadable or within 1 s of the row's) and whose image is not
    /// under the harness root or cannot be read; null when there is none.
    public static string? FindForeignGame(RunLayout layout, HarnessConfig config, IProcessTable processes,
        string? pidsPath)
    {
        var found = Foreign(layout, processes, pidsPath);
        return found == null ? null : Describe(found, config);
    }

    /// True when a RimWorldWin64 process runs whose image is not under the harness root, or cannot be read. Such a
    /// process is the owner's game or another rig's.
    public static bool ForeignGameAlive(RunLayout layout, IProcessTable processes) =>
        ForeignGameAlive(layout, processes, null);

    /// As above, but a game the run's pid file lists and has just ended is the run's own (IsOwnEnded): it can stay
    /// listed for a moment with no readable image path, and counting it as the owner's game stopped the registry
    /// restore (first runs of Task 15).
    public static bool ForeignGameAlive(RunLayout layout, IProcessTable processes, string? pidsPath) =>
        Foreign(layout, processes, pidsPath) != null;

    /// As FindForeignGame, for a run with more than one pid file (a replay's rerun lists its own): a game any of the
    /// files lists counts as the run's own by the same rule.
    public static string? FindForeignGameOf(RunLayout layout, HarnessConfig config, IProcessTable processes,
        IReadOnlyList<string> pidsPaths)
    {
        var found = ForeignOf(layout, processes, pidsPaths);
        return found == null ? null : Describe(found, config);
    }

    public static bool ForeignGameAliveOf(RunLayout layout, IProcessTable processes, IReadOnlyList<string> pidsPaths) =>
        ForeignOf(layout, processes, pidsPaths) != null;

    /// Two runs at once (design-parallel-rig.md section 7): the pid files of every other batch slot whose slot record
    /// names a run folder, so a game of that run that has just been killed counts like the run's own (IsOwnEnded). A
    /// record left by a finished run names rows no live process matches, so it exempts nothing; a game with a readable
    /// image outside the root, or an unreadable one no file lists, stays foreign. ownSlot is 0 for the exclusive slot.
    /// Empty with concurrentRuns 1.
    public static IReadOnlyList<string> OtherSlotPids(RunLayout layout, int ownSlot, int concurrentRuns)
    {
        var paths = new List<string>();
        for (var slot = 1; concurrentRuns >= 2 && slot <= concurrentRuns; slot++)
            if (slot != ownSlot && RunSlots.ReadRecord(layout, slot) is { } record)
                paths.Add(Path.Combine(record.RunFolder, "pids"));
        return paths;
    }

    private static ProcessInfo? Foreign(RunLayout layout, IProcessTable processes, string? pidsPath) =>
        ForeignOf(layout, processes, pidsPath == null ? Array.Empty<string>() : new[] { pidsPath });

    private static ProcessInfo? ForeignOf(RunLayout layout, IProcessTable processes, IReadOnlyList<string> pidsPaths)
    {
        var own = pidsPaths.SelectMany(path => PidFile.Read(path)).ToList();
        return processes.Named(GameName).FirstOrDefault(p => !IsOwnEnded(p, own)
            && (p.ImagePath == null || !IsUnder(p.ImagePath, layout.Root)));
    }

    /// True when a listed game is one the run has just ended: a pid row lists its id, its image cannot be read, and
    /// its start time is unreadable or within 1 s of the row's (the same 1 s window Cleaner.Clean uses). A listed
    /// game with a readable image is judged by that image alone, so an id the OS reused for the owner's game is
    /// foreign.
    private static bool IsOwnEnded(ProcessInfo process, IReadOnlyList<PidRow> rows) =>
        process.ImagePath == null && rows.Any(row => row.Pid == process.Id
            && (process.StartTimeUtc == null
                || (process.StartTimeUtc.Value - row.StartTimeUtc).Duration() <= TimeSpan.FromSeconds(1)));

    /// True when path lies under folder; compares ignoring case and treats both slash kinds alike.
    public static bool IsUnder(string path, string folder)
    {
        var p = Normalize(path);
        var f = Normalize(folder).TrimEnd('/');
        return p.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string path) => path.Replace('\\', '/');

    private static string? ReadVersion(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : null; }
        catch (IOException) { return null; }
    }
}

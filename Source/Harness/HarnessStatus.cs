using System.Runtime.Versioning;

namespace Multiplayer.Harness;

/// The verbs status, selftest and prepare-build. The class is not called StatusCommand: that name belongs to
/// Multiplayer.Common.ChatCommands.
public static class HarnessStatus
{
    /// The version folder from steamGame's Version.txt, or null when it cannot be read.
    private static string? SteamVersionFolder(HarnessConfig config)
    {
        var path = Path.Combine(config.SteamGame, "Version.txt");
        try { return File.Exists(path) ? RunLayout.VersionFolder(File.ReadAllText(path)) : null; }
        catch (IOException) { return null; }
    }

    private static string? ReadVersion(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : null; }
        catch (IOException) { return null; }
    }

    public static int Status(HarnessArgs args, TextWriter output)
    {
        var layout = new RunLayout(args.Root);
        var config = HarnessConfig.Load(layout.ConfigPath);
        output.WriteLine($"root: {layout.Root}");
        if (config == null) output.WriteLine("limits: harness.toml is missing");
        else
        {
            var window = config.OwnerWindow == null
                ? "none"
                : $"{config.OwnerWindow.From:hh\\:mm}-{config.OwnerWindow.To:hh\\:mm}";
            output.WriteLine($"limits: maxInstances={config.MaxInstances} priority={config.Priority} " +
                             $"affinity={config.Affinity} maxMinutes={config.MaxMinutes} ownerWindow={window} " +
                             $"busyProcesses={(config.BusyProcesses.Count == 0 ? "none" : string.Join(",", config.BusyProcesses))}" +
                             (config.ConcurrentRuns >= 2 ? $" concurrentRuns={config.ConcurrentRuns}" : ""));
        }

        var folder = config == null ? null : SteamVersionFolder(config);
        if (config == null || folder == null) output.WriteLine("game: unknown (no Steam Version.txt)");
        else
        {
            var copy = ReadVersion(Path.Combine(layout.GameDir(folder), "Version.txt")) ?? "none";
            var steam = ReadVersion(Path.Combine(config.SteamGame, "Version.txt")) ?? "none";
            output.WriteLine($"game: copy {copy}, Steam {steam} {(copy == steam ? "same" : "STALE")}");
        }

        var installed = folder == null ? null : InstalledBuild.Read(layout.ModDir(folder));
        output.WriteLine(installed == null
            ? "build: none installed"
            : $"build: {installed.Sha} {installed.ModVersion}");

        var table = new SystemProcessTable();
        var refusals = Guard.Check(layout, config, new GuardRequest(2, false, Guard.PlannedMinutes(18000), folder ?? ""),
            table, DateTime.Now);
        if (refusals.Count == 0) output.WriteLine("guard: ok");
        else
            foreach (var refusal in refusals)
                output.WriteLine($"guard: refused: {refusal}");

        if (config?.ConcurrentRuns >= 2)
        {
            var members = SlotLines(layout, config.ConcurrentRuns, table, output);
            // The live key may hold harness values while a member lives, so no baseline is taken from it then.
            if (args.Flag("baseline") && members > 0)
            {
                output.WriteLine("refused: a run is in the registry session");
                return ExitCodes.Refused;
            }
        }

        if (!OperatingSystem.IsWindows())
        {
            output.WriteLine("registry: needs Windows");
            output.WriteLine(PendingLine(layout));
            return ExitCodes.Pass;
        }

        RegistryLines(layout, args.Flag("baseline"), output);
        output.WriteLine(PendingLine(layout));
        return ExitCodes.Pass;
    }

    /// With concurrentRuns 2 (design-parallel-rig.md section 10): who holds the slots and who is in the registry
    /// session; returns the number of live members. Status takes no lock: a batch slot is held while its record names a
    /// live harness process, and the exclusive slot is probed by a shared open of harness.lock that closes at once.
    private static int SlotLines(RunLayout layout, int concurrentRuns, IProcessTable table, TextWriter output)
    {
        var slots = new List<string> { $"exclusive {(ExclusiveHeld(layout) ? "held" : "free")}" };
        for (var slot = 1; slot <= concurrentRuns; slot++)
            slots.Add(RunSlots.ReadRecord(layout, slot) is { } record && record.Holder.IsAlive(table)
                ? $"{RunSlots.Name(slot)} held by {record.RunFolder}"
                : $"{RunSlots.Name(slot)} free");
        output.WriteLine($"slots: {string.Join("; ", slots)}");

        var members = RegistrySession.Read(layout.RegistrySessionPath)
            .Where(m => RegistrySession.IsLive(m, table)).ToList();
        var listed = string.Join(", ", members.Select(m => $"{m.Slot} {m.RunFolder}"));
        output.WriteLine($"registry session: {(members.Count == 0 ? "none" : listed)}");
        return members.Count;
    }

    /// True when harness.lock exists and a shared open of it fails: an exclusive run, or an older harness build, holds
    /// it. The probe is a shared hold while it is open, so an exclusive start in that instant is refused (the runbook
    /// says to start it again).
    private static bool ExclusiveHeld(RunLayout layout)
    {
        if (!File.Exists(layout.LockPath)) return false;
        try
        {
            using var probe = new FileStream(layout.LockPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    private static string PendingLine(RunLayout layout)
    {
        if (!File.Exists(layout.RegistryPendingPath)) return "pending registry restore: none";
        var path = File.ReadAllText(layout.RegistryPendingPath).Trim();
        return $"pending registry restore: {(path.Length == 0 ? layout.RegistryPendingPath : path)}";
    }

    [SupportedOSPlatform("windows")]
    private static void RegistryLines(RunLayout layout, bool writeBaseline, TextWriter output)
    {
        var live = new WindowsUnityPrefsStore(Guard.UnityKey).ReadDwords();
        if (writeBaseline)
        {
            Directory.CreateDirectory(layout.Root);
            RegistryGuard.WriteSnapshot(layout.RegistryBaselinePath, live);
            output.WriteLine("baseline written");
        }

        if (!File.Exists(layout.RegistryBaselinePath))
        {
            output.WriteLine("registry: no baseline (run status --baseline)");
            return;
        }

        var baseline = RegistryGuard.ReadSnapshot(layout.RegistryBaselinePath);
        var differences = new List<string>();
        foreach (var pair in baseline.OrderBy(p => p.Key, StringComparer.Ordinal))
            if (!live.TryGetValue(pair.Key, out var value))
                differences.Add($"registry: {pair.Key} is missing (baseline {pair.Value})");
            else if (value != pair.Value)
                differences.Add($"registry: {pair.Key} is {value} (baseline {pair.Value})");
        foreach (var name in live.Keys.Where(n => !baseline.ContainsKey(n)).OrderBy(n => n, StringComparer.Ordinal))
            differences.Add($"registry: {name} is {live[name]} (baseline none)");

        if (differences.Count == 0) output.WriteLine("registry: no difference from the baseline");
        else
            foreach (var line in differences)
                output.WriteLine(line);
    }

    public static int PrepareBuild(HarnessArgs args, TextWriter output)
    {
        if (args.Positional.Count != 1)
        {
            output.WriteLine("prepare-build needs one argument: the build's sha");
            return ExitCodes.Error;
        }

        var layout = new RunLayout(args.Root);
        var config = HarnessConfig.Load(layout.ConfigPath);
        if (config == null)
        {
            output.WriteLine($"harness.toml is missing at {layout.ConfigPath}");
            return ExitCodes.Error;
        }

        var folder = SteamVersionFolder(config);
        if (string.IsNullOrEmpty(folder))
        {
            output.WriteLine($"no Version.txt in {config.SteamGame}");
            return ExitCodes.Error;
        }

        // Two runs at once (design-parallel-rig.md section 8): with concurrentRuns 2 an install takes the exclusive
        // slot, so two runs never see two builds and no install falls in a gap of a live run. With 1, no lock (today).
        using var exclusive = config.ConcurrentRuns >= 2 ? RunLock.TryAcquire(layout.LockPath) : null;
        if (config.ConcurrentRuns >= 2 && exclusive == null)
        {
            output.WriteLine($"refused: a run holds harness.lock ({layout.LockPath})");
            return ExitCodes.Refused;
        }

        var sha = args.Positional[0];
        var refusal = BuildInstall.Install(layout, sha, folder, new SystemProcessTable());
        if (refusal != null)
        {
            output.WriteLine(refusal);
            return refusal.StartsWith(BuildInstall.RefusalPrefix, StringComparison.Ordinal)
                ? ExitCodes.Refused
                : ExitCodes.Error;
        }

        var installed = InstalledBuild.Read(layout.ModDir(folder));
        output.WriteLine($"installed {sha} ({installed?.ModVersion}) into {layout.ModDir(folder)}");
        return ExitCodes.Pass;
    }

    public static int Selftest(HarnessArgs args, TextWriter output)
    {
        if (!OperatingSystem.IsWindows())
        {
            output.WriteLine("selftest needs Windows");
            return ExitCodes.Error;
        }

        var failure = SelftestRegistry() ?? SelftestProcesses() ?? SelftestSlots();
        if (failure == null)
        {
            output.WriteLine("selftest registry ok");
            output.WriteLine("selftest processes ok");
            output.WriteLine("selftest slots ok");
            return ExitCodes.Pass;
        }

        output.WriteLine(failure);
        return ExitCodes.Error;
    }

    /// The failing line, or null.
    [SupportedOSPlatform("windows")]
    private static string? SelftestRegistry()
    {
        const string subKey = @"Software\rwmp-harness-selftest";
        var temp = Path.Combine(Path.GetTempPath(), "mp-harness-selftest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var store = new WindowsUnityPrefsStore(subKey);
            store.WriteDword("a", 1);
            store.WriteDword("b", 2);
            var guard = new RegistryGuard(store, Path.Combine(temp, "pending"));
            guard.Begin(Path.Combine(temp, "snapshot"));
            store.WriteDword("a", 9);
            store.WriteDword("c", 3);
            var outcome = guard.End(false);
            if (outcome.Changed.Count != 2) return $"selftest registry failed: {outcome.Changed.Count} changes reported";
            if (!outcome.Restored) return $"selftest registry failed: {outcome.Note}";
            if (store.ReadDwords().GetValueOrDefault("a") != 1) return "selftest registry failed: a was not restored";
            if (store.ReadDwords().ContainsKey("c")) return "selftest registry failed: c was not deleted";
            return null;
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(subKey, false);
            try { Directory.Delete(temp, true); }
            catch (IOException) { }
        }
    }

    /// The share modes of the slot locks on this PC's file system (design-parallel-rig.md section 13), in a temporary
    /// root: the failing line, or null.
    private static string? SelftestSlots()
    {
        var temp = Path.Combine(Path.GetTempPath(), "mp-harness-selftest-" + Guid.NewGuid().ToString("N"));
        try
        {
            return RunSlots.SelfCheck(temp);
        }
        finally
        {
            try { Directory.Delete(temp, true); }
            catch (IOException) { }
        }
    }

    private static string? SelftestProcesses()
    {
        var exe = Environment.ProcessPath ?? "";
        var temp = Path.Combine(Path.GetTempPath(), "mp-harness-selftest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        IChildProcess? child = null;
        try
        {
            child = new ProcessRunner().Start(exe, new[] { "sleep", "60" }, new Dictionary<string, string>(), null);
            var pids = Path.Combine(temp, "pids");
            new PidFile(pids).Add("selftest", child);
            var row = PidFile.Read(pids).Single();
            var root = Path.GetDirectoryName(exe) ?? "";
            var table = new SystemProcessTable();

            var skipped = Cleaner.Clean(table, new[] { row with { StartTimeUtc = row.StartTimeUtc.AddHours(-1) } }, root);
            if (child.HasExited || skipped.Count != 1 || !skipped[0].EndsWith(Cleaner.ReusedId, StringComparison.Ordinal))
                return $"selftest processes failed: a row with another start time was not skipped for that time ({string.Join("; ", skipped)})";

            var ended = Cleaner.Clean(table, new[] { row }, root);
            if (!child.WaitForExit(TimeSpan.FromSeconds(5)))
                return $"selftest processes failed: the child was not ended ({string.Join("; ", ended)})";
            return null;
        }
        finally
        {
            if (child != null)
            {
                if (!child.HasExited) child.Kill();
                child.Dispose();
            }

            try { Directory.Delete(temp, true); }
            catch (IOException) { }
        }
    }
}

using System.ComponentModel;
using System.Globalization;
using System.Text;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// The seed verb: mp-harness seed <name> [--force] (spec 3.3, G20). One instance hosts a generated map through the
/// driver's seed verb and the orchestrator keeps the replay zip it wrote.
public static class SeedCommand
{
    private const string Role = "seed";
    private static readonly TimeSpan OuterLimit = TimeSpan.FromMinutes(5);

    /// G20: plain is multifaction 0 and async time 0; mf is 1 and 1.
    public static readonly IReadOnlyDictionary<string, (bool Multifaction, bool AsyncTime)> Seeds =
        new Dictionary<string, (bool Multifaction, bool AsyncTime)>
        {
            ["plain"] = (false, false),
            ["mf"] = (true, true),
            // Multifaction, async time and LowestWins: the seed of the visit link's vote scenarios (Task 17c).
            ["mf-lw"] = (true, true),
            // Economy stage 1: colony A with its trade beacon, pods and caravan; their plan runs econ-seed-a.
            ["econ-a"] = (true, true),
            ["econ-a-sync"] = (true, false),
            // Design-sync 2.7: mf with a Lost Tribe host colony, whose faction def (PlayerTribe) and culture differ from
            // a new friend's spectator (PlayerColony). Rows R2-1 and R2-4 create on it.
            ["mf-tribe"] = (true, true),
        };

    /// The scenario of each seed whose colony does not start as Crashlanded.
    public static readonly IReadOnlyDictionary<string, string> SeedScenarios = new Dictionary<string, string>
    {
        ["mf-tribe"] = "LostTribe",
    };

    /// The time control the seed verb hosts with, for the seeds that name one (the others keep the default).
    public static readonly IReadOnlyDictionary<string, string> SeedTimeControls =
        new Dictionary<string, string> { ["mf-lw"] = "LowestWins" };

    /// The driver verb that makes the seed: econ-seed-a for the economy seeds, else seed.
    public static string VerbOf(string name) =>
        name.StartsWith("econ-", StringComparison.Ordinal) ? "econ-seed-a" : "seed";

    public static Plan SeedPlan(string runDir, string name)
    {
        var (mf, async) = Seeds[name];
        var outZip = Path.Combine(runDir, Role, "out.zip");
        var args = new List<string> { "harness", "120", "0.05", mf ? "1" : "0", async ? "1" : "0", outZip };
        // The economy seeds also name their difficulty (ledger ruling A96 b); the other seeds keep the seed verb's own.
        if (VerbOf(name) == "econ-seed-a")
            args.Add(EconSeedRules.DifficultyDefName);
        else if (SeedScenarios.TryGetValue(name, out var scenario))
            args.Add(scenario);
        // The seed verb's seventh argument is a scenario or a time control, told apart by its value.
        else if (SeedTimeControls.TryGetValue(name, out var timeControl))
            args.Add(timeControl);
        var steps = new List<PlanStep>
        {
            new(new PlanCondition(ConditionKind.Menu), VerbOf(name), args),
            new(new PlanCondition(ConditionKind.TimerAfter, 0), "quit", Array.Empty<string>()),
        };
        return new Plan(Role, Path.Combine(RunLayout.HarnessDir(runDir, Role), "events.log"), steps);
    }

    public static string SeedText(string name, BuildInfo build, string versionLine, SeedInfo info, DateTime utc)
    {
        var lines = new[]
        {
            $"name={name}",
            $"build={build.Sha}",
            $"modVersion={build.ModVersion}",
            $"game={versionLine}",
            $"mods={string.Join(",", InstanceTemplate.ActiveMods)}",
            "seedString=harness",
            "mapSize=120",
            "coverage=0.05",
            $"multifaction={Bool(info.Multifaction)}",
            $"asyncTime={Bool(info.AsyncTime)}",
            $"hostFaction={info.HostFactionId.ToString(CultureInfo.InvariantCulture)}",
            $"maps={string.Join(",", info.MapIds.Select(m => m.ToString(CultureInfo.InvariantCulture)))}",
            $"created={utc.ToString("O", CultureInfo.InvariantCulture)}",
        };
        return string.Join("\n", lines) + "\n";
    }

    /// SeedText without the generated-seed lines (seedString, mapSize, coverage), plus where the seed came from, its
    /// colonies and the run that made it (G58).
    public static string ExportedSeedText(string name, string from, BuildInfo build, string versionLine, SeedInfo info,
        string runFolder, DateTime utc)
    {
        var lines = SeedText(name, build, versionLine, info, utc).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(l => !l.StartsWith("seedString=", StringComparison.Ordinal)
                        && !l.StartsWith("mapSize=", StringComparison.Ordinal)
                        && !l.StartsWith("coverage=", StringComparison.Ordinal))
            .ToList();
        lines.Add($"from={from}");
        lines.Add("colonies=" + string.Join(",",
            (info.Colonies ?? Array.Empty<SeedColony>()).Select(c =>
                $"{c.FactionId.ToString(CultureInfo.InvariantCulture)}:{c.MapId.ToString(CultureInfo.InvariantCulture)}")));
        lines.Add($"run={runFolder}");
        return string.Join("\n", lines) + "\n";
    }

    private static string Bool(bool value) => value ? "true" : "false";

    public static int Run(RigContext ctx, string name, bool force)
    {
        var layout = ctx.Layout;
        var clock = ctx.Clock;
        void Say(string text) => ctx.Out.WriteLine($"[{clock.LocalNow:HH:mm:ss}] {text}");

        if (!Seeds.ContainsKey(name))
        {
            Say($"unknown seed: {name} (known: {string.Join(", ", Seeds.Keys)})");
            return ExitCodes.Error;
        }

        var target = layout.SeedZip(name);
        if (File.Exists(target) && !force)
        {
            Say($"seed {name} exists at {target}: pass --force to replace it");
            return ExitCodes.Error;
        }

        var versionPath = Path.Combine(ctx.Config.SteamGame, "Version.txt");
        if (!File.Exists(versionPath))
        {
            Say($"cannot read {versionPath}");
            return ExitCodes.Error;
        }

        var versionLine = File.ReadAllLines(versionPath).FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";
        var folder = RunLayout.VersionFolder(versionLine);
        var installed = InstalledBuild.Read(layout.ModDir(folder));
        var buildInfo = installed == null ? null : BuildInfo.Read(layout.BuildDir(installed.Sha));
        if (installed == null || buildInfo == null)
        {
            Say("no build installed: run prepare-build");
            return ExitCodes.Error;
        }

        var refusals = Guard.Check(layout, ctx.Config, new GuardRequest(1, false, 5, folder), ctx.Processes,
            clock.LocalNow);
        if (refusals.Count > 0)
        {
            foreach (var refusal in refusals) Say($"refused: {refusal}");
            return ExitCodes.Refused;
        }

        using var runLock = RunLock.TryAcquire(layout.LockPath);
        if (runLock == null)
        {
            Say($"another run holds harness.lock ({layout.LockPath})");
            return ExitCodes.Refused;
        }

        // Two runs at once (design-parallel-rig.md section 9): the seed is written under its writer lock.
        using var seedLocks = ctx.Config.ConcurrentRuns >= 2 ? new SeedLocks(layout) : null;
        if (seedLocks?.Write(name) is { } seedRefusal)
        {
            Say(seedRefusal);
            return ExitCodes.Refused;
        }

        Say("guard ok");
        var start = clock.UtcNow;
        var runDir = layout.NewRunDir(start, $"seed-{name}");
        Say($"run folder {runDir}");

        var dataDir = RunLayout.InstanceDir(runDir, Role);
        var harnessDir = RunLayout.HarnessDir(runDir, Role);
        Directory.CreateDirectory(harnessDir);
        InstanceTemplate.Write(dataDir, versionLine, LaunchMode.Batch,
            Path.Combine(ctx.ExeDir, InstanceTemplate.PrefsTemplateFile));
        var planPath = Path.Combine(harnessDir, "plan.txt");
        File.WriteAllText(planPath, PlanText.Format(SeedPlan(runDir, name)), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(harnessDir, "signals.txt"), "");
        var spec = new InstanceSpec(Role, dataDir, "HarnessSeed", null, planPath, LaunchMode.Batch);
        var profile = LaunchProfile.For(layout, folder, versionLine);
        var pids = new PidFile(Path.Combine(runDir, "pids"));

        var registry = new RegistryGuard(ctx.Prefs, layout.RegistryPendingPath);
        var foreignDetail = Guard.FindForeignGame(layout, ctx.Config, ctx.Processes, Path.Combine(runDir, "pids"));
        var foreignGameSeen = foreignDetail != null;
        registry.Begin(Path.Combine(runDir, "registry-before.txt"));
        string? failure = foreignDetail;
        GameProcess? game = null;
        try
        {
            try
            {
                if (foreignDetail == null)
                    game = GameProcess.Start(ctx.Runner, profile, spec, pids, ctx.Config.Priority, ctx.Config.Affinity);
            }
            catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
            {
                failure = $"could not start the instance: {e.Message}";
            }

            if (game != null)
            {
                var done = false;
                failure = WaitForSeed(game, ctx, runDir, start, VerbOf(name), ref foreignGameSeen, ref done);
                if (failure == null) failure = WaitForQuit(game, clock, ctx.Timings, done);
                if (!game.Child.HasExited)
                {
                    game.Child.Kill();
                    Say($"killed the instance pid {game.Child.Id}");
                }
            }
        }
        finally
        {
            foreignGameSeen |= Guard.ForeignGameAlive(layout, ctx.Processes, Path.Combine(runDir, "pids"));
            var outcome = registry.End(foreignGameSeen);
            File.WriteAllText(Path.Combine(runDir, "run.txt"), $"seed={name}\nregistry={outcome.Note}\n");
            game?.Dispose();
        }

        if (failure != null)
        {
            Say($"seed {name} failed: {failure}");
            return ExitCodes.Error;
        }

        var outZip = Path.Combine(dataDir, "out.zip");
        if (!File.Exists(outZip))
        {
            Say($"seed {name} failed: the instance wrote no {outZip}");
            return ExitCodes.Error;
        }

        SeedInfo info;
        try
        {
            info = SeedInfo.FromZip(name, outZip);
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            Say($"seed {name} failed: out.zip is unreadable: {e.Message}");
            return ExitCodes.Error;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(outZip, target, true);
        File.WriteAllText(layout.SeedText(name), SeedText(name, buildInfo, versionLine, info, clock.UtcNow),
            new UTF8Encoding(false));
        Say($"seed {name} written: {target}");
        return ExitCodes.Pass;
    }

    /// Reads events until the driver's seed step finished. Null on ok=true, else the failure.
    private static string? WaitForSeed(GameProcess game, RigContext ctx, string runDir, DateTime start, string verb,
        ref bool foreignGameSeen, ref bool done)
    {
        var clock = ctx.Clock;
        var lastPoll = clock.UtcNow;
        while (true)
        {
            var exited = game.Child.HasExited;
            string? result = null;
            var finished = false;
            foreach (var e in game.ReadEvents())
            {
                if (e.Name == "done") done = true;
                if (finished) continue;
                if (e.Name == "planerror")
                {
                    result = $"plan line {e.Get("line")}: {e.Get(EventLine.TextKey)}";
                    finished = true;
                }
                else if (e.Name == "step" && e.Get("verb") == verb)
                {
                    result = e.Get("ok") == "true" ? null : $"{verb} step failed: {e.Get(EventLine.TextKey)}";
                    finished = true;
                }
            }

            if (finished) return result;

            if (exited) return $"the instance exited with code {game.Child.ExitCode} before the seed step finished";
            if (clock.UtcNow - start > OuterLimit)
                return $"the seed step did not finish within {(int)OuterLimit.TotalMinutes} minutes";
            if (clock.UtcNow - lastPoll >= Guard.OwnerCheckInterval)
            {
                lastPoll = clock.UtcNow;
                var foreign = Guard.FindForeignGame(ctx.Layout, ctx.Config, ctx.Processes,
                    Path.Combine(runDir, "pids"));
                if (foreign != null)
                {
                    foreignGameSeen = true;
                    return foreign;
                }
            }

            clock.Sleep(ctx.Timings.Loop);
        }
    }

    /// After the seed step the plan quits: waits for the done event and the exit within Grace.
    private static string? WaitForQuit(GameProcess game, IClock clock, RigTimings timings, bool done)
    {
        var deadline = clock.UtcNow + timings.Grace;
        while (true)
        {
            var exited = game.Child.HasExited;
            foreach (var e in game.ReadEvents())
                if (e.Name == "done") done = true;
            if (exited) return done ? null : "the instance exited without its done event";
            if (clock.UtcNow >= deadline) return "the instance did not quit within Grace";
            clock.Sleep(timings.Loop);
        }
    }
}

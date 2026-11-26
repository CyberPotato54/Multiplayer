using System.ComponentModel;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.Versioning;
using System.Text;
using System.Xml;
using Multiplayer.Common;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// ticks: timer ticks to run after the log's end. Localise: a difference in two processes gets a rerun that stops at
/// the difference (spec 3.4, "Localising"). Heavy mode (G63): SaveEvery (H2, A only), ReloadEvery (H1, A only) and
/// Roundtrip (H3, one process) exclude each other; Dense narrows a save or reload schedule to the ticks around T.
public sealed record ReplayRequest(string Input, int Ticks = 18000, int Speed = 3, int Sample = 600,
    bool SameProcess = false, bool Localise = true, LaunchMode Mode = LaunchMode.Batch,
    int? SaveEvery = null, int? ReloadEvery = null, int? Dense = null, int? Roundtrip = null);

/// Kind is seed, zip or saved.
public sealed record ReplayInput(string Kind, string Path, ReplayInfo Info);

/// The replay verb's run (spec 3.4, G59): a stored world and its command log replay in two processes, or twice in one,
/// with the digests compared during the run, and a rerun that localises a difference.
public static class ReplayRun
{
    public const string Name = "replay";

    private const string InputFile = "input.zip";
    private const string RerunFolder = "rerun";

    // Input.

    /// A directory holding world.dat is a Saved directory (a history generation is one); a path to an existing .zip is
    /// a replay zip; a plain name with a seed zip is a seed.
    public static ReplayInput Resolve(RunLayout layout, string input)
    {
        if (Directory.Exists(input) && File.Exists(Path.Combine(input, "world.dat")))
            return new ReplayInput("saved", input, ReadSavedInfo(input));
        if (input.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(input))
            return new ReplayInput("zip", input, ReadZipInfo(input));
        if (RunLayout.IsPlainName(input) && File.Exists(layout.SeedZip(input)))
        {
            var zip = layout.SeedZip(input);
            return new ReplayInput("seed", zip, ReadZipInfo(zip));
        }

        throw new ArgumentException($"no seed, zip or Saved directory named {input}");
    }

    private static ReplayInfo ReadZipInfo(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.GetEntry("info");
            if (entry != null)
            {
                using var stream = entry.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                return ReplayInfo.Read(memory.ToArray());
            }
        }
        catch (Exception e) when (e is InvalidDataException or IOException or InvalidOperationException)
        {
        }

        throw new ArgumentException($"{path} holds no replay info: a desync zip is no replay input");
    }

    private static ReplayInfo ReadSavedInfo(string dir)
    {
        ReplayInfo info;
        try
        {
            info = ReplayInfo.Read(File.ReadAllBytes(Path.Combine(dir, "info.xml")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            throw new ArgumentException($"{dir}: info.xml is missing or unreadable");
        }

        // The export holds one section whose start and end are state.bin's tick (deviation 10).
        try
        {
            var state = File.ReadAllBytes(Path.Combine(dir, "state.bin"));
            if (state.Length != 4) throw new IOException("state.bin is not four bytes");
            var tick = BitConverter.ToInt32(state, 0);
            info.sections = [new ReplaySection(tick, tick)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ArgumentException($"{dir}: state.bin is missing or unreadable");
        }

        return info;
    }

    /// Writes (a Saved directory) or copies (a zip or seed) the input to input.zip in the run folder.
    public static string Materialize(ReplayInput input, string runDir)
    {
        var target = Path.Combine(runDir, InputFile);
        if (input.Kind == "saved")
        {
            if (File.Exists(target)) File.Delete(target);
            SavedExport.ToReplayZip(input.Path, target);
        }
        else File.Copy(input.Path, target, true);

        return target;
    }

    /// The last section's end.
    public static int LogEnd(ReplayInfo info) => info.sections.Count == 0 ? 0 : info.sections[^1].end;

    /// G66: the minutes of the log and the ticks after it, twice for the same-process run, and ten seconds for each
    /// scheduled save or reload of a heavy run (one for the round trip).
    public static int PlannedMinutes(ReplayRequest r, int logEnd)
    {
        var minutes = Guard.PlannedMinutes((logEnd + r.Ticks) * (r.SameProcess ? 2 : 1));
        var count = r.Roundtrip != null ? 1 : HeavySchedule(r, logEnd).Count;
        return minutes + (count * 10 + 59) / 60;
    }

    /// G63: the timers of `every` K from logEnd + K up to logEnd + ticks - 1, the last timer the hook sees (G47).
    /// With dense T the timers are T - 10 to T + 9 that lie from logEnd + 1 to logEnd + ticks - 1, and K is unused.
    public static IReadOnlyList<int> Schedule(int logEnd, int ticks, int every, int? dense)
    {
        var last = logEnd + ticks - 1;
        var result = new List<int>();
        if (dense is { } t)
        {
            for (var timer = t - 10; timer <= t + 9; timer++)
                if (timer >= logEnd + 1 && timer <= last)
                    result.Add(timer);
            return result;
        }

        if (every < 1) return result;
        for (var timer = logEnd + every; timer <= last; timer += every) result.Add(timer);
        return result;
    }

    private static IReadOnlyList<int> HeavySchedule(ReplayRequest r, int logEnd) =>
        r.SaveEvery is { } save ? Schedule(logEnd, r.Ticks, save, r.Dense)
        : r.ReloadEvery is { } reload ? Schedule(logEnd, r.Ticks, reload, r.Dense)
        : Array.Empty<int>();

    /// The scenario name of a run: replay, replay-h1 (reload), replay-h2 (save) or replay-h3 (round trip).
    public static string ScenarioOf(ReplayRequest r) =>
        r.ReloadEvery != null ? Name + "-h1"
        : r.SaveEvery != null ? Name + "-h2"
        : r.Roundtrip != null ? Name + "-h3"
        : Name;

    /// A heavy run that would take no save or reload cannot establish trust: a one-process plan has no saves, an empty
    /// schedule leaves both digests equal without any canonical save, and two heavy options exclude each other. Null
    /// when the request is sound.
    public static string? HeavyRefusal(ReplayRequest r, int logEnd)
    {
        if (new[] { r.SaveEvery, r.ReloadEvery, r.Roundtrip }.Count(x => x != null) > 1)
            return "--save-every, --reload-every and --roundtrip exclude each other";
        if (OneProcess(r) && (r.SaveEvery != null || r.ReloadEvery != null))
            return "--save-every and --reload-every run in two processes";
        if ((r.SaveEvery != null || r.ReloadEvery != null) && HeavySchedule(r, logEnd).Count == 0)
        {
            var (option, every, what) = r.SaveEvery is { } save ? ("--save-every", save, "save")
                : ("--reload-every", r.ReloadEvery!.Value, "reload");
            return r.Ticks < 2
                ? $"{option} {every} puts no {what} in a run of {r.Ticks} tick: " +
                  $"no timer lies after the log's end {logEnd}"
                : $"{option} {every} puts no {what} in the timers {logEnd + 1} to {logEnd + r.Ticks - 1}";
        }

        return null;
    }

    private static bool Heavy(ReplayRequest r) => r.SaveEvery != null || r.ReloadEvery != null || r.Roundtrip != null;

    /// A run with one process: the same-process replay and the round trip.
    private static bool OneProcess(ReplayRequest r) => r.SameProcess || r.Roundtrip != null;

    // The plans.

    /// logEnd: the log's end, which the heavy steps and the level 2 hash at the end of a two-process replay need
    /// (G63); null leaves them out.
    public static Plan PlanFor(string role, string runDir, ReplayRequest r, int? quitAt, int? logEnd = null)
    {
        var harness = RunLayout.HarnessDir(runDir, role);
        var zip = Path.Combine(RunLayout.InstanceDir(runDir, role), InputFile);
        var events = Path.Combine(harness, "events.log");
        var ticks = r.Ticks.ToString(CultureInfo.InvariantCulture);
        var speed = r.Speed.ToString(CultureInfo.InvariantCulture);

        PlanStep Step(PlanCondition condition, string verb, params string[] args) => new(condition, verb, args);
        PlanStep TickStep(int timer, string verb, params string[] args) =>
            Step(new PlanCondition(ConditionKind.TickEquals, timer), verb, args);
        var menu = new PlanCondition(ConditionKind.Menu);
        var playing = new PlanCondition(ConditionKind.Playing);

        if (quitAt != null)
            return new Plan(role, events, new[]
            {
                Step(menu, "replay", zip, ticks, speed),
                // The level 2 dump at the difference's tick names the element (G63).
                TickStep(quitAt.Value, "savehash", "xml"),
                TickStep(quitAt.Value, "quit"),
            }, Path.Combine(harness, "digest.log"), 1);

        if (r.SameProcess)
            return new Plan(role, events, new[]
            {
                Step(menu, "replay", zip, ticks, speed),
                Step(playing, "replay", zip, ticks, speed, Path.Combine(harness, "digest-2.log")),
                Step(playing, "mark", "end"),
                Step(playing, "quit"),
            }, Path.Combine(harness, "digest-1.log"), r.Sample);

        var steps = new List<PlanStep>
        {
            Step(menu, "replay", zip, ticks, speed),
            Step(playing, "mark", "end"),
            Step(playing, "quit"),
        };
        if (logEnd is { } end)
        {
            // Tick steps keep ascending order: the schedule, then the level 2 hash at the last timer the hook sees.
            if (role == "a" && r.Roundtrip is { } roundtrip)
                // The dumps let the verdict name the node inside each element that changed.
                steps.Add(TickStep(roundtrip, "roundtrip", "xml"));
            if (role == "a")
                foreach (var timer in HeavySchedule(r, end))
                    steps.Add(TickStep(timer, r.ReloadEvery != null ? "reload" : "savehash"));
            if (r.Roundtrip == null && r.SaveEvery == null)
                steps.Add(TickStep(end + r.Ticks - 1, "savehash", "xml"));
        }

        return new Plan(role, events, steps, Path.Combine(harness, "digest.log"), r.Sample);
    }

    // One phase: the first run, or the rerun.

    private sealed class Role(string name, string username, LaunchMode mode)
    {
        public string Name { get; } = name;
        public string Username { get; } = username;
        public LaunchMode Mode { get; } = mode;
        public Plan Plan { get; set; } = null!;
        public InstanceSpec Spec { get; set; } = null!;
        public GameProcess? Process { get; set; }
        public List<(LogTail Tail, string Side)> Tails { get; } = new();
        public List<HarnessEvent> Events { get; } = new();
        public bool Done { get; set; }
        public int? EndTimer { get; set; }
    }

    private sealed class Phase(string dir, int endTick)
    {
        public string Dir { get; } = dir;
        public string PidsPath => Path.Combine(Dir, "pids");
        public List<Role> Roles { get; } = new();
        public DigestComparer Comparer { get; } = DigestComparer.ForEnd(endTick);
        public string? StartFailure { get; set; }
        public string? Foreign { get; set; }
        public string? PlanDetail { get; set; }
        public string? Limit { get; set; }
    }

    private static Phase RunPhase(RigContext ctx, ReplayRequest r, string phaseDir, string inputZip, string gameVersion,
        string folder, double budgetMinutes, int? quitAt, int? logEnd, string? foreignAtStart,
        IReadOnlyList<string> pidFiles, Action<string> say)
    {
        var layout = ctx.Layout;
        var clock = ctx.Clock;
        var phase = new Phase(phaseDir, (logEnd ?? 0) + r.Ticks) { Foreign = foreignAtStart };
        Directory.CreateDirectory(phaseDir);
        var roleNames = OneProcess(r) && quitAt == null ? new[] { "a" } : new[] { "a", "b" };
        var prefsTemplate = Path.Combine(ctx.ExeDir, InstanceTemplate.PrefsTemplateFile);
        foreach (var name in roleNames)
        {
            var role = new Role(name, name == "a" ? "HarnessA" : "HarnessB", r.Mode);
            var dataDir = RunLayout.InstanceDir(phaseDir, name);
            var harnessDir = RunLayout.HarnessDir(phaseDir, name);
            Directory.CreateDirectory(harnessDir);
            InstanceTemplate.Write(dataDir, gameVersion, role.Mode, prefsTemplate);
            File.Copy(inputZip, Path.Combine(dataDir, InputFile), true);
            role.Plan = PlanFor(name, phaseDir, r, quitAt, logEnd);
            File.WriteAllText(Path.Combine(harnessDir, "plan.txt"), PlanText.Format(role.Plan), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(harnessDir, "signals.txt"), "");
            role.Spec = new InstanceSpec(name, dataDir, role.Username, null, Path.Combine(harnessDir, "plan.txt"),
                role.Mode);
            if (r.SameProcess && quitAt == null)
            {
                role.Tails.Add((new LogTail(role.Plan.DigestPath!), "a"));
                role.Tails.Add((new LogTail(Path.Combine(harnessDir, "digest-2.log")), "b"));
            }
            else role.Tails.Add((new LogTail(role.Plan.DigestPath!), name));
            phase.Roles.Add(role);
        }

        var profile = LaunchProfile.For(layout, folder, gameVersion);
        var pids = new PidFile(phase.PidsPath);
        try
        {
            try
            {
                if (phase.Foreign == null)
                    foreach (var role in phase.Roles)
                        role.Process = GameProcess.Start(ctx.Runner, profile, role.Spec, pids, ctx.Config.Priority,
                            ctx.Config.Affinity);
            }
            catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
            {
                phase.StartFailure = $"could not start the instances: {e.Message}";
            }

            if (phase.StartFailure == null && phase.Foreign == null)
            {
                var limit = TimeSpan.FromMinutes(ctx.Timings.BudgetFactor * budgetMinutes);
                var begin = clock.UtcNow;
                var lastCheck = begin;
                while (true)
                {
                    // A63: the owner's game appeared; the instances go at once.
                    if (clock.UtcNow - lastCheck >= Guard.OwnerCheckInterval)
                    {
                        lastCheck = clock.UtcNow;
                        phase.Foreign = Guard.FindForeignGameOf(layout, ctx.Config, ctx.Processes, pidFiles);
                        if (phase.Foreign != null) break;
                    }

                    var exited = phase.Roles.Select(x => x.Process!.Child.HasExited).ToList();
                    foreach (var role in phase.Roles) Read(role, phase);
                    // The rerun runs on past a difference at its own tick D, so the level 2 dump gets written.
                    if (phase.PlanDetail != null) break;
                    if (phase.Comparer.FirstDiff is { } diff && (quitAt == null || diff.Tick < quitAt)) break;
                    if (phase.Roles.Select((x, i) => x.Done || exited[i]).All(x => x)) break;
                    if (clock.UtcNow - begin >= limit)
                    {
                        phase.Limit = $"the limit of {(int)limit.TotalMinutes} minutes passed";
                        say(phase.Limit);
                        break;
                    }

                    clock.Sleep(ctx.Timings.Loop);
                }
            }
        }
        finally
        {
            foreach (var role in phase.Roles)
                if (role.Process != null && !role.Process.Child.HasExited)
                {
                    var child = role.Process.Child;
                    child.Kill();
                    say($"killed {role.Name} pid {child.Id}");
                }

            foreach (var role in phase.Roles)
                if (role.Process != null)
                    Read(role, phase);

            foreach (var role in phase.Roles) role.Process?.Dispose();
        }

        return phase;
    }

    /// One non-blocking look at a role: its events, then its digest lines (a line written before an event is read
    /// before the event is acted on at the next look).
    private static void Read(Role role, Phase phase)
    {
        if (role.Process == null) return;
        foreach (var e in role.Process.ReadEvents())
        {
            role.Events.Add(e);
            switch (e.Name)
            {
                case "mark" when e.Get("name") == "end":
                    role.EndTimer = e.GetInt("timer") ?? 0;
                    break;
                case "done":
                    role.Done = true;
                    break;
                case "step" when e.Get("ok") == "false":
                    phase.PlanDetail ??= $"{role.Name} step {e.Get("n")} ({e.Get("verb")}): {e.Get(EventLine.TextKey)}";
                    break;
                case "hookerror":
                    phase.PlanDetail ??= $"{role.Name} tick hook: {e.Get(EventLine.TextKey)}";
                    break;
                case "planerror":
                    phase.PlanDetail ??= $"{role.Name} plan line {e.Get("line")}: {e.Get(EventLine.TextKey)}";
                    break;
            }
        }

        foreach (var (tail, side) in role.Tails)
            foreach (var line in tail.ReadNew())
                phase.Comparer.Add(side, line);
    }

    // The run.

    public static int Run(RigContext ctx, ReplayRequest r)
    {
        var layout = ctx.Layout;
        var clock = ctx.Clock;
        void Say(string text) => ctx.Out.WriteLine($"[{clock.LocalNow:HH:mm:ss}] {text}");

        ReplayInput input;
        try
        {
            input = Resolve(layout, r.Input);
        }
        catch (ArgumentException e)
        {
            Say(e.Message);
            return ExitCodes.Error;
        }

        var steamVersionPath = Path.Combine(ctx.Config.SteamGame, "Version.txt");
        var steamLine = File.Exists(steamVersionPath)
            ? File.ReadAllLines(steamVersionPath).FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? ""
            : "";
        // The copy of the replay's own game version runs it; an input that names no version runs on Steam's.
        var replayGame = string.IsNullOrWhiteSpace(input.Info.rwVersion) ? null : input.Info.rwVersion.Trim();
        var gameVersion = replayGame ?? steamLine;
        if (gameVersion.Length == 0)
        {
            Say($"cannot read {steamVersionPath}");
            return ExitCodes.Error;
        }

        var folder = RunLayout.VersionFolder(gameVersion);
        var installed = InstalledBuild.Read(layout.ModDir(folder));
        var buildInfo = installed == null ? null : BuildInfo.Read(layout.BuildDir(installed.Sha));
        if (installed == null || buildInfo == null)
        {
            Say("no build installed: run prepare-build");
            return ExitCodes.Error;
        }

        var logEnd = LogEnd(input.Info);
        var refusal0 = HeavyRefusal(r, logEnd);
        if (refusal0 != null)
        {
            Say(refusal0);
            return ExitCodes.Error;
        }

        var planned = PlannedMinutes(r, logEnd);
        var windowed = r.Mode == LaunchMode.Windowed;
        var refusals = Guard.Check(layout, ctx.Config,
            new GuardRequest(OneProcess(r) ? 1 : 2, windowed, planned, folder, replayGame), ctx.Processes,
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

        Say("guard ok");
        var start = clock.UtcNow;
        var scenario = ScenarioOf(r);
        var runDir = layout.NewRunDir(start, r.SameProcess ? "replay-same" : scenario);
        Say($"run folder {runDir}");
        var runTxt = Path.Combine(runDir, "run.txt");
        File.WriteAllText(runTxt, string.Join("\n", new[]
        {
            $"scenario={scenario}",
            $"input={r.Input}",
            $"kind={input.Kind}",
            $"inputPath={input.Path}",
            $"rwVersion={replayGame ?? "none"}",
            $"build={installed.Sha}",
            $"modVersion={installed.ModVersion}",
            $"game={gameVersion}",
            $"logEnd={logEnd.ToString(CultureInfo.InvariantCulture)}",
            $"ticks={r.Ticks.ToString(CultureInfo.InvariantCulture)}",
            $"speed={r.Speed.ToString(CultureInfo.InvariantCulture)}",
            $"sample={r.Sample.ToString(CultureInfo.InvariantCulture)}",
            $"sameProcess={r.SameProcess}",
            $"saveEvery={r.SaveEvery?.ToString(CultureInfo.InvariantCulture) ?? "none"}",
            $"reloadEvery={r.ReloadEvery?.ToString(CultureInfo.InvariantCulture) ?? "none"}",
            $"dense={r.Dense?.ToString(CultureInfo.InvariantCulture) ?? "none"}",
            $"roundtrip={r.Roundtrip?.ToString(CultureInfo.InvariantCulture) ?? "none"}",
            $"launch={r.Mode}",
            $"plannedMinutes={planned.ToString(CultureInfo.InvariantCulture)}",
            $"started={start.ToString("O", CultureInfo.InvariantCulture)}",
        }) + "\n", new UTF8Encoding(false));

        string inputZip;
        try
        {
            inputZip = Materialize(input, runDir);
        }
        catch (SavedExportException e)
        {
            Say(e.Message);
            File.AppendAllText(runTxt, $"error={e.Message}\n");
            return ExitCodes.Error;
        }

        var registry = new RegistryGuard(ctx.Prefs, layout.RegistryPendingPath);
        var pidsPath = Path.Combine(runDir, "pids");
        var foreignDetail = Guard.FindForeignGame(layout, ctx.Config, ctx.Processes, pidsPath);
        var foreignGameSeen = foreignDetail != null;
        registry.Begin(Path.Combine(runDir, "registry-before.txt"));

        Phase first;
        Phase? rerun = null;
        var findings = new List<string>();
        var rerunPids = Path.Combine(runDir, RerunFolder, "pids");
        try
        {
            first = RunPhase(ctx, r, runDir, inputZip, gameVersion, folder, planned, null, logEnd, foreignDetail,
                new[] { pidsPath }, Say);
            foreignGameSeen |= first.Foreign != null;
            // The verdict keeps its token (G59 has no slow token); the budget message lives in run.txt.
            if (first.Limit != null) File.AppendAllText(runTxt, $"limit={first.Limit}\n");
            var diff = first.Comparer.FirstDiff;
            // Heavy runs do not localise (G63).
            if (diff != null && r.Localise && !r.SameProcess && !Heavy(r) && first.Foreign == null)
                rerun = Localise(ctx, r, runDir, inputZip, gameVersion, folder, replayGame, windowed, start, diff,
                    pidsPath, rerunPids, findings, Say, ref foreignGameSeen);
        }
        finally
        {
            foreignGameSeen |= Guard.ForeignGameAliveOf(layout, ctx.Processes, new[] { pidsPath, rerunPids });
            var outcome = registry.End(foreignGameSeen);
            File.AppendAllText(runTxt, $"registry={outcome.Note}\n");
            foreach (var line in outcome.Changed) File.AppendAllText(runTxt, $"registryChange={line}\n");
        }

        return Conclude(ctx, r, first, rerun, findings, installed, buildInfo, gameVersion, runDir, start, logEnd);
    }

    /// The second phase of the run (same lock, same registry guard): both instances replay with every tick digested
    /// and quit at the first difference's tick.
    private static Phase? Localise(RigContext ctx, ReplayRequest r, string runDir, string inputZip, string gameVersion,
        string folder, string? replayGame, bool windowed, DateTime start, DigestDiff diff, string pidsPath,
        string rerunPids, List<string> findings, Action<string> say, ref bool foreignGameSeen)
    {
        var clock = ctx.Clock;
        findings.Add($"first run: {DigestComparer.Describe(diff)}");
        var d = diff.Tick;
        var used = (int)Math.Ceiling((clock.UtcNow - start).TotalMinutes);
        var rerunMinutes = Guard.PlannedMinutes(d);
        var refusals = Guard.Check(ctx.Layout, ctx.Config,
            new GuardRequest(2, windowed, used + rerunMinutes, folder, replayGame), ctx.Processes, clock.LocalNow,
            new[] { pidsPath });
        if (refusals.Count > 0)
        {
            foreach (var refusal in refusals)
            {
                say($"rerun refused: {refusal}");
                findings.Add($"rerun refused: {refusal}");
            }

            return null;
        }

        var rerunDir = Path.Combine(runDir, RerunFolder);
        say($"rerun to tick {d} in {rerunDir}");
        File.AppendAllText(Path.Combine(runDir, "run.txt"), $"rerun=tick {d}\n");
        var foreignAtStart = Guard.FindForeignGame(ctx.Layout, ctx.Config, ctx.Processes, pidsPath);
        var phase = RunPhase(ctx, r, rerunDir, inputZip, gameVersion, folder, rerunMinutes, d, null, foreignAtStart,
            new[] { pidsPath, rerunPids }, say);
        foreignGameSeen |= phase.Foreign != null;
        if (phase.Limit != null) File.AppendAllText(Path.Combine(runDir, "run.txt"), $"rerunLimit={phase.Limit}\n");

        if (phase.Foreign != null)
            findings.Add($"rerun stopped: {phase.Foreign}");
        else if (phase.Comparer.FirstDiff is { } d2)
        {
            findings.Add($"rerun: {DigestComparer.Describe(d2)}");
            if (d2.Tick != d) findings.Add($"the first difference moved from tick {d} to tick {d2.Tick}");
        }
        else if (phase.StartFailure == null && phase.PlanDetail == null && phase.Roles.All(x => x.Done)
                 && phase.Comparer.Summary().Level0Ticks > 0)
            findings.Add($"the rerun showed no difference up to tick {d}: the first difference did not reproduce");
        else
        {
            var why = phase.StartFailure ?? phase.PlanDetail ?? phase.Limit
                ?? (phase.Roles.FirstOrDefault(x => !x.Done) is { } open
                    ? $"{open.Name} exited before it wrote done"
                    : "no digest line was compared");
            findings.Add($"rerun ended without a result: {why}");
        }

        if (phase.Foreign == null) AddLevel2Findings(ctx, phase, d, findings);
        return phase;
    }

    /// The rerun's level 2 dump at tick D: each element whose hash differs, with the first difference inside it when
    /// both sides wrote the XML.
    private static void AddLevel2Findings(RigContext ctx, Phase phase, int d, List<string> findings)
    {
        var harnessA = RunLayout.HarnessDir(phase.Dir, "a");
        var harnessB = RunLayout.HarnessDir(phase.Dir, "b");
        var shaA = Path.Combine(harnessA, SaveFiles.Sha(d));
        var shaB = Path.Combine(harnessB, SaveFiles.Sha(d));
        if (!File.Exists(shaA) || !File.Exists(shaB)) return;
        try
        {
            var ignore = SaveIgnoreList.Load(Path.Combine(ctx.ExeDir, SaveIgnoreList.FileName));
            var differs = SaveHashes.Differs(SaveElements.ReadSha(File.ReadAllText(shaA)),
                SaveElements.ReadSha(File.ReadAllText(shaB)), ignore);
            if (differs.Count == 0) return;
            var xmlA = Path.Combine(harnessA, SaveFiles.Xml(d));
            var xmlB = Path.Combine(harnessB, SaveFiles.Xml(d));
            XmlDocument? docA = null, docB = null;
            if (File.Exists(xmlA) && File.Exists(xmlB))
            {
                docA = ReadDump(xmlA);
                docB = ReadDump(xmlB);
            }

            foreach (var path in differs)
            {
                var detail = docA != null && docB != null ? SaveHashes.FirstXmlDifference(docA, docB, path) : null;
                findings.Add(detail == null ? $"level 2 at tick {d}: {path}" : $"level 2 at tick {d}: {path}: {detail}");
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or XmlException or SaveIgnoreException
                                      or UnauthorizedAccessException)
        {
            findings.Add($"level 2 at tick {d}: the save hashes cannot be read: {e.Message}");
        }
    }

    /// The first difference inside each differing element, as one finding "<label>: <path>: <detail>", when both sides
    /// wrote the XML dump. H3 and the end hash use it; without both dumps it adds nothing.
    private static void AddXmlDetails(string label, string dumpA, string dumpB, IReadOnlyList<string> differs,
        List<string> findings)
    {
        if (!File.Exists(dumpA) || !File.Exists(dumpB)) return;
        try
        {
            var docA = ReadDump(dumpA);
            var docB = ReadDump(dumpB);
            foreach (var path in differs)
                if (SaveHashes.FirstXmlDifference(docA, docB, path) is { } detail)
                    findings.Add($"{label}: {path}: {detail}");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or XmlException
                                      or UnauthorizedAccessException)
        {
            findings.Add($"{label}: the dumps cannot be read: {e.Message}");
        }
    }

    private static void AddCheckpointDetails(string runDir, IEnumerable<CheckpointItem> items, List<string> findings)
    {
        var harnessA = RunLayout.HarnessDir(runDir, "a");
        var harnessB = RunLayout.HarnessDir(runDir, "b");
        foreach (var item in items.Where(x => x.Differs.Count > 0))
            AddXmlDetails($"checkpoint {item.Tick}", Path.Combine(harnessA, SaveFiles.Xml(item.Tick)),
                Path.Combine(harnessB, SaveFiles.Xml(item.Tick)), item.Differs, findings);
    }

    private static XmlDocument ReadDump(string path)
    {
        using var file = File.OpenRead(path);
        using var gz = new GZipStream(file, CompressionMode.Decompress);
        var doc = new XmlDocument();
        doc.Load(gz);
        return doc;
    }

    private static int Conclude(RigContext ctx, ReplayRequest r, Phase first, Phase? rerun, List<string> findings,
        InstalledBuild installed, BuildInfo buildInfo, string gameVersion, string runDir, DateTime start, int logEnd)
    {
        var instances = first.Roles.Select(x => new InstanceFacts(x.Name, x.Mode, x.Events.ToList())).ToList();
        var summary = first.Comparer.Summary();
        // The round trip runs one process, so it has no instance B; the same-process replay compares its second pass
        // as B's digest.
        var digest = new DigestFacts(true, r.Roundtrip == null, r.Sample, r.Sample, summary);
        var scenario = ScenarioOf(r);
        SaveIgnoreList ignore;
        string? ignoreFailure = null;
        try
        {
            ignore = SaveIgnoreList.Load(Path.Combine(ctx.ExeDir, SaveIgnoreList.FileName));
        }
        catch (SaveIgnoreException e)
        {
            // Without the list no save comparison is sound, so none is made and the run ends as a plan error.
            ignore = SaveIgnoreList.Parse("");
            ignoreFailure = $"{SaveIgnoreList.FileName}: {e.Message}";
        }

        // The level 2 hash at the end of a two-process replay (spec 3.4, G62): one checkpoint item at logEnd + ticks - 1.
        // H2 takes none, because it is the run that makes a build trusted; the other heavy runs and the same-process
        // replay take none either.
        CheckpointFacts? checkpoints = null;
        if (ignoreFailure == null && !r.SameProcess && r.SaveEvery == null && r.Roundtrip == null)
        {
            var items = new List<CheckpointItem>();
            if (SaveHashes.CompareAt(RunLayout.HarnessDir(runDir, "a"), RunLayout.HarnessDir(runDir, "b"),
                    logEnd + r.Ticks - 1, ignore) is { } item)
                items.Add(item);
            checkpoints = new CheckpointFacts(CheckpointTrust.IsTrusted(ctx.Layout, installed.Sha), items);
        }

        // H3: the save before the reload against the save after it (G63).
        IReadOnlyList<string>? roundtripDiffers = null;
        string? roundtripMissing = null;
        if (ignoreFailure == null && r.Roundtrip is { } roundtripAt)
        {
            var harness = RunLayout.HarnessDir(runDir, "a");
            var before = Path.Combine(harness, SaveFiles.Sha(roundtripAt, SaveFiles.Before));
            var after = Path.Combine(harness, SaveFiles.Sha(roundtripAt, SaveFiles.After));
            if (File.Exists(before) && File.Exists(after))
                roundtripDiffers = SaveHashes.Differs(SaveElements.ReadSha(File.ReadAllText(before)),
                    SaveElements.ReadSha(File.ReadAllText(after)), ignore);
            else roundtripMissing = $"a: no round trip at tick {roundtripAt}";
        }

        var facts = new RunFacts(scenario, StandaloneDesyncCheck.Report, 0, RigEnd.ReachedEnd, null, 0,
            new List<string>(), new List<SyncStatsPoll>(), new List<RunEvent>(), instances, new List<string>(),
            new List<string>(), digest, checkpoints);
        var errors = ErrorRule.Check(instances, facts.ServerErrors, ctx.Known);
        var seconds = (ctx.Clock.UtcNow - start).TotalSeconds;
        var none = Array.Empty<string>();

        VerdictResult result;
        var missing = first.Roles.Where(x => x.EndTimer == null)
            .Select(x => $"{x.Name}: the replay did not reach its end").ToList();
        var unrun = first.Roles.Where(x => x.EndTimer != null)
            .Select(x => (Role: x, Steps: PlanCheck.UnrunTickSteps(x.Plan, x.Events, x.EndTimer!.Value)))
            .FirstOrDefault(x => x.Steps.Count > 0);
        if (first.Foreign != null)
            result = new VerdictResult("inconclusive", "owners-game", ExitCodes.Inconclusive, first.Foreign, none, none,
                errors, -1);
        else if (summary.FirstDiff != null)
        {
            // The rerun adds findings only: the first run's result stays.
            if (findings.Count == 0) findings.Add($"first run: {DigestComparer.Describe(summary.FirstDiff)}");
            result = new VerdictResult("desync", "digest", ExitCodes.Desync, null, findings, none, errors, -1);
        }
        else if (roundtripDiffers is { Count: > 0 })
        {
            findings.Add($"roundtrip {r.Roundtrip}: {string.Join(", ", roundtripDiffers)}");
            var harnessA = RunLayout.HarnessDir(runDir, "a");
            AddXmlDetails($"roundtrip {r.Roundtrip}",
                Path.Combine(harnessA, SaveFiles.Xml(r.Roundtrip!.Value, SaveFiles.Before)),
                Path.Combine(harnessA, SaveFiles.Xml(r.Roundtrip!.Value, SaveFiles.After)), roundtripDiffers, findings);
            result = new VerdictResult("desync", "roundtrip", ExitCodes.Desync, null, findings, none, errors, -1);
        }
        else if (checkpoints != null && checkpoints.Trusted && checkpoints.Items.Any(x => x.Differs.Count > 0))
        {
            foreach (var item in checkpoints.Items.Where(x => x.Differs.Count > 0))
                findings.Add($"checkpoint {item.Tick}: {string.Join(", ", item.Differs)}");
            AddCheckpointDetails(runDir, checkpoints.Items, findings);
            result = new VerdictResult("desync", "checkpoint", ExitCodes.Desync, null, findings, none, errors, -1);
        }
        else if (first.StartFailure != null)
            result = new VerdictResult("error", "start", ExitCodes.Error, first.StartFailure, none, none, errors, -1);
        else if (first.PlanDetail != null)
            result = new VerdictResult("error", "plan", ExitCodes.Error, first.PlanDetail, none, none, errors, -1);
        else if (missing.Count > 0)
            result = new VerdictResult("error", "replay-missing", ExitCodes.Error, string.Join("; ", missing), none,
                none, errors, -1);
        else if (roundtripMissing != null)
            result = new VerdictResult("error", "replay-missing", ExitCodes.Error, roundtripMissing, none, none, errors,
                -1);
        else if (unrun.Role != null)
            result = new VerdictResult("error", "plan", ExitCodes.Error,
                $"{unrun.Role.Name} never ran tick step {unrun.Steps[0].Index} ({unrun.Steps[0].Verb} at tick {unrun.Steps[0].Tick})",
                none, none, errors, -1);
        else if (ignoreFailure != null)
            result = new VerdictResult("error", "plan", ExitCodes.Error, ignoreFailure, none, none, errors, -1);
        else if (r.SaveEvery != null && !SavedAnything(first))
            // A skip event names its step for the unrun-step rule, so a run whose hook skipped every save would pass
            // and make the build trusted with no canonical save.
            result = new VerdictResult("error", "plan", ExitCodes.Error,
                "a ran no savehash step: every save step was skipped", none, none, errors, -1);
        else if (errors.Reasons.Count > 0 || errors.LogLimit)
        {
            var reasons = new List<string>(errors.Reasons);
            if (errors.LogLimit) reasons.Add("loglimit");
            result = new VerdictResult("inconclusive", string.Join(",", reasons), ExitCodes.Inconclusive, null, none,
                none, errors, -1);
        }
        else if (checkpoints != null && checkpoints.Items.Any(x => x.Missing != null))
        {
            foreach (var item in checkpoints.Items.Where(x => x.Missing != null))
                findings.Add($"checkpoint {item.Tick}: missing on {item.Missing}");
            result = new VerdictResult("inconclusive", "checkpoint-missing", ExitCodes.Inconclusive, null, findings,
                none, errors, -1);
        }
        else if (checkpoints != null && checkpoints.Items.Any(x => x.Differs.Count > 0))
        {
            foreach (var item in checkpoints.Items.Where(x => x.Differs.Count > 0))
                findings.Add($"checkpoint {item.Tick}: {string.Join(", ", item.Differs)}");
            AddCheckpointDetails(runDir, checkpoints.Items, findings);
            result = new VerdictResult("inconclusive", "checkpoint-untrusted", ExitCodes.Inconclusive, null, findings,
                none, errors, -1);
        }
        else if (summary.Level0Ticks == 0 && r.Roundtrip == null)
            result = new VerdictResult("inconclusive", "digest-missing", ExitCodes.Inconclusive, null, none, none,
                errors, -1);
        else
            result = new VerdictResult("pass", "", ExitCodes.Pass, null, none, none, errors, -1);

        IReadOnlyList<string> evidence = none;
        if (result.Result != "pass")
        {
            var copied = Evidence.Collect(runDir).ToList();
            foreach (var role in first.Roles)
                foreach (var file in new[] { "digest-1.log", "digest-2.log" })
                    Copy(Path.Combine(RunLayout.HarnessDir(runDir, role.Name), file), runDir, $"{role.Name}/{file}",
                        copied);
            if (rerun != null)
                foreach (var role in rerun.Roles)
                {
                    foreach (var file in new[] { "digest.log", "events.log" })
                        Copy(Path.Combine(RunLayout.HarnessDir(rerun.Dir, role.Name), file), runDir,
                            $"{RerunFolder}/{role.Name}/{file}", copied);
                    var rerunHarness = RunLayout.HarnessDir(rerun.Dir, role.Name);
                    if (Directory.Exists(rerunHarness))
                        foreach (var save in Directory.GetFiles(rerunHarness, "save-*")
                                     .Where(x => SaveFiles.IsSaveFile(Path.GetFileName(x)))
                                     .OrderBy(x => x, StringComparer.Ordinal))
                            Copy(save, runDir, $"{RerunFolder}/{role.Name}/{Path.GetFileName(save)}", copied);
                }
            evidence = copied;
        }

        var info = new RunInfo(scenario, installed.Sha, buildInfo.Sha, gameVersion, r.Mode, r.Mode, seconds, evidence);
        var json = VerdictJson.Write(result, facts, info);
        File.WriteAllText(Path.Combine(runDir, "verdict.json"), json, new UTF8Encoding(false));
        var evidenceDir = Path.Combine(runDir, Evidence.FolderName);
        if (Directory.Exists(evidenceDir))
            File.WriteAllText(Path.Combine(evidenceDir, "verdict.json"), json, new UTF8Encoding(false));

        var reason = result.Reason.Length > 0 ? " " + result.Reason : "";
        ctx.Out.WriteLine($"[{ctx.Clock.LocalNow:HH:mm:ss}] verdict {result.Result}{reason} (exit {result.ExitCode})");
        return result.ExitCode;
    }

    /// Whether role a wrote at least one `step ok=true verb=savehash` event.
    private static bool SavedAnything(Phase phase) =>
        phase.Roles.Where(x => x.Name == "a").SelectMany(x => x.Events)
            .Any(e => e.Name == "step" && e.Get("ok") == "true" && e.Get("verb") == "savehash");

    private static void Copy(string source, string runDir, string relative, List<string> copied)
    {
        if (!File.Exists(source)) return;
        var destination = Path.Combine(runDir, Evidence.FolderName, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = new FileStream(destination, FileMode.Create, FileAccess.Write);
        input.CopyTo(output);
        copied.Add(relative);
    }
}

/// The replay verb: mp-harness replay <input> [options] (G59).
public static class ReplayVerb
{
    public const string Usage =
        "replay a seed, zip or Saved directory in two processes or twice in one: replay <input> [--ticks N] [--speed S] [--same-process] [--save-every K | --reload-every K | --roundtrip T]";

    private static readonly string[] KnownFlags = { "twice", "same-process", "no-localise", "windowed" };

    private static string FullUsage() =>
        "usage: mp-harness replay <input> [--ticks N] [--speed 1-4] [--sample K] [--twice | --same-process] " +
        "[--no-localise] [--windowed] [--save-every K | --reload-every K] [--dense T] [--roundtrip T] [--root <dir>]";

    public static int Execute(HarnessArgs args, TextWriter output)
    {
        var unknown = args.UnknownFlags(KnownFlags);
        if (unknown.Count > 0) return UsageError(output, $"unknown flag: --{unknown[0]}");
        if (args.Positional.Count != 1) return UsageError(output, "replay needs one input");
        if (args.Flag("twice") && args.Flag("same-process"))
            return UsageError(output, "--twice and --same-process exclude each other");

        var ticks = args.IntOption("ticks", 18000);
        var speed = args.IntOption("speed", 3);
        var sample = args.IntOption("sample", 600);
        if (ticks < 1) return UsageError(output, "--ticks needs a positive number");
        if (speed < 1 || speed > 4) return UsageError(output, "--speed needs 1 to 4");
        if (sample < 1) return UsageError(output, "--sample needs a positive number");

        // Heavy mode (G63): at most one of the three, and their own number rules.
        var saveEvery = OptionalCount(args, "save-every");
        var reloadEvery = OptionalCount(args, "reload-every");
        var dense = OptionalCount(args, "dense");
        var roundtrip = OptionalCount(args, "roundtrip");
        foreach (var name in new[] { "save-every", "reload-every", "dense", "roundtrip" })
            if (args.Option(name) != null && OptionalCount(args, name) == null)
                return UsageError(output, $"--{name} needs a positive number");
        if (new[] { saveEvery, reloadEvery, roundtrip }.Count(x => x != null) > 1)
            return UsageError(output, "--save-every, --reload-every and --roundtrip exclude each other");
        if (dense != null && saveEvery == null && reloadEvery == null)
            return UsageError(output, "--dense needs --save-every or --reload-every");
        if (roundtrip != null && (args.Flag("twice") || args.Flag("same-process")))
            return UsageError(output, "--roundtrip excludes --twice and --same-process");
        if ((saveEvery != null || reloadEvery != null) && args.Flag("same-process"))
            return UsageError(output, $"--{(saveEvery != null ? "save-every" : "reload-every")} runs in two processes");

        var input = args.Positional[0];
        ReplayInput resolved;
        try
        {
            resolved = ReplayRun.Resolve(new RunLayout(args.Root), input);
        }
        catch (ArgumentException e)
        {
            return UsageError(output, e.Message);
        }

        // A round trip or dense timer must be one the hook sees (G47): logEnd + 1 to logEnd + ticks - 1.
        var logEnd = ReplayRun.LogEnd(resolved.Info);
        foreach (var (name, timer) in new[] { ("roundtrip", roundtrip), ("dense", dense) })
            if (timer is { } t && (t < logEnd + 1 || t > logEnd + ticks - 1))
                return UsageError(output,
                    $"--{name} {t} lies outside the replay's timers {logEnd + 1} to {logEnd + ticks - 1}");

        var request = new ReplayRequest(input, ticks, speed, sample, args.Flag("same-process"),
            !args.Flag("no-localise"), args.Flag("windowed") ? LaunchMode.Windowed : LaunchMode.Batch,
            saveEvery, reloadEvery, dense, roundtrip);
        var empty = ReplayRun.HeavyRefusal(request, logEnd);
        if (empty != null) return UsageError(output, empty);
        if (!OperatingSystem.IsWindows())
        {
            output.WriteLine("replay needs Windows");
            return ExitCodes.Error;
        }

        return OnWindows(args, output, request);
    }

    /// The option's value when it is a positive integer, else null (also when the option is absent).
    private static int? OptionalCount(HarnessArgs args, string name) =>
        int.TryParse(args.Option(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : null;

    [SupportedOSPlatform("windows")]
    private static int OnWindows(HarnessArgs args, TextWriter output, ReplayRequest request)
    {
        var context = RunCommand.BuildContext(args, output, out var failure);
        return context == null ? failure : ReplayRun.Run(context, request);
    }

    private static int UsageError(TextWriter output, string message)
    {
        output.WriteLine(FullUsage());
        output.WriteLine(message);
        return ExitCodes.Error;
    }
}

using System.ComponentModel;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Multiplayer.Common;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// The hosted scenario's request (spec 3.3, G64). SaveSeed: the seed name that a passing run saves A's game to.
public sealed record HostedRequest(string Seed, int Ticks = 18000, int Speed = 3, int Sample = 600,
    bool Digest = true, bool DebugMode = false, string? SaveSeed = null, bool Force = false,
    LaunchMode ModeA = LaunchMode.Batch, LaunchMode ModeB = LaunchMode.Batch, string? ModSet = null);

/// The hosted scenario (spec 3.3, G64): instance A loads a seed and hosts it on 127.0.0.1 with the client's own server,
/// instance B connects, and the rig reads the same digests and events as in a rig run, with no Server.exe. It follows
/// the pattern of ReplayTwice (G65): guard and lock, registry Begin and End, a look for a foreign game every
/// Guard.OwnerCheckInterval, kills through the handles.
public static class HostedRun
{
    public const string Name = "hosted";
    private const string InputFile = "input.zip";
    private const string OutputFile = "out.zip";
    private const int FirstPort = 30512, LastPort = 30531;

    private static readonly HashSet<string> HarmlessWindows = new() { "Dialog_MessageBox" };

    /// G66: the planned minutes of a hosted run, one more with --save-seed.
    public static int PlannedMinutes(HostedRequest r) => Guard.PlannedMinutes(r.Ticks) + (r.SaveSeed != null ? 1 : 0);

    /// The plans of both instances. B's plan is pair-run's; A's is pair-run's A behind a host step, with the save step
    /// before the quit when the run saves a seed (G64).
    public static (Plan A, Plan B) Plans(string runDir, HostedRequest r, SeedInfo seed, int port)
    {
        var pair = Scenarios.Build(new ScenarioOptions("pair-run", seed, runDir, r.Ticks, r.Speed, Port: port,
            Sample: r.Sample, Digest: r.Digest));
        var instanceA = RunLayout.InstanceDir(runDir, "a");
        var steps = new List<PlanStep>
        {
            new(new PlanCondition(ConditionKind.Menu), "host",
                new[]
                {
                    Path.Combine(instanceA, InputFile), port.ToString(CultureInfo.InvariantCulture),
                    r.DebugMode ? "1" : "0"
                })
        };
        var rest = pair.PlanA.Steps.ToList();
        var quit = rest[^1];
        rest.RemoveAt(rest.Count - 1);
        steps.AddRange(rest);
        if (r.SaveSeed != null)
            steps.Add(new PlanStep(new PlanCondition(ConditionKind.Event, 0, "save"), "save-replay",
                new[] { Path.Combine(instanceA, OutputFile) }));
        steps.Add(quit);
        return (pair.PlanA with { Steps = steps }, pair.PlanB);
    }

    public static int Run(RigContext ctx, HostedRequest r) => new Session(ctx, r).Run();

    private sealed class Role(string name, string username, LaunchMode mode)
    {
        public string Name { get; } = name;
        public string Username { get; } = username;
        public LaunchMode Mode { get; } = mode;
        public Plan Plan { get; set; } = null!;
        public InstanceSpec? Spec { get; set; }
        public GameProcess? Process { get; set; }
        public bool Plays { get; set; }
        public DateTime LastBeat { get; set; }
        public bool Done { get; set; }
        public bool ExitSeen { get; set; }
        public bool Desynced { get; set; }
        public bool Saved { get; set; }
        public Dictionary<string, int> Marks { get; } = new();
        public List<HarnessEvent> Events { get; } = new();
        public Dictionary<string, (DateTime First, DateTime Last)> Windows { get; } = new();
        public LogTail? DigestTail { get; set; }
    }

    private sealed class Session(RigContext ctx, HostedRequest r)
    {
        private readonly RunLayout layout = ctx.Layout;
        private readonly IClock clock = ctx.Clock;
        private readonly DigestComparer comparer = new();
        private Role[] roles = Array.Empty<Role>();
        private RigEnd end = RigEnd.ReachedEnd;
        private string? endDetail;
        private string runDir = "";
        private DateTime runStart;
        private int port;
        private string? planDetail;
        private string? versionDetail;
        private string? foreignDetail;
        private bool foreignGameSeen;
        private DateTime? lastForeignCheck;
        private string? seedFailure;
        private Plan? planA, planB;
        private PidFile? pids;
        private InstalledBuild installed = null!;
        private ModSet? modSet;
        private BuildInfo buildInfo = null!;
        private string versionLine = "";
        private LaunchProfile profile = null!;

        private string RunTxt => Path.Combine(runDir, "run.txt");
        private string PidsPath => Path.Combine(runDir, "pids");
        private RigTimings T => ctx.Timings.Scaled(ctx.Config.PhaseScale);

        private void Say(string text) => ctx.Out.WriteLine($"[{clock.LocalNow:HH:mm:ss}] {text}");

        public int Run()
        {
            // 1. Inputs.
            var versionPath = Path.Combine(ctx.Config.SteamGame, "Version.txt");
            if (!File.Exists(versionPath))
            {
                Say($"cannot read {versionPath}");
                return ExitCodes.Error;
            }

            versionLine = File.ReadAllLines(versionPath).FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";
            var folder = RunLayout.VersionFolder(versionLine);
            var build = InstalledBuild.Read(layout.ModDir(folder));
            var info = build == null ? null : BuildInfo.Read(layout.BuildDir(build.Sha));
            if (build == null || info == null)
            {
                Say("no build installed: run prepare-build");
                return ExitCodes.Error;
            }

            installed = build;
            buildInfo = info;
            var seedZip = layout.SeedZip(r.Seed);
            if (!File.Exists(seedZip))
            {
                Say($"no seed {r.Seed}: run seed {r.Seed}");
                return ExitCodes.Error;
            }

            SeedInfo seed;
            try
            {
                seed = SeedInfo.FromZip(r.Seed, seedZip);
            }
            catch (InvalidDataException e)
            {
                Say($"seed {r.Seed}: {e.Message}");
                return ExitCodes.Error;
            }

            if (r.SaveSeed != null)
            {
                if (!RunLayout.IsPlainName(r.SaveSeed))
                {
                    Say($"--save-seed needs a plain name, got '{r.SaveSeed}'");
                    return ExitCodes.Error;
                }

                if (!r.Force && File.Exists(layout.SeedZip(r.SaveSeed)))
                {
                    Say($"seed {r.SaveSeed} exists at {layout.SeedZip(r.SaveSeed)}: pass --force to replace it");
                    return ExitCodes.Error;
                }
            }

            // The named mod set, verified against its manifest before anything starts (A146).
            if (r.ModSet != null)
                try
                {
                    modSet = ModSetStore.Load(layout, r.ModSet);
                }
                catch (ModSetException e)
                {
                    Say($"refused: {e.Message}");
                    return ExitCodes.Refused;
                }

            // 2. Guard and lock.
            var windowed = r.ModeA == LaunchMode.Windowed || r.ModeB == LaunchMode.Windowed;
            var planned = PlannedMinutes(r);
            var refusals = Guard.Check(layout, ctx.Config, new GuardRequest(2, windowed, planned, folder), ctx.Processes,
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

            // Two runs at once (design-parallel-rig.md section 9): a passing run saves its seed under the writer lock.
            using var seedLocks = ctx.Config.ConcurrentRuns >= 2 && r.SaveSeed != null ? new SeedLocks(layout) : null;
            if (seedLocks?.Write(r.SaveSeed!) is { } seedRefusal)
            {
                Say(seedRefusal);
                return ExitCodes.Refused;
            }

            Say("guard ok");
            if (modSet != null)
            {
                if (ModSetStore.Install(layout, modSet, folder, ctx.Processes) is { } installText)
                {
                    Say($"refused: {installText}");
                    return ModSetStore.IsRefusal(installText)
                        ? ExitCodes.Refused : ExitCodes.Error;
                }

                Say($"modset {modSet.Name}: {modSet.Mods.Count} mods, hash {modSet.Hash}");
            }

            // 3. Run folder and port.
            runStart = clock.UtcNow;
            runDir = layout.NewRunDir(runStart, Name);
            Say($"run folder {runDir}");
            roles = new[]
            {
                new Role("a", "HarnessA", r.ModeA),
                new Role("b", "HarnessB", r.ModeB),
            };
            profile = LaunchProfile.For(layout, folder, versionLine);

            port = 0;
            for (var p = FirstPort; p <= LastPort; p++)
                if (ctx.PortFree(p))
                {
                    port = p;
                    break;
                }

            var registry = new RegistryGuard(ctx.Prefs, layout.RegistryPendingPath);
            var started = false;
            if (port == 0) Finish(RigEnd.StartFailed, $"no free UDP port from {FirstPort} to {LastPort}");
            else
            {
                (planA, planB) = Plans(runDir, r, seed, port);
                WriteRunFiles(seedZip, planned);
                foreignDetail = Guard.FindForeignGame(layout, ctx.Config, ctx.Processes, PidsPath);
                foreignGameSeen = foreignDetail != null;
                registry.Begin(Path.Combine(runDir, "registry-before.txt"));
                if (registry.RestoredPending != null)
                    File.AppendAllText(RunTxt, $"restoredPending={registry.RestoredPending}\n");
                started = true;
                if (foreignDetail != null) Finish(RigEnd.OwnersGame, foreignDetail);
            }

            try
            {
                if (started)
                {
                    try
                    {
                        if (end == RigEnd.ReachedEnd) StartAndLoop();
                    }
                    finally
                    {
                        Stop();
                    }
                }
            }
            finally
            {
                if (started)
                {
                    foreignGameSeen |= Guard.ForeignGameAlive(layout, ctx.Processes, PidsPath);
                    var outcome = registry.End(foreignGameSeen);
                    File.AppendAllText(RunTxt, $"registry={outcome.Note}\n");
                    foreach (var line in outcome.Changed) File.AppendAllText(RunTxt, $"registryChange={line}\n");
                }

                foreach (var role in roles) role.Process?.Dispose();
            }

            return Conclude();
        }

        private void WriteRunFiles(string seedZip, int planned)
        {
            var lines = new List<string>
            {
                $"scenario={Name}",
                $"seed={r.Seed}",
                $"seedZip={seedZip}",
                $"build={installed.Sha}",
                $"modVersion={installed.ModVersion}",
                $"game={versionLine}",
                $"ticks={r.Ticks.ToString(CultureInfo.InvariantCulture)}",
                $"speed={r.Speed.ToString(CultureInfo.InvariantCulture)}",
                $"launchA={r.ModeA}",
                $"launchB={r.ModeB}",
                $"port={port.ToString(CultureInfo.InvariantCulture)}",
                $"debugMode={r.DebugMode}",
                $"phaseScale={ctx.Config.PhaseScale.ToString("0.###", CultureInfo.InvariantCulture)}",
                $"saveSeed={r.SaveSeed ?? "none"}",
                $"digestA={planA!.DigestPath ?? "off"}",
                $"sampleA={Rig.SampleText(planA)}",
                $"digestB={planB!.DigestPath ?? "off"}",
                $"sampleB={Rig.SampleText(planB)}",
                $"plannedMinutes={planned.ToString(CultureInfo.InvariantCulture)}",
            };
            if (modSet != null) lines.AddRange(modSet.RunLines(r.ModeA, r.ModeB));
            lines.Add($"started={runStart.ToString("O", CultureInfo.InvariantCulture)}");
            File.WriteAllText(RunTxt, string.Join("\n", lines) + "\n", new UTF8Encoding(false));

            var prefsTemplate = Path.Combine(ctx.ExeDir, InstanceTemplate.PrefsTemplateFile);
            foreach (var role in roles)
            {
                var dataDir = RunLayout.InstanceDir(runDir, role.Name);
                var harnessDir = RunLayout.HarnessDir(runDir, role.Name);
                Directory.CreateDirectory(harnessDir);
                InstanceTemplate.Write(dataDir, versionLine, role.Mode, prefsTemplate, modSet, r.ModeA, r.ModeB);
                role.Plan = (role.Name == "a" ? planA : planB)!;
                File.WriteAllText(Path.Combine(harnessDir, "plan.txt"), PlanText.Format(role.Plan),
                    new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(harnessDir, "signals.txt"), "");
                role.DigestTail = role.Plan.DigestPath == null ? null : new LogTail(role.Plan.DigestPath);
                // B connects to A's server: the address is the rig's only knowledge of it (G64).
                role.Spec = new InstanceSpec(role.Name, dataDir, role.Username,
                    role.Name == "b" ? $"127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}" : null,
                    Path.Combine(harnessDir, "plan.txt"), role.Mode,
                    PhaseScale.ArgFor(ctx.Config.PhaseScale) is { } scaleArg ? [scaleArg] : null);
            }

            File.Copy(layout.SeedZip(r.Seed), Path.Combine(RunLayout.InstanceDir(runDir, "a"), InputFile), true);
            pids = new PidFile(PidsPath);
        }

        // 4. The loop.

        private void StartAndLoop()
        {
            var a = roles[0];
            var b = roles[1];
            // A loads the seed and hosts it: the host verb's own limit of 300 s starts at the menu, after the boot, so
            // the wait is the phase limit for the boot plus those 300 s.
            var hostLimit = T.Phase + TimeSpan.FromSeconds(300);
            if (!StartRole(a)) return;
            if (!WaitUntil(() => a.Plays, hostLimit, $"a did not reach playing within {(int)hostLimit.TotalSeconds} s", a))
                return;
            if (!StartRole(b)) return;
            if (!WaitUntil(() => b.Plays, T.Phase, $"b did not reach playing within {(int)T.Phase.TotalSeconds} s", b))
                return;

            while (true)
            {
                ReadRoles();
                var e = CheckEnds(true);
                if (e != null)
                {
                    if (e == RigEnd.ReachedEnd && r.SaveSeed != null) WaitForSaved();
                    return;
                }

                clock.Sleep(T.Loop);
            }
        }

        private bool StartRole(Role role)
        {
            // No instance starts while the owner's game runs, however recent the last look was.
            var foreign = WatchForeignGame(true);
            if (foreign != null)
            {
                Finish(RigEnd.OwnersGame, foreign);
                return false;
            }

            try
            {
                role.Process = GameProcess.Start(ctx.Runner, profile, role.Spec!, pids!, ctx.Config.Priority,
                    ctx.Config.Affinity);
            }
            catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
            {
                Finish(RigEnd.StartFailed, $"could not start {role.Name}: {e.Message}");
                return false;
            }

            role.LastBeat = clock.UtcNow;
            role.ExitSeen = false;
            return true;
        }

        private bool WaitUntil(Func<bool> done, TimeSpan limit, string timeoutDetail, Role role)
        {
            var deadline = clock.UtcNow + limit;
            while (true)
            {
                ReadRoles();
                if (CheckEnds(false) != null) return false;
                if (done()) return true;
                if (clock.UtcNow >= deadline)
                {
                    var window = WindowDetail(role, true);
                    if (window != null) Finish(RigEnd.Window, window);
                    else Finish(RigEnd.StartFailed, timeoutDetail);
                    return false;
                }

                clock.Sleep(T.Loop);
            }
        }

        /// With --save-seed: signals A to save and waits for its saved event, Phase at most. A failure is kept for the
        /// verdict, which turns a pass into error seed.
        private void WaitForSaved()
        {
            var a = roles[0];
            a.Process!.Signal("save");
            Say("save signalled to a");
            var deadline = clock.UtcNow + T.Phase;
            while (!a.Saved)
            {
                clock.Sleep(T.Loop);
                ReadRoles();
                if (CheckEnds(false) != null) return;
                if (a.Saved) break;
                if (clock.UtcNow >= deadline)
                {
                    seedFailure = $"a wrote no saved event within {(int)T.Phase.TotalSeconds} s";
                    return;
                }
            }
        }

        private void Finish(RigEnd reason, string? detail)
        {
            end = reason;
            endDetail = detail;
        }

        private RigEnd Ended(RigEnd reason, string? detail)
        {
            Finish(reason, detail);
            return reason;
        }

        // Reading.

        private void ReadRoles()
        {
            var now = clock.UtcNow;
            foreach (var role in roles)
            {
                if (role.Process == null) continue;
                role.ExitSeen = role.Process.Child.HasExited;
                foreach (var e in role.Process.ReadEvents()) Handle(role, e, now);
                ReadDigest(role);
                foreach (var type in role.Windows.Where(w => now - w.Value.Last > TimeSpan.FromSeconds(5))
                             .Select(w => w.Key).ToList())
                    role.Windows.Remove(type);
            }
        }

        private void ReadDigest(Role role)
        {
            if (role.DigestTail == null) return;
            foreach (var line in role.DigestTail.ReadNew())
                comparer.Add(role.Name, line);
        }

        private void Handle(Role role, HarnessEvent e, DateTime now)
        {
            switch (e.Name)
            {
                case "beat":
                    role.LastBeat = now;
                    // The coverage rule reads the last beat of B (G64).
                    role.Events.Add(e);
                    return;
                case "window":
                {
                    role.Plays = false;
                    var type = e.Get("type") ?? "?";
                    role.Windows[type] = role.Windows.TryGetValue(type, out var seen) ? (seen.First, now) : (now, now);
                    return;
                }
            }

            role.Events.Add(e);
            switch (e.Name)
            {
                case "boot":
                {
                    var version = e.Get("version");
                    if (version != installed.ModVersion && versionDetail == null)
                        versionDetail = $"{role.Name} runs {version}, the installed build is {installed.ModVersion}";
                    break;
                }
                case "step" when e.Get("ok") == "false":
                    planDetail ??= $"{role.Name} step {e.Get("n")} ({e.Get("verb")}): {e.Get(EventLine.TextKey)}";
                    break;
                case "hookerror":
                    planDetail ??= $"{role.Name} tick hook: {e.Get(EventLine.TextKey)}";
                    break;
                case "planerror":
                    planDetail ??= $"{role.Name} plan line {e.Get("line")}: {e.Get(EventLine.TextKey)}";
                    break;
                case "playing":
                    role.Plays = true;
                    role.LastBeat = now;
                    role.Windows.Clear();
                    Say($"{role.Name} playing at tick {e.GetInt("timer") ?? 0}");
                    break;
                case "mark":
                    role.Marks[e.Get("name") ?? ""] = e.GetInt("timer") ?? 0;
                    break;
                case "desynced":
                    role.Desynced = true;
                    break;
                case "saved":
                    role.Saved = true;
                    break;
                case "done":
                    role.Done = true;
                    break;
            }
        }

        // Ends.

        private string? WatchForeignGame(bool now = false)
        {
            if (foreignDetail != null) return foreignDetail;
            var at = clock.UtcNow;
            if (!now && lastForeignCheck != null && at - lastForeignCheck < Guard.OwnerCheckInterval) return null;
            lastForeignCheck = at;
            foreignDetail = Guard.FindForeignGame(layout, ctx.Config, ctx.Processes, PidsPath);
            if (foreignDetail != null) foreignGameSeen = true;
            return foreignDetail;
        }

        private RigEnd? CheckEnds(bool full)
        {
            var now = clock.UtcNow;

            // 0. The owner's game (or another rig's) appeared: stop at once.
            var foreign = WatchForeignGame();
            if (foreign != null) return Ended(RigEnd.OwnersGame, foreign);

            // 1. Finding. The digest comparer and the client's desync event.
            if (comparer.FirstDiff != null || roles.Any(x => x.Desynced)) return Ended(RigEnd.Finding, null);

            // 2. Crash.
            foreach (var role in roles)
                if (role.Process != null && role.ExitSeen)
                    return Ended(RigEnd.Crash,
                        role.Done ? $"{role.Name} quit before the end" : $"{role.Name} exited with code {role.Process.Child.ExitCode}");

            // 3. Version, Plan, Window.
            if (versionDetail != null) return Ended(RigEnd.Version, versionDetail);
            if (planDetail != null) return Ended(RigEnd.Plan, planDetail);
            foreach (var role in roles)
            {
                var window = WindowDetail(role, false);
                if (window != null) return Ended(RigEnd.Window, window);
            }

            if (!full) return null;

            // 4. Hang: a playing instance that wrote no beat for Hang.
            foreach (var role in roles)
                if (role.Plays && now - role.LastBeat >= T.Hang)
                    return Ended(RigEnd.Hang, $"{role.Name}: no beat for {(int)T.Hang.TotalSeconds} s");

            // 5. Slow.
            var budget = T.BudgetFactor * PlannedMinutes(r);
            if (now - runStart > TimeSpan.FromMinutes(budget))
                return Ended(RigEnd.Slow, $"the run took more than {(int)Math.Round(budget)} minutes");

            // 6. Stopped.
            if (File.Exists(layout.BusyPath)) return Ended(RigEnd.Stopped, "BUSY appeared");

            // 7. ReachedEnd.
            if (roles.All(x => x.Marks.ContainsKey("end"))) return Ended(RigEnd.ReachedEnd, null);

            return null;
        }

        private string? WindowDetail(Role role, bool atPhaseLimit)
        {
            if (role.Plays) return null;
            var now = clock.UtcNow;
            // The connecting window stays open behind the window that blocks the join, so it is named last.
            var shown = role.Windows.Where(w => !HarmlessWindows.Contains(w.Key))
                .OrderBy(w => w.Key == "ConnectingWindow" ? 1 : 0).ThenBy(w => w.Value.First)
                .Select(w => (Type: w.Key, Shown: now - w.Value.First)).ToList();
            if (shown.Count == 0 || !(atPhaseLimit || shown.Any(w => w.Shown >= T.Window))) return null;
            var named = shown[0];
            return $"{role.Name}: {named.Type} for {(int)named.Shown.TotalSeconds} s";
        }

        // Stop.

        private void Stop()
        {
            if (end == RigEnd.OwnersGame)
            {
                // A63: the owner's game runs, so the instances go at once, with no end signal and no grace.
                foreach (var role in roles)
                    Kill(role);
                ReadRoles();
                return;
            }

            foreach (var role in roles)
                if (role.Process != null && !role.Process.Child.HasExited)
                    role.Process.Signal("end");

            var graceEnd = clock.UtcNow + T.Grace;
            while (roles.Any(x => x.Process != null && !x.Process.Child.HasExited) && clock.UtcNow < graceEnd)
            {
                ReadRoles();
                // The owner's game may start while the instances quit: they go at once, as in the loop (A63).
                var foreign = WatchForeignGame();
                if (foreign != null)
                {
                    // The run is not a pass any more: A63 ends it inconclusive, whatever the end marks said.
                    if (end is RigEnd.ReachedEnd or RigEnd.Paused or RigEnd.Slow or RigEnd.Stopped)
                        Finish(RigEnd.OwnersGame, foreign);
                    break;
                }

                clock.Sleep(T.Loop);
            }

            foreach (var role in roles)
                Kill(role);
            ReadRoles();
        }

        private void Kill(Role role)
        {
            if (role.Process == null || role.Process.Child.HasExited) return;
            var child = role.Process.Child;
            child.Kill();
            Say($"killed {role.Name} pid {child.Id}");
        }

        // Verdict.

        private int Conclude()
        {
            if (runDir.Length == 0) return ExitCodes.Error;
            foreach (var role in roles) ReadDigest(role);
            // A plan failure written after the end mark (the unfinished-hash hookerror) still decides the run.
            if (end == RigEnd.ReachedEnd && planDetail != null) Finish(RigEnd.Plan, planDetail);
            var instances = roles.Select(x => new InstanceFacts(x.Name, x.Mode, x.Events.ToList())).ToList();
            var facts = new RunFacts(Name, StandaloneDesyncCheck.Report, 0, end, endDetail, 0,
                roles.Select(x => x.Username).ToList(), new List<SyncStatsPoll>(), new List<RunEvent>(), instances,
                new List<string>(), new List<string>(), DigestFactsOrNull());
            Say($"end {end}" + (endDetail != null ? " " + endDetail : ""));

            var result = Verdict.Decide(facts, ctx.Known);
            if (result.Result == "pass" && r.SaveSeed != null)
            {
                var failure = seedFailure ?? WriteSeed();
                if (failure != null)
                {
                    Say($"seed {r.SaveSeed} failed: {failure}");
                    result = result with { Result = "error", Reason = "seed", ExitCode = ExitCodes.Error, Detail = failure };
                }
            }

            IReadOnlyList<string> evidence = Array.Empty<string>();
            if (result.Result != "pass") evidence = Evidence.Collect(runDir);

            var info = new RunInfo(Name, installed.Sha, buildInfo.Sha, versionLine, r.ModeA, r.ModeB,
                (clock.UtcNow - runStart).TotalSeconds, evidence, DebugMode: r.DebugMode, ModSet: modSet);
            var json = VerdictJson.Write(result, facts, info);
            File.WriteAllText(Path.Combine(runDir, "verdict.json"), json, new UTF8Encoding(false));
            var evidenceDir = Path.Combine(runDir, Evidence.FolderName);
            if (Directory.Exists(evidenceDir))
                File.WriteAllText(Path.Combine(evidenceDir, "verdict.json"), json, new UTF8Encoding(false));

            var reason = result.Reason.Length > 0 ? " " + result.Reason : "";
            Say($"verdict {result.Result}{reason} (exit {result.ExitCode})");
            return result.ExitCode;
        }

        private DigestFacts? DigestFactsOrNull()
        {
            if (planA == null || planB == null) return null;
            var onA = planA.DigestPath != null;
            var onB = planB.DigestPath != null;
            if (!onA && !onB) return null;
            return new DigestFacts(onA, onB, planA.Sample, planB.Sample, comparer.Summary());
        }

        /// A's save holds no harness/colonies.txt, which the game does not write. An input seed that lists its colonies
        /// hands the list on, so the new seed reads as the same colonies.
        private static void CopyColonies(string inputZip, string outputZip)
        {
            byte[] bytes;
            using (var input = ZipFile.OpenRead(inputZip))
            {
                var entry = input.GetEntry(SavedExport.ColoniesEntry);
                if (entry == null) return;
                using var stream = entry.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                bytes = memory.ToArray();
            }

            using var output = ZipFile.Open(outputZip, ZipArchiveMode.Update);
            output.GetEntry(SavedExport.ColoniesEntry)?.Delete();
            using var target = output.CreateEntry(SavedExport.ColoniesEntry).Open();
            target.Write(bytes, 0, bytes.Length);
        }

        /// A failure after the zip was placed leaves no seed: the zip and its seed.txt go, a replaced seed's too.
        private void RemoveSeed(string name)
        {
            foreach (var path in new[] { layout.SeedZip(name), layout.SeedText(name) })
                try
                {
                    File.Delete(path);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
        }

        /// The seed of a passing --save-seed run: a/out.zip becomes seeds/<name>/seed.zip. Null when written, else the
        /// failure.
        private string? WriteSeed()
        {
            var name = r.SaveSeed!;
            var source = Path.Combine(RunLayout.InstanceDir(runDir, "a"), OutputFile);
            if (!File.Exists(source)) return $"a's saved zip is missing: {source}";
            var target = layout.SeedZip(name);
            var placed = false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                // The input seed can be the target itself (--force), so the colonies come from the run's own copy.
                File.Copy(source, target, true);
                placed = true;
                CopyColonies(Path.Combine(RunLayout.InstanceDir(runDir, "a"), InputFile), target);
                var info = SeedInfo.FromZip(name, target);
                File.WriteAllText(layout.SeedText(name),
                    SeedCommand.ExportedSeedText(name, r.Seed, buildInfo, versionLine, info,
                        Path.GetFileName(runDir), clock.UtcNow), new UTF8Encoding(false));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException
                or InvalidOperationException)
            {
                if (placed) RemoveSeed(name);
                return e.Message;
            }

            Say($"seed {name} written: {target}");
            return null;
        }
    }
}

using System.ComponentModel;
using System.Globalization;
using System.Text;
using Multiplayer.Common;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// The replay-twice scenario (spec 3.3, 3.4, G34, deviation 22): two instances replay the same seed with no server
/// and the rig compares the text each one writes at the end of its replay.
public static class ReplayTwice
{
    public const string Name = "replay-twice";
    private const string OutputFile = "r1.txt";
    private const string TpsPrefix = "TPS:";
    private const string TimingPrefix = "MpTiming";
    private static readonly string[] WallClockPrefixes = { TpsPrefix, TimingPrefix };

    /// G34: the first replay runs the requested ticks and writes r1.txt; the second never ends.
    public static IReadOnlyList<string> ExtraArgs(string dataDir, int ticks) => new[]
    {
        $"-replay=r1.txt:seed:{ticks.ToString(CultureInfo.InvariantCulture)}:60;r2.txt:seed:2000000000:60",
        $"-replaydata={Path.Combine(dataDir, "replay")}",
    };

    /// The client creates r1.txt before it writes the text, so a file is complete only when it holds the Ticks done,
    /// Timer and World lines and ends with a line feed.
    public static bool IsComplete(string text) =>
        text.EndsWith('\n') && HasLine(text, "Ticks done: ") && HasLine(text, "Timer: ") && HasLine(text, "World: ");

    private static bool HasLine(string text, string prefix) =>
        text.Split('\n').Any(l => l.StartsWith(prefix, StringComparison.Ordinal));

    /// Null when the texts are equal apart from the lines that start with "TPS:" or "MpTiming"; else the first difference.
    public static string? Compare(string a, string b)
    {
        var left = Lines(a);
        var right = Lines(b);
        var count = Math.Max(left.Count, right.Count);
        for (var i = 0; i < count; i++)
        {
            var l = i < left.Count ? left[i] : null;
            var r = i < right.Count ? right[i] : null;
            if (l == r) continue;
            return $"line {i + 1}: {l ?? "<missing>"} | {r ?? "<missing>"}";
        }

        return null;
    }

    private static List<string> Lines(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        // The TPS and MpTiming lines carry wall-clock values that differ from run to run; their place in the file
        // still counts, so each is blanked to its prefix and kept.
        return lines.Select(l =>
        {
            foreach (var prefix in WallClockPrefixes)
                if (l.StartsWith(prefix, StringComparison.Ordinal))
                    return prefix;
            return l;
        }).ToList();
    }

    private sealed class Role(string name, string username, LaunchMode mode)
    {
        public string Name { get; } = name;
        public string Username { get; } = username;
        public LaunchMode Mode { get; } = mode;
        public InstanceSpec? Spec { get; set; }
        public GameProcess? Process { get; set; }
        public string OutputPath => Path.Combine(Spec!.DataDir, "replay", OutputFile);
        public long LastLength { get; set; } = -1;
        public string? Taken { get; set; }
        public bool Failed { get; set; }
        public bool Complete { get; set; }
        public List<HarnessEvent> Events { get; } = new();
    }

    public static int Run(RigContext ctx, RunRequest request)
    {
        var layout = ctx.Layout;
        var clock = ctx.Clock;
        void Say(string text) => ctx.Out.WriteLine($"[{clock.LocalNow:HH:mm:ss}] {text}");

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

        var seedZip = layout.SeedZip(request.Seed);
        if (!File.Exists(seedZip))
        {
            Say($"no seed {request.Seed}: run seed {request.Seed}");
            return ExitCodes.Error;
        }

        var windowed = request.ModeA == LaunchMode.Windowed || request.ModeB == LaunchMode.Windowed;
        var planned = Guard.PlannedMinutes(request.Ticks);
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

        Say("guard ok");
        var start = clock.UtcNow;
        var runDir = layout.NewRunDir(start, request.Scenario);
        Say($"run folder {runDir}");
        var roles = new[]
        {
            new Role("a", "HarnessA", request.ModeA),
            new Role("b", "HarnessB", request.ModeB),
        };

        var runTxt = Path.Combine(runDir, "run.txt");
        File.WriteAllText(runTxt, string.Join("\n", new[]
        {
            $"scenario={request.Scenario}",
            $"seed={request.Seed}",
            $"seedZip={seedZip}",
            $"build={installed.Sha}",
            $"modVersion={installed.ModVersion}",
            $"game={versionLine}",
            $"ticks={request.Ticks.ToString(CultureInfo.InvariantCulture)}",
            $"launchA={request.ModeA}",
            $"launchB={request.ModeB}",
            $"started={start.ToString("O", CultureInfo.InvariantCulture)}",
        }) + "\n", new UTF8Encoding(false));

        var prefsTemplate = Path.Combine(ctx.ExeDir, InstanceTemplate.PrefsTemplateFile);
        foreach (var role in roles)
        {
            var dataDir = RunLayout.InstanceDir(runDir, role.Name);
            var harnessDir = RunLayout.HarnessDir(runDir, role.Name);
            Directory.CreateDirectory(harnessDir);
            Directory.CreateDirectory(Path.Combine(dataDir, "replay"));
            Directory.CreateDirectory(Path.Combine(dataDir, "MpReplays"));
            InstanceTemplate.Write(dataDir, versionLine, role.Mode, prefsTemplate);
            File.Copy(seedZip, Path.Combine(dataDir, "MpReplays", "seed.zip"), true);
            var plan = new Plan(role.Name, Path.Combine(harnessDir, "events.log"), Array.Empty<PlanStep>());
            File.WriteAllText(Path.Combine(harnessDir, "plan.txt"), PlanText.Format(plan), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(harnessDir, "signals.txt"), "");
            role.Spec = new InstanceSpec(role.Name, dataDir, role.Username, null,
                Path.Combine(harnessDir, "plan.txt"), role.Mode, ExtraArgs(dataDir, request.Ticks));
        }

        var profile = LaunchProfile.For(layout, folder, versionLine);
        var pids = new PidFile(Path.Combine(runDir, "pids"));
        var registry = new RegistryGuard(ctx.Prefs, layout.RegistryPendingPath);
        var foreignDetail = Guard.FindForeignGame(layout, ctx.Config, ctx.Processes, Path.Combine(runDir, "pids"));
        var foreignGameSeen = foreignDetail != null;
        registry.Begin(Path.Combine(runDir, "registry-before.txt"));

        string? startFailure = null;
        try
        {
            try
            {
                if (foreignDetail == null)
                    foreach (var role in roles)
                        role.Process = GameProcess.Start(ctx.Runner, profile, role.Spec!, pids, ctx.Config.Priority,
                            ctx.Config.Affinity);
            }
            catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
            {
                startFailure = $"could not start the instances: {e.Message}";
            }

            if (startFailure == null && foreignDetail == null)
            {
                var limit = TimeSpan.FromMinutes(ctx.Timings.BudgetFactor * planned);
                var lastCheck = clock.UtcNow;
                while (true)
                {
                    // A63: the owner's game appeared; the instances go at once.
                    if (clock.UtcNow - lastCheck >= Guard.OwnerCheckInterval)
                    {
                        lastCheck = clock.UtcNow;
                        foreignDetail = Guard.FindForeignGame(layout, ctx.Config, ctx.Processes,
                            Path.Combine(runDir, "pids"));
                        if (foreignDetail != null) break;
                    }

                    foreach (var role in roles) Check(role);
                    if (roles.All(r => r.Taken != null || r.Failed)) break;
                    if (clock.UtcNow - start >= limit)
                    {
                        var message = $"the limit of {(int)limit.TotalMinutes} minutes passed";
                        Say(message);
                        File.AppendAllText(runTxt, $"limit={message}\n");
                        break;
                    }

                    clock.Sleep(ctx.Timings.Loop);
                }
            }
        }
        finally
        {
            // The hard exit of G35: the second, endless replay entry keeps the mod from quitting orderly.
            foreach (var role in roles)
                if (role.Process != null && !role.Process.Child.HasExited)
                {
                    var child = role.Process.Child;
                    child.Kill();
                    Say($"killed {role.Name} pid {child.Id}");
                }

            foreach (var role in roles)
                if (role.Process != null)
                    foreach (var e in role.Process.ReadEvents())
                        role.Events.Add(e);

            foreignGameSeen |= foreignDetail != null
                || Guard.ForeignGameAlive(layout, ctx.Processes, Path.Combine(runDir, "pids"));
            var outcome = registry.End(foreignGameSeen);
            File.AppendAllText(runTxt, $"registry={outcome.Note}\n");
            foreach (var line in outcome.Changed) File.AppendAllText(runTxt, $"registryChange={line}\n");
            foreach (var role in roles) role.Process?.Dispose();
        }

        return Conclude(ctx, request, roles, startFailure, foreignDetail, installed, buildInfo, versionLine, runDir,
            start);
    }

    /// One non-blocking look at a role: its events, its exit and its output file.
    private static void Check(Role role)
    {
        if (role.Taken != null || role.Failed || role.Process == null) return;
        var exited = role.Process.Child.HasExited;
        foreach (var e in role.Process.ReadEvents()) role.Events.Add(e);

        var text = ReadOutput(role.OutputPath);
        if (text != null)
        {
            var length = text.Length;
            role.Complete = IsComplete(text);
            // Two checks that read the same length, the second at least Loop after the first, and a whole text. An
            // instance that has exited writes no more.
            if (role.Complete && (length == role.LastLength || exited))
            {
                role.Taken = text;
                return;
            }

            role.LastLength = length;
        }

        // An instance that is gone with no complete file will not write one.
        if (exited) role.Failed = true;
    }

    private static string? ReadOutput(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static int Conclude(RigContext ctx, RunRequest request, Role[] roles, string? startFailure,
        string? foreignDetail, InstalledBuild installed, BuildInfo buildInfo, string versionLine, string runDir, DateTime start)
    {
        var instances = roles.Select(r => new InstanceFacts(r.Name, r.Mode, r.Events.ToList())).ToList();
        var facts = new RunFacts(request.Scenario, request.Mode, 0, RigEnd.ReachedEnd, null, 0, new List<string>(),
            new List<SyncStatsPoll>(), new List<RunEvent>(), instances, new List<string>(), new List<string>());
        var errors = ErrorRule.Check(instances, facts.ServerErrors, ctx.Known);
        var seconds = (ctx.Clock.UtcNow - start).TotalSeconds;

        VerdictResult result;
        var missing = roles.Where(r => r.Taken == null)
            .Select(r => $"{r.Name}: {OutputFile} is {(r.Complete || r.LastLength >= 0 ? "incomplete" : "missing")}")
            .ToList();
        if (foreignDetail != null)
            result = new VerdictResult("inconclusive", "owners-game", ExitCodes.Inconclusive, foreignDetail,
                Array.Empty<string>(), Array.Empty<string>(), errors, -1);
        else if (startFailure != null)
            result = new VerdictResult("error", "start", ExitCodes.Error, startFailure, Array.Empty<string>(),
                Array.Empty<string>(), errors, -1);
        else if (missing.Count > 0)
            result = new VerdictResult("error", "replay-missing", ExitCodes.Error, string.Join("; ", missing),
                Array.Empty<string>(), Array.Empty<string>(), errors, -1);
        else
        {
            var diff = Compare(roles[0].Taken!, roles[1].Taken!);
            if (diff != null)
                result = new VerdictResult("desync", "replay-diff", ExitCodes.Desync, null, new[] { diff },
                    Array.Empty<string>(), errors, -1);
            else if (errors.Reasons.Count > 0 || errors.LogLimit)
            {
                var reasons = new List<string>(errors.Reasons);
                if (errors.LogLimit) reasons.Add("loglimit");
                result = new VerdictResult("inconclusive", string.Join(",", reasons), ExitCodes.Inconclusive,
                    null, Array.Empty<string>(), Array.Empty<string>(), errors, -1);
            }
            else
                result = new VerdictResult("pass", "", ExitCodes.Pass, null, Array.Empty<string>(),
                    Array.Empty<string>(), errors, -1);
        }

        IReadOnlyList<string> evidence = Array.Empty<string>();
        if (result.Result != "pass")
        {
            var copied = Evidence.Collect(runDir).ToList();
            foreach (var role in roles)
            {
                var source = role.OutputPath;
                if (!File.Exists(source)) continue;
                var destination = Path.Combine(runDir, Evidence.FolderName, role.Name, OutputFile);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.WriteAllText(destination, ReadOutput(source) ?? "", new UTF8Encoding(false));
                copied.Add($"{role.Name}/{OutputFile}");
            }

            evidence = copied;
        }

        var info = new RunInfo(request.Scenario, installed.Sha, buildInfo.Sha, versionLine, request.ModeA,
            request.ModeB, seconds, evidence);
        var json = VerdictJson.Write(result, facts, info);
        File.WriteAllText(Path.Combine(runDir, "verdict.json"), json, new UTF8Encoding(false));
        var evidenceDir = Path.Combine(runDir, Evidence.FolderName);
        if (Directory.Exists(evidenceDir))
            File.WriteAllText(Path.Combine(evidenceDir, "verdict.json"), json, new UTF8Encoding(false));

        var reason = result.Reason.Length > 0 ? " " + result.Reason : "";
        ctx.Out.WriteLine($"[{ctx.Clock.LocalNow:HH:mm:ss}] verdict {result.Result}{reason} (exit {result.ExitCode})");
        return result.ExitCode;
    }
}

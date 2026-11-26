using System.IO.Compression;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests;

/// The rig's world on fakes (Task 13a): a temp harness root, a fake server and fake game instances, all driven from
/// the fake clock's sleep. No thread, no real time.
public sealed class RigFixture : IDisposable
{
    public const string Version = "0.11.5+abc1234";
    public const string DefaultBlock =
        "syncstats monitor mode=Report reference=none lastReferenceTick=-1 changes=0\nsyncstats end players=0 segments=0";

    private static readonly string[] Roles = { "a", "b" };

    private readonly string temp;
    private readonly List<(Func<bool> Condition, Action Action, bool[] Fired)> whens = new();
    private readonly List<(TimeSpan Period, Func<bool> Condition, Action Action, DateTime?[] Due)> eaches = new();
    private readonly List<Action> oneShots = new();
    private readonly Dictionary<string, FakeChild> games = new();
    private readonly Dictionary<string, string> planPaths = new();
    private readonly Dictionary<string, int> starts = new();
    private readonly Dictionary<string, bool> played = new();
    private readonly Dictionary<string, int> signalsSeen = new();
    private readonly Dictionary<string, bool> exitSeen = new();
    private readonly Dictionary<string, int> playsTimer = new();
    private readonly Dictionary<string, Action> startHooks = new();
    private bool loadedPending;
    private RigContext baseContext;

    public RigFixture()
    {
        temp = Path.Combine(Path.GetTempPath(), "mp-rig-" + Guid.NewGuid().ToString("N"));
        Root = Path.Combine(temp, "root");
        SteamGame = Path.Combine(temp, "steam");
        ExeDir = Path.Combine(temp, "exe");
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(SteamGame);
        Directory.CreateDirectory(ExeDir);

        const string versionText = "1.6.4871 rev590\n";
        File.WriteAllText(Path.Combine(SteamGame, "Version.txt"), versionText);
        var copy = Path.Combine(Root, "game", "1.6.4871");
        Directory.CreateDirectory(Path.Combine(copy, "Mods", "Multiplayer"));
        File.WriteAllText(Path.Combine(copy, "Version.txt"), versionText);
        File.WriteAllText(Path.Combine(copy, "Mods", "Multiplayer", "harness-build.txt"),
            $"sha=abc1234\nmodVersion={Version}\n");

        File.WriteAllText(Path.Combine(Root, "harness.toml"), $"steamGame = '{SteamGame}'\n");
        var build = Path.Combine(Root, "builds", "abc1234");
        Directory.CreateDirectory(Path.Combine(build, "server"));
        File.WriteAllText(Path.Combine(build, "build.txt"), $"sha=abc1234\nshort=abc1234\nmodVersion={Version}\n");
        File.WriteAllBytes(Path.Combine(build, "server", "Server.exe"), Array.Empty<byte>());
        WriteSeedZip(Path.Combine(Root, "seeds", "plain", "seed.zip"), false, 0, new[] { 0 });

        foreach (var name in new[] { "Prefs.windowed.xml", "known-errors.txt" })
            File.Copy(FindToolFile(name), Path.Combine(ExeDir, name));

        Layout = new RunLayout(Root);
        Clock = new FakeClock();
        Runner = new FakeProcessRunner(Decide);
        Table = new FakeProcessTable();
        Prefs = new FakeUnityPrefsStore();
        Prefs.Values["Screenmanager Resolution Width_h182942802"] = 3440;
        Prefs.Values["Screenmanager Fullscreen mode_h3630240806"] = 1;
        Out = new StringWriter();
        Block = DefaultBlock;
        baseContext = new RigContext(Layout, HarnessConfig.Load(Layout.ConfigPath)!, Runner, Table, Prefs,
            KnownErrors.Load(Path.Combine(ExeDir, "known-errors.txt")), Out, RigTimings.Default, Clock, _ => true,
            ExeDir);
        Clock.OnSleep = OnSleep;
    }

    /// Adds lines to harness.toml and makes the rig read it again.
    public void AddConfig(string toml)
    {
        File.AppendAllText(Path.Combine(Root, "harness.toml"), toml);
        baseContext = baseContext with { Config = HarnessConfig.Load(Layout.ConfigPath)! };
    }

    public string Root { get; }
    public string SteamGame { get; }
    public string ExeDir { get; }
    public RunLayout Layout { get; }
    public FakeClock Clock { get; }
    public FakeProcessRunner Runner { get; }
    public FakeProcessTable Table { get; }
    public FakeUnityPrefsStore Prefs { get; }
    public StringWriter Out { get; }
    /// The limits the rig runs with; a test sets it before Run.
    public RigTimings Timings { get; set; } = RigTimings.Default;
    /// The process figures the rig samples; null (the default) means the rig takes no samples.
    public IProcessStats? Stats { get; set; }
    /// The free bytes the rig reads for the drive of a run folder; null (the default) means it reads none.
    public Func<string, long>? FreeBytes { get; set; }
    /// Whether the run counts as one that needs the owner window: maxMinutes 1 and a window all day.
    public bool LongRun { get; set; }
    public RigContext Context => baseContext with
    {
        Timings = Timings, Stats = Stats, FreeBytes = FreeBytes,
        Config = LongRun
            ? baseContext.Config with { MaxMinutes = 1, OwnerWindow = OwnerWindow.Parse("00:00-23:59") }
            : baseContext.Config
    };
    public Rig? LastRig { get; private set; }
    /// A hook that edits the scenario plan the rig built, so a test can give it actions the scenarios do not.
    public Func<ScenarioPlan, ScenarioPlan>? EditPlan { get; set; }
    public List<string> Journal { get; } = new();

    public FakeChild? Server { get; private set; }
    public int ServerClock { get; set; }
    public string Block { get; set; }
    public int LoadedTick { get; set; }
    public int ServerStarts { get; private set; }

    /// Every status answer: the index of the stdin line it answered and the clock it gave.
    public List<(int StdinIndex, int Clock)> StatusAnswers { get; } = new();

    public string RunDir => Directory.GetDirectories(Path.Combine(Root, "runs")).Single();

    public FakeChild? Game(string role) => games.GetValueOrDefault(role);
    public int Starts(string role) => starts.GetValueOrDefault(role);

    public bool BothPlay => Roles.All(r => played.GetValueOrDefault(r) && games.ContainsKey(r));

    public IReadOnlyList<string> Signals(string role)
    {
        if (!planPaths.TryGetValue(role, out var plan)) return Array.Empty<string>();
        var path = Path.Combine(Path.GetDirectoryName(plan)!, "signals.txt");
        return File.Exists(path) ? File.ReadAllLines(path).Where(l => l.Length > 0).ToList() : Array.Empty<string>();
    }

    /// Appends one event, stamped with the fake time, to the events path of the role's latest process's plan.
    public void Write(string role, string text)
    {
        var plan = planPaths[role];
        string? events = null;
        foreach (var line in File.ReadAllLines(plan))
            if (line.StartsWith("events = ", StringComparison.Ordinal))
                events = line.Substring("events = ".Length).Trim();
        File.AppendAllText(events!, Clock.UtcNow.ToString(EventLine.TimeFormat) + " " + text + "\n");
        var name = text.Split(' ')[0];
        if (name == "playing") WriteDefaultDigestLine(role);
        if (name == "playing") played[role] = true;
        Journal.Add($"wrote {role} {name}");
    }

    /// While true (the default), the fixture writes one fixed digest line to a role's digest file at the role's first
    /// playing event, so the S0 rig tests, which write no digest line, keep their results once digests are on. A test
    /// that writes its own digest lines sets it to false.
    public bool DefaultDigestLine { get; set; } = true;

    public const string FixedDigestLine = "t=1 w=1:1 m0=1:1 ids=1:1";

    /// The path in the `digest = ` header of the role's latest plan, or null.
    public string? DigestPath(string role)
    {
        foreach (var line in File.ReadAllLines(planPaths[role]))
            if (line.StartsWith("digest = ", StringComparison.Ordinal))
                return line.Substring("digest = ".Length).Trim();
        return null;
    }

    /// Appends one digest line to the digest file of the role's latest plan.
    public void WriteDigest(string role, string line)
    {
        var path = DigestPath(role) ?? throw new InvalidOperationException($"{role}'s plan has no digest header");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.AppendAllText(path, line + "\n");
        Journal.Add($"wrote {role} digest");
    }

    private void WriteDefaultDigestLine(string role)
    {
        if (!DefaultDigestLine) return;
        var path = DigestPath(role);
        if (path == null || File.Exists(path) && new FileInfo(path).Length > 0) return;
        WriteDigest(role, FixedDigestLine);
    }

    public void When(Func<bool> condition, Action action) => whens.Add((condition, action, new[] { false }));

    public void Each(TimeSpan period, Func<bool> condition, Action action) =>
        eaches.Add((period, condition, action, new DateTime?[1]));

    /// A hook that runs when the role's process starts.
    public void OnStart(string role, Action action) => startHooks[role] = action;

    public void Plays(string role, int timer = 0) => playsTimer[role] = timer;

    /// Runs the action on the next sleep, before the rules of that sleep.
    public void Next(Action action) => oneShots.Add(action);

    /// harness.toml with concurrentRuns = 2 and the extra lines; the rig runs with it from now on.
    public void Concurrent(string extra = "")
    {
        File.WriteAllText(Path.Combine(Root, "harness.toml"),
            $"steamGame = '{SteamGame}'\nconcurrentRuns = 2\n{extra}");
        baseContext = baseContext with { Config = HarnessConfig.Load(Layout.ConfigPath)! };
    }

    /// Takes a batch slot as another run would (the first free one: slot 1 before the rig runs).
    public SlotHold HoldBatchSlot() =>
        RunSlots.TryTake(Layout, SlotKind.Batch, 2, out var refusal) ?? throw new InvalidOperationException(refusal);

    public void QuitsOnEnd(string role) =>
        When(() => Signals(role).Contains("end") && games.ContainsKey(role) && !games[role].HasExited, () =>
        {
            Write(role, "errors");
            Write(role, "done");
            games[role].Exit(0);
        });

    public int Run(RunRequest? request = null)
    {
        LastRig = new Rig(Context) { EditPlan = EditPlan };
        return LastRig.Run(request ?? new RunRequest("pair-run", "plain", 18000, 3, StandaloneDesyncCheck.Report,
            LaunchMode.Batch, LaunchMode.Batch, false));
    }

    private FakeChild Decide(string exe, IReadOnlyList<string> args)
    {
        var child = new FakeChild(exe);
        if (exe.EndsWith("Server.exe", StringComparison.Ordinal))
        {
            Server = child;
            ServerStarts++;
            loadedPending = true;
            Journal.Add("start server");
            child.OnStdin = line => OnServerStdin(child, line);
            return child;
        }

        var role = args.Contains("-username=HarnessA") ? "a" : "b";
        games[role] = child;
        child.OnKill = () => Journal.Add($"kill {role}");
        starts[role] = starts.GetValueOrDefault(role) + 1;
        played[role] = false;
        exitSeen[role] = false;
        signalsSeen[role] = 0;
        planPaths[role] = args.First(a => a.StartsWith("-mpharness=", StringComparison.Ordinal))
            .Substring("-mpharness=".Length);
        Journal.Add($"start {role}");
        if (starts[role] == 1 && playsTimer.TryGetValue(role, out var timer))
        {
            Write(role, $"boot version={Version} mode=batch");
            oneShots.Add(() => Write(role, $"playing timer={timer}"));
        }

        if (startHooks.TryGetValue(role, out var hook)) hook();
        return child;
    }

    private IEnumerable<string> OnServerStdin(FakeChild child, string line)
    {
        Journal.Add("stdin " + line);
        switch (line)
        {
            case "status":
                StatusAnswers.Add((child.Stdin.Count - 1, ServerClock));
                return new[] { $"Ticks: game={ServerClock}, net=1, work=0" };
            case "syncstats":
                return Block.Split('\n');
            case "stop":
                child.Exit(0);
                return Array.Empty<string>();
            default:
                return Array.Empty<string>();
        }
    }

    private void OnSleep()
    {
        if (loadedPending && Server != null)
        {
            loadedPending = false;
            Server.Emit($"Loaded state from Saved/ directory (1 maps) at tick {LoadedTick}", false);
        }

        foreach (var role in Roles)
        {
            if (!planPaths.ContainsKey(role)) continue;
            var lines = Signals(role);
            for (var i = signalsSeen[role]; i < lines.Count; i++) Journal.Add($"signal {role} {lines[i]}");
            signalsSeen[role] = lines.Count;
        }

        var shots = oneShots.ToList();
        oneShots.Clear();
        foreach (var shot in shots) shot();

        foreach (var rule in whens.ToList())
        {
            if (rule.Fired[0] || !rule.Condition()) continue;
            rule.Fired[0] = true;
            rule.Action();
        }

        foreach (var rule in eaches.ToList())
        {
            if (!rule.Condition()) continue;
            if (rule.Due[0] != null && Clock.UtcNow < rule.Due[0]) continue;
            rule.Due[0] = Clock.UtcNow + rule.Period;
            rule.Action();
        }

        foreach (var role in Roles)
            if (games.TryGetValue(role, out var game) && game.HasExited && !exitSeen[role])
            {
                exitSeen[role] = true;
                Journal.Add($"exit {role}");
            }
    }

    /// Writes seeds/<name>/seed.zip with the given multifaction flag, host faction and map ids (async time follows
    /// the multifaction flag).
    public void WriteSeed(string name, bool multifaction, int hostFaction, params int[] maps) =>
        WriteSeedZip(Path.Combine(Root, "seeds", name, "seed.zip"), multifaction, hostFaction, maps);

    /// Writes seeds/<name>/seed.zip for one map whose run starts at the given timer (SeedInfo.StartTimer).
    public void WriteSeedStartingAt(string name, int startTimer)
    {
        var path = Path.Combine(Root, "seeds", name, "seed.zip");
        File.Delete(path);
        WriteSeedZip(path, false, 0, new[] { 0 }, startTimer);
    }

    private static void WriteSeedZip(string path, bool multifaction, int hostFaction, int[] maps, int startTimer = 0)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var info = ReplayInfo.Write(new ReplayInfo
        {
            name = "Harness", playerFaction = hostFaction, multifaction = multifaction, asyncTime = multifaction,
            sections = [new ReplaySection(0, startTimer)]
        });
        var entries = new List<(string, byte[])> { ("info", info), ("world/000_save", new byte[] { 1 }) };
        entries.AddRange(maps.Select(m => ($"maps/000_{m}_save", new byte[] { 1 })));
        foreach (var (entry, bytes) in entries)
        {
            using var s = zip.CreateEntry(entry).Open();
            s.Write(bytes, 0, bytes.Length);
        }
    }

    private static string FindToolFile(string name)
    {
        var beside = Path.Combine(AppContext.BaseDirectory, name);
        if (File.Exists(beside)) return beside;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "tools", "harness", name);
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException(name);
    }

    public void Dispose()
    {
        try { Directory.Delete(temp, true); }
        catch (IOException) { }
    }
}

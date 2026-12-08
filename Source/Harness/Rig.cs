using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Multiplayer.Common;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// G33. Every limit of the rig, measured on the rig's clock.
public sealed record RigTimings(TimeSpan Phase, TimeSpan Poll, TimeSpan Hang, TimeSpan Paused, TimeSpan Window,
    TimeSpan Grace, TimeSpan Loop, double BudgetFactor)
{
    public static RigTimings Default { get; } = new(TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(20),
        TimeSpan.FromMilliseconds(250), 3.0);

    /// The limits with the two phase limits multiplied by harness.toml's phaseScale: Phase (a role reaches playing) and
    /// Window (a window that stands), and the budget factor of the Slow limit (rig round 8: dlc-mono3 on the scale 5 rig, B joined 9.5
    /// minutes late and the run was ended `slow` at 63 minutes). Hang and Paused follow the beats, which a slower machine does not
    /// stretch, so they keep their size. A scale of 1 gives the same limits.
    public RigTimings Scaled(double factor) => factor == 1.0
        ? this
        : this with
        {
            Phase = TimeSpan.FromTicks((long)Math.Round(Phase.Ticks * factor)),
            Window = TimeSpan.FromTicks((long)Math.Round(Window.Ticks * factor)),
            BudgetFactor = BudgetFactor * factor
        };
}

/// Self: the harness process, for the slot record and the registry session (null: this process).
public sealed record RigContext(RunLayout Layout, HarnessConfig Config, IProcessRunner Runner,
    IProcessTable Processes, IUnityPrefsStore Prefs, KnownErrors Known, TextWriter Out, RigTimings Timings,
    IClock Clock, Func<int, bool> PortFree, string ExeDir, IProcessStats? Stats = null,
    Func<string, long>? FreeBytes = null, RunIdentity? Self = null);

/// Build: the sha the run must find installed (--build); Exclusive: the run takes the exclusive slot (--exclusive).
/// Create: the creation options of second-colony (--scenario, --ideo, --structure, --cancel-first).
/// ServerAutosaveMinutes: the server's [history] autosaveMinutes (--server-autosave, item 8a); 0 writes no such key.
/// CultureB: the culture instance B starts under (--culture-b, game argument -mpculture); null leaves the game as it is.
/// DesyncTable: whether the server knows the [desync] table (--desync-table; auto scans the build's server folder).
public sealed record RunRequest(string Scenario, string Seed, int Ticks, int Speed, StandaloneDesyncCheck Mode,
    LaunchMode ModeA, LaunchMode ModeB, bool Password, int Sample = 600, bool Digest = true,
    string OutSeed = "two-colony", int Checkpoints = 0, string? DevMode = null, bool DebugMode = false,
    SoloOptions? Solo = null, string? Build = null, bool Exclusive = false, string? ModSet = null,
    CreateFactionArgs? Create = null, int ServerAutosaveMinutes = 0, string? CultureB = null,
    DesyncTableChoice DesyncTable = DesyncTableChoice.Auto);

/// The rig (spec 3.3, steps 1 to 6, and 3.7): one server and two instances for a scenario, then the verdict.
/// It never blocks: every wait is a loop of non-blocking reads and Clock.Sleep(Loop).
public sealed class Rig(RigContext ctx)
{
    private const string ServerName = "server";
    private const string LoadedPrefix = "Loaded state from Saved/ directory";
    private const string DiffersPrefix = "Standalone desync check: ";
    private const string DiffersMarker = " differs from reference ";
    private const string ReportedPrefix = "Desync reported by ";
    private const string JoinPointPrefix = "Join point started at tick ";
    private const string JoinPointDonePrefix = "Join point completed at tick ";
    private const string TicksPrefix = "Ticks: game=";
    private const string CommandLogPrefix = "Saved the command log";
    private const string TooFarPrefix = "Simulation paused because some players are too far behind: ";

    private static readonly Regex LoadedTickText = new(@"^Loaded state from Saved/ directory \(\d+ maps\) at tick (\d+)",
        RegexOptions.CultureInvariant);

    private static readonly Regex TicksText = new(@"^Ticks: game=(\d+)", RegexOptions.CultureInvariant);

    private static readonly HashSet<string> HarmlessWindows = new() { "Dialog_MessageBox" };

    /// Per-role state.
    private sealed class RoleState(string role, string username, LaunchMode mode)
    {
        public string Role { get; } = role;
        public string Username { get; } = username;
        public LaunchMode Mode { get; } = mode;
        public InstanceSpec? Spec { get; set; }
        public GameProcess? Process { get; set; }
        public bool Plays { get; set; }

        /// The RunEvent kind the next playing event adds; null when it adds none.
        public string? NextPlayingKind { get; set; } = "join";

        public DateTime LastBeat { get; set; }
        public DateTime PlayStart { get; set; }

        /// The timer of the role's latest playing event.
        public int PlayTimer { get; set; }
        public bool Done { get; set; }

        /// Whether the process had exited when ReadRoles last started, before its events were read. Every end
        /// decision uses this, so a role that quits after the read is seen with its events on the next pass.
        public bool ExitSeen { get; set; }

        public Dictionary<string, int> Marks { get; } = new();
        public List<HarnessEvent> Events { get; } = new();
        public Dictionary<string, (DateTime First, DateTime Last)> Windows { get; } = new();
        public bool Desynced { get; set; }
        public bool Killed { get; set; }

        /// The plan of the role's latest process, and where its events start in Events.
        public Plan? LatestPlan { get; set; }
        public int ProcessEventsStart { get; set; }

        /// The role's digest file, read for the whole run: a restart appends to the same file (G50).
        public LogTail? DigestTail { get; set; }

        /// True from a server stop until the role's next playing: DisconnectedWindow does not count then.
        public bool IgnoreDisconnected { get; set; }

        /// When the rig saw the process exit after done; null while it runs and again after a restart.
        public DateTime? ExitedAt { get; set; }

        /// The role's latest exit after done and latest playing event, kept across restarts (RestartDue reads them for
        /// the other role).
        public DateTime? LastExitAt { get; set; }
        public DateTime? LastPlayingAt { get; set; }

        /// The role's processes so far, the first included: a restart's plan file is plan-<n>.txt (K4).
        public int Processes { get; set; } = 1;
    }

    private RoleState[] roles = Array.Empty<RoleState>();
    private LaunchProfile profile = null!;
    private string buildDir = "";

    // The run.
    private RunLayout Layout => ctx.Layout;
    private IClock Clock => ctx.Clock;
    private RigTimings T => (plan?.Timings ?? ctx.Timings).Scaled(ctx.Config.PhaseScale);
    private string runDir = "";
    private string serverDir = "";

    // The settings the run wrote into the server's settings.toml; ReloadSettingsAfterMark writes them again changed.
    private ServerSettingsSpec? serverSettings;
    // Whether the installed build's server knows the [desync] table, decided once per run (ServerBuildProbe).
    private bool desyncTableKnown;
    private int port;
    private ScenarioPlan? plan;
    private ServerProcess? server;
    private PidFile? pids;
    private DateTime runStart;
    private InstalledBuild installed = null!;
    private ModSet? modSet;

    // What the verdict reads.
    private readonly List<SyncStatsPoll> polls = new();
    private readonly List<RunEvent> runEvents = new();
    private PlaySpans playSpans = new();
    private readonly List<string> serverErrors = new();
    private readonly List<string> serverLines = new();

    // The server log lines the drift healing oracle reads (HealCheck.IsHealLine), in order.
    private readonly List<string> healLines = new();

    /// <summary>The server lines about the world's faction list, in order, kept only for a plan that expects them (FactionListCheck).</summary>
    private readonly List<string> factionListLines = new();
    private bool factionListGateOpened;
    private bool joinPointSignalled;
    /// <summary>R-FID1: the clock at which the last console join point of the plan went out; null until all went.</summary>
    private int? joinPointsSentAt;
    private readonly List<string> lateActions = [];

    /// <summary>The order of the plan's console join point, the server's join point lines and B's rejoin step, as tokens
    /// (JoinOrderCheck), kept only for a plan that judges what a replay also gets right.</summary>
    private readonly List<string> joinOrder = new();
    private DateTime? restartWaitSince;

    /// <summary>The server's `Time control: dropped` lines (L421), which the visit link check reads for rows that
    /// expect none.</summary>
    private readonly List<string> timeControlLines = new();

    /// The server's pause lines ("Offline: sent a pause for map ..."), which the hold check reads next to serverLines.
    private readonly List<string> offlineLines = new();
    private const string OfflinePauseText = "Offline: sent a pause for map";

    /// The join point sizes the server reported (L503), and the sampler of the run's processes (null without stats).
    private readonly List<WorldSizeLine> worldSizes = new();
    private ResourceSampler? sampler;

    /// The server's clock stop and slow pass lines (L501, L502, L508) with the time the rig read them, for the soak's
    /// hourly table; and the time of the last look at the disk (SoakLimits).
    private readonly List<TimedLine> timedServerLines = new();
    private DateTime lastDiskCheck;

    /// The "Saved the command log" lines of the server process that runs now (KillSafe reads them).
    private readonly List<string> commandLogLines = new();

    /// The number of command log lines read when a role last reported playing: a "last player left" save the rig reads
    /// from this index on is one of the current gap (a hard quit sends no disconnect, so the server logs it late).
    private int logMarkAtPlaying;

    /// When the current gap began; null outside a gap.
    private DateTime? gapStartedAt;

    /// Gaps: a gap starts when every role's process has exited after done, and ends when one of them restarts.
    private int gaps;
    private bool inGap;
    private int startTick;
    private bool startTickSet;
    private RigEnd end = RigEnd.ReachedEnd;
    private string? endDetail;

    // The server's reports.
    private bool loaded;
    private int? lastLoadedTick;
    private int epoch = 1;
    private int epochsLoaded = 1;
    private bool findingSeen;
    private string? versionDetail;
    private string? planDetail;
    private int clockValue;
    private bool clockSeen;
    private DateTime clockSince;
    private DateTime? clockAdvancedAt;
    private string tooFar = "none";
    private int? referenceTick;
    private DateTime referenceChangedAt;

    // The poll gatherer.
    private List<string>? block;
    private DateTime pollSentAt;
    private DateTime? lastPollAt;
    private bool awaitingMonitor;
    private int pollsSent;
    private int blocksClosed;
    private readonly HashSet<RigAction> actionsDone = new();
    private readonly Dictionary<(string Role, string Name), DateTime> eventFirstRead = new();
    private SoloOptions? soloOptions;
    private SeedInfo seedInfo = null!;
    private SeedFacts? seedFacts;
    private DigestComparer comparer = new();
    private bool foreignGameSeen;
    private string? foreignDetail;
    private DateTime? lastForeignCheck;

    // Two runs at once (design-parallel-rig.md): the run's slot and seed locks; null with concurrentRuns 1. The pid
    // files the slot records have named during the run.
    private RunHold? hold;
    private RunIdentity? self;
    private readonly List<string> slotPids = new();

    /// The facts the last run gave the verdict. For tests and for a reader of the code.
    public RunFacts? LastFacts { get; private set; }

    /// A hook that edits the scenario plan the run built before it starts. For tests.
    public Func<ScenarioPlan, ScenarioPlan>? EditPlan { get; set; }

    /// The run, as exit code (G30).
    public int Run(RunRequest request)
    {
        ResetState();
        soloOptions = request.Solo;

        // 1. Inputs.
        // With concurrentRuns 2 the slot and the input seed's reader lock come before anything is read, and go after
        // the verdict (design-parallel-rig.md section 5). With 1 nothing is taken here: harness.lock follows the guard.
        using var held = TakeHold(request, out var holdRefusal);
        if (holdRefusal != null)
        {
            Say(holdRefusal);
            return ExitCodes.Refused;
        }

        var versionPath = Path.Combine(ctx.Config.SteamGame, "Version.txt");
        if (!File.Exists(versionPath))
        {
            Say($"cannot read {versionPath}");
            return ExitCodes.Error;
        }

        var versionLine = File.ReadAllLines(versionPath).FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";
        var folder = RunLayout.VersionFolder(versionLine);
        var installedBuild = InstalledBuild.Read(Layout.ModDir(folder));
        if (installedBuild == null)
        {
            Say("no build installed: run prepare-build");
            return ExitCodes.Error;
        }

        installed = installedBuild;
        buildDir = Layout.BuildDir(installed.Sha);
        var buildInfo = BuildInfo.Read(buildDir);
        if (buildInfo == null)
        {
            Say($"no build at {buildDir}: run prepare-build");
            return ExitCodes.Error;
        }

        var seedZip = Layout.SeedZip(request.Seed);
        if (!File.Exists(seedZip))
        {
            Say($"no seed {request.Seed}: run seed {request.Seed}");
            return ExitCodes.Error;
        }

        var seed = SeedInfo.FromZip(request.Seed, seedZip);
        seedInfo = seed;
        if (Scenarios.Refusal(request.Scenario, seed, request.Solo != null) is { } refusalText)
        {
            Say(refusalText);
            return ExitCodes.Error;
        }

        // The facts of the seed fill the ids of an economy scenario's plans (Part C).
        seedFacts = null;
        var factsPath = Layout.SeedFacts(request.Seed);
        if (File.Exists(factsPath))
        {
            try
            {
                seedFacts = SeedFacts.Read(factsPath);
            }
            catch (InvalidDataException e)
            {
                Say(e.Message);
                return ExitCodes.Error;
            }
        }

        var planRefusal = Scenarios.FactsRefusal(request.Scenario, seed, seedFacts)
                          ?? Scenarios.TicksRefusal(request.Scenario, request.Ticks);
        if (planRefusal != null)
        {
            Say(planRefusal);
            return ExitCodes.Error;
        }

        // The writer lock of the seed the run writes (section 9), and the build the run asked for (section 8).
        if (hold != null && Scenarios.WrittenSeed(request.Scenario, request.OutSeed, seed) is { } written
                         && hold.LockWrittenSeed(written) is { } seedRefusal)
        {
            Say(seedRefusal);
            return ExitCodes.Refused;
        }

        if (request.Build != null && !string.Equals(request.Build, installed.Sha, StringComparison.OrdinalIgnoreCase))
        {
            Say($"refused: the installed build is {installed.Sha}, the run asked for {request.Build}");
            return ExitCodes.Refused;
        }

        // The named mod set, verified against its manifest before anything starts (A146).
        if (request.ModSet != null)
            try
            {
                modSet = ModSetStore.Load(Layout, request.ModSet);
            }
            catch (ModSetException e)
            {
                Say($"refused: {e.Message}");
                return ExitCodes.Refused;
            }

        // 2. Guard and lock.
        var windowed = request.ModeA == LaunchMode.Windowed || request.ModeB == LaunchMode.Windowed;
        var refusals = Guard.Check(Layout, ctx.Config,
            new GuardRequest(2, windowed, Scenarios.PlannedMinutes(request.Scenario, request.Ticks, request.Solo), folder), ctx.Processes, Clock.LocalNow, OtherSlotPids());
        if (refusals.Count > 0)
        {
            foreach (var refusal in refusals) Say($"refused: {refusal}");
            return ExitCodes.Refused;
        }

        // The hold of concurrentRuns 2 already holds harness.lock (shared or exclusive).
        using var runLock = hold == null ? RunLock.TryAcquire(Layout.LockPath) : null;
        if (hold == null && runLock == null)
        {
            Say($"another run holds harness.lock ({Layout.LockPath})");
            return ExitCodes.Refused;
        }

        Say("guard ok");
        if (hold != null) Say($"slot {hold.Slot.Name} ports {hold.Slot.Ports.First}-{hold.Slot.Ports.Last}");
        if (modSet != null)
        {
            if (ModSetStore.Install(Layout, modSet, folder, ctx.Processes, hold == null || hold.Slot.Slot == 0) is { } installText)
            {
                Say($"refused: {installText}");
                return ModSetStore.IsRefusal(installText)
                    ? ExitCodes.Refused : ExitCodes.Error;
            }

            Say($"modset {modSet.Name}: {modSet.Mods.Count} mods, hash {modSet.Hash}");
        }

        // 3. Run directory.
        runStart = Clock.UtcNow;
        lastDiskCheck = runStart;
        runDir = Layout.NewRunDir(runStart, request.Scenario, hold?.Slot.Tag);
        hold?.Slot.NameRun(Self, runDir);
        serverDir = Path.Combine(runDir, ServerName);
        Directory.CreateDirectory(serverDir);
        sampler = ctx.Stats == null ? null : new ResourceSampler(Clock, ctx.Stats);
        Say($"run folder {runDir}");
        roles = new[]
        {
            new RoleState("a", "HarnessA", request.ModeA),
            new RoleState("b", "HarnessB", request.ModeB),
        };
        profile = LaunchProfile.For(Layout, folder, versionLine);
        return RunWith(request, versionLine, folder, buildInfo, seed, seedZip);
    }

    private void ResetState()
    {
        polls.Clear();
        runEvents.Clear();
        playSpans = new PlaySpans();
        serverErrors.Clear();
        serverLines.Clear();
        healLines.Clear();
        factionListLines.Clear();
        factionListGateOpened = false;
        joinPointSignalled = false;
        joinPointsSentAt = null;
        lateActions.Clear();
        joinOrder.Clear();
        timeControlLines.Clear();
        offlineLines.Clear();
        worldSizes.Clear();
        timedServerLines.Clear();
        sampler = null;
        commandLogLines.Clear();
        gaps = 0;
        inGap = false;
        gapStartedAt = null;
        logMarkAtPlaying = 0;
        startTick = 0;
        startTickSet = false;
        end = RigEnd.ReachedEnd;
        endDetail = null;
        loaded = false;
        lastLoadedTick = null;
        epoch = 1;
        epochsLoaded = 1;
        findingSeen = false;
        modSet = null;
        versionDetail = null;
        planDetail = null;
        clockValue = 0;
        clockSeen = false;
        clockAdvancedAt = null;
        tooFar = "none";
        referenceTick = null;
        block = null;
        lastPollAt = null;
        awaitingMonitor = false;
        pollsSent = 0;
        blocksClosed = 0;
        actionsDone.Clear();
        eventFirstRead.Clear();
        serverSettings = null;
        desyncTableKnown = false;
        foreignGameSeen = false;
        foreignDetail = null;
        lastForeignCheck = null;
        comparer = new DigestComparer();
        server = null;
        plan = null;
        LastFacts = null;
    }

    private int RunWith(RunRequest request, string versionLine, string folder, BuildInfo buildInfo, SeedInfo seed,
        string seedZip)
    {
        var registry = new RegistryGuard(ctx.Prefs, Layout.RegistryPendingPath, Session());
        var started = false;

        // The port, within the slot's range (section 4.3), so no two runs can pick one.
        var (firstPort, lastPort) = hold?.Slot.Ports ?? RunSlots.Ports(0);
        port = 0;
        for (var p = firstPort; p <= lastPort; p++)
            if (ctx.PortFree(p))
            {
                port = p;
                break;
            }

        if (port == 0) Finish(RigEnd.StartFailed, $"no free UDP port from {firstPort} to {lastPort}");
        else
        {
            plan = Scenarios.Build(new ScenarioOptions(request.Scenario, seed, runDir, request.Ticks, request.Speed,
                request.Mode, port, request.Password, request.Sample, request.Digest, request.OutSeed, request.Checkpoints, request.DevMode,
                seedFacts, request.DebugMode, request.ModeA, request.Solo, request.Create));
            if (EditPlan != null) plan = EditPlan(plan);
            comparer = DigestComparer.ForEnd(plan.EndTick);
            desyncTableKnown = ServerBuildProbe.Knows(request.DesyncTable,
                () => ServerBuildProbe.KnowsDesyncTable(Path.Combine(buildDir, "server")));
            if (plan.Settings.DesyncHeal == true && !desyncTableKnown)
                Finish(RigEnd.StartFailed, ServerBuildProbe.NeedsTableText);
        }

        if (end == RigEnd.ReachedEnd && plan != null)
        {
            WriteRunFiles(request, versionLine, folder, seedZip);
            if (hold != null)
                File.AppendAllText(RunTxt, $"slot={hold.Slot.Name}\nconcurrentRuns={ctx.Config.ConcurrentRuns}\n");
            foreignDetail = Guard.FindForeignGameOf(Layout, ctx.Config, ctx.Processes, OwnPids());
            foreignGameSeen = foreignDetail != null;
            if (registry.Begin(Path.Combine(runDir, "registry-before.txt")))
            {
                if (registry.RestoredPending != null)
                    File.AppendAllText(RunTxt, $"restoredPending={registry.RestoredPending}\n");
                if (registry.Joined != null) File.AppendAllText(RunTxt, $"registryJoined={registry.Joined}\n");
                started = true;
                if (foreignDetail != null) Finish(RigEnd.OwnersGame, foreignDetail);
            }
            else
                Finish(RigEnd.StartFailed,
                    $"registry.lock was held for {(int)RegistrySession.LockWait.TotalSeconds} s");
        }

        try
        {
            if (started)
            {
                try
                {
                    if (end == RigEnd.ReachedEnd) StartAndLoop();
                }
                finally { Stop(); }
            }
        }
        finally
        {
            if (started)
            {
                foreignGameSeen |= Guard.ForeignGameAliveOf(Layout, ctx.Processes, OwnPids());
                var outcome = registry.End(foreignGameSeen);
                File.AppendAllText(RunTxt, $"registry={outcome.Note}\n");
                foreach (var line in outcome.Changed) File.AppendAllText(RunTxt, $"registryChange={line}\n");
            }

            foreach (var role in roles) role.Process?.Dispose();
            server?.Dispose();
        }

        return Conclude(request, buildInfo, versionLine);
    }

    private string RunTxt => Path.Combine(runDir, "run.txt");

    /// The sample interval of a plan for run.txt: `off` for a role without a digest, which has none.
    internal static string SampleText(Plan plan) =>
        plan.DigestPath == null ? "off" : plan.Sample.ToString(CultureInfo.InvariantCulture);

    private void WriteRunFiles(RunRequest request, string versionLine, string folder, string seedZip)
    {
        var prepatcherPath = Path.Combine(Layout.GameDir(folder), "Mods", "Prepatcher", "harness-source.txt");
        var prepatcher = File.Exists(prepatcherPath)
            ? File.ReadAllLines(prepatcherPath).FirstOrDefault() ?? ""
            : "unknown";
        var lines = new List<string>
        {
            $"scenario={request.Scenario}",
            $"seed={request.Seed}",
            $"seedZip={seedZip}",
            $"build={installed.Sha}",
            $"modVersion={installed.ModVersion}",
            $"game={versionLine}",
            $"ticks={request.Ticks}",
            $"speed={request.Speed}",
            $"mode={request.Mode}",
            $"launchA={request.ModeA}",
            $"launchB={request.ModeB}",
            $"debugMode={request.DebugMode}",
            $"phaseScale={ctx.Config.PhaseScale.ToString("0.###", CultureInfo.InvariantCulture)}",
            $"port={port}",
            $"digestA={plan!.PlanA.DigestPath ?? "off"}",
            $"sampleA={SampleText(plan.PlanA)}",
            $"digestB={plan.PlanB.DigestPath ?? "off"}",
            $"sampleB={SampleText(plan.PlanB)}",
            $"prepatcher={prepatcher}",
        };
        if (request.CultureB != null) lines.Add($"cultureB={request.CultureB}");
        lines.Add($"desyncTable={(desyncTableKnown ? "known" : "absent")}");
        lines.Add($"desyncTableChoice={request.DesyncTable.ToString().ToLowerInvariant()}");
        if (modSet != null) lines.AddRange(modSet.RunLines(request.ModeA, request.ModeB));
        lines.Add($"started={runStart.ToString("O", CultureInfo.InvariantCulture)}");
        File.WriteAllText(RunTxt, string.Join("\n", lines) + "\n", new UTF8Encoding(false));

        var settings = plan!.Settings with
        {
            ServerAutosaveMinutes = request.ServerAutosaveMinutes,
            DesyncHeal = ServerBuildProbe.EffectiveHeal(plan.Settings.DesyncHeal, desyncTableKnown, request.Mode)
        };
        serverSettings = settings;
        File.WriteAllText(Path.Combine(serverDir, "settings.toml"), ServerSettingsWriter.Toml(settings),
            new UTF8Encoding(false));
        File.Copy(seedZip, Path.Combine(serverDir, "save.zip"), true);

        var prefsTemplate = Path.Combine(ctx.ExeDir, InstanceTemplate.PrefsTemplateFile);
        foreach (var (role, rolePlan) in new[] { (roles[0], plan.PlanA), (roles[1], plan.PlanB) })
        {
            var dataDir = RunLayout.InstanceDir(runDir, role.Role);
            var harnessDir = RunLayout.HarnessDir(runDir, role.Role);
            Directory.CreateDirectory(harnessDir);
            InstanceTemplate.Write(dataDir, versionLine, role.Mode, prefsTemplate, modSet, request.ModeA, request.ModeB,
                plan.ClientSaveOnQuit);
            File.WriteAllText(Path.Combine(harnessDir, "plan.txt"), PlanText.Format(rolePlan), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(harnessDir, "signals.txt"), "");
            WriteKnownPatterns(harnessDir, role.Mode);
            role.LatestPlan = rolePlan;
            role.DigestTail = rolePlan.DigestPath == null ? null : new LogTail(rolePlan.DigestPath);
            role.Spec = new InstanceSpec(role.Role, dataDir, role.Username, $"127.0.0.1:{port}",
                Path.Combine(harnessDir, "plan.txt"), role.Mode,
                ExtraArgsFor(request, role.Role, ctx.Config.PhaseScale));
        }

        pids = new PidFile(Path.Combine(runDir, "pids"));
    }

    /// The extra game arguments of a role: instance B gets -mpculture=&lt;name&gt; under --culture-b; both roles get
    /// -mpphasescale=&lt;n&gt; when harness.toml's phaseScale is above 1 (the driver multiplies its verb limits by it).
    public static IReadOnlyList<string>? ExtraArgsFor(RunRequest request, string role, double phaseScale = 1.0)
    {
        var args = new List<string>();
        if (role == "b" && request.CultureB != null)
            args.Add("-mpculture=" + request.CultureB);
        if (PhaseScale.ArgFor(phaseScale) is { } scale)
            args.Add(scale);
        return args.Count == 0 ? null : args;
    }

    // The known errors of the instance's mode beside its plan, for expect-no-error unknown (KnownErrorLines). A process
    // the rig restarts reads the same folder, so the file serves every plan of the role.
    private void WriteKnownPatterns(string harnessDir, LaunchMode mode)
    {
        var scope = mode == LaunchMode.Windowed ? ErrorScope.Windowed : ErrorScope.Batch;
        File.WriteAllText(Path.Combine(harnessDir, KnownErrorLines.FileName),
            KnownErrorLines.Format(ctx.Known.PatternsFor(scope)), new UTF8Encoding(false));
    }

    // 5 and 6.
    private void StartAndLoop()
    {
        var serverExe = Path.Combine(buildDir, "server", "Server.exe");

        try
        {
            server = ServerProcess.Start(ctx.Runner, serverExe, serverDir, Path.Combine(serverDir, "server.log"), pids!);
            TrackServer();
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
        {
            Finish(RigEnd.StartFailed, $"could not start the server: {e.Message}");
            return;
        }

        server.Child.Apply(ctx.Config.Priority, ctx.Config.Affinity);
        if (!WaitUntil(() => loaded, T.Phase > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : T.Phase,
                "the server did not load within 30 s", null))
            return;
        clockSince = Clock.UtcNow;
        referenceChangedAt = Clock.UtcNow;
        Say($"server loaded at tick {startTick} on port {port}");

        foreach (var role in roles)
        {
            if (!StartRole(role)) return;
            if (!WaitUntil(() => role.Plays, T.Phase, $"{role.Role} did not reach playing within {(int)T.Phase.TotalSeconds} s",
                    role))
                return;
        }

        // 6. The loop.
        while (true)
        {
            ReadServer();
            ReadRoles();
            SampleResources();
            Timeouts();
            PollIfDue();
            var e = CheckEnds(true);
            if (e != null) return;

            if (!HandleActions()) return;
            OpenFactionListGate();
            OpenJoinPointSignal();
            Clock.Sleep(T.Loop);
        }
    }

    private bool StartRole(RoleState role, bool resumeEvents = false)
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
            role.Process = GameProcess.Start(ctx.Runner, profile, role.Spec!, pids!,
                ctx.Config.Priority, ctx.Config.Affinity, resumeEvents);
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
        {
            Finish(RigEnd.StartFailed, $"could not start {role.Role}: {e.Message}");
            return false;
        }

        role.LastBeat = Clock.UtcNow;
        role.ExitSeen = false;
        var child = role.Process.Child;
        sampler?.Track(role.Role, role.Processes, child.Id, Clock.UtcNow, () => child.HasExited);
        return true;
    }

    private void TrackServer()
    {
        var child = server!.Child;
        sampler?.Track(ServerName, epoch, child.Id, Clock.UtcNow, () => child.HasExited);
    }

    /// A sample of every running process and of the size of server/Saved and server/history, once a minute. The rows
    /// go to resources.csv as they are taken.
    private void SampleResources()
    {
        if (sampler == null) return;
        var lines = sampler.Poll(() => new[]
        {
            ("server/Saved", DirectorySize(Path.Combine(serverDir, "Saved"))),
            ("server/history", DirectorySize(Path.Combine(serverDir, "history"))),
        });
        if (lines.Count == 0) return;
        try
        {
            var path = Path.Combine(runDir, "resources.csv");
            if (!File.Exists(path)) File.WriteAllText(path, ResourceSampler.CsvHeader + "\n");
            File.AppendAllText(path, string.Join("\n", lines) + "\n");
        }
        catch (IOException)
        {
            // The csv is a convenience; the verdict reads the sampler's own rows.
        }
    }

    private static long DirectorySize(string dir)
    {
        long total = 0;
        try
        {
            if (!Directory.Exists(dir)) return 0;
            foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
                total += file.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A file the server removed between the listing and the read leaves the sum short by that file.
        }

        return total;
    }

    /// Waits for a condition, reading and checking the ends of the start phase on every pass.
    private bool WaitUntil(Func<bool> done, TimeSpan limit, string timeoutDetail, RoleState? role,
        bool keepPolling = false)
    {
        var deadline = Clock.UtcNow + limit;
        while (true)
        {
            ReadServer();
            ReadRoles();
            SampleResources();
            if (keepPolling)
            {
                Timeouts();
                PollIfDue();
            }

            if (CheckEnds(false) != null) return false;

            if (done()) return true;
            if (Clock.UtcNow >= deadline)
            {
                var window = role == null ? null : WindowDetail(role, true);
                if (window != null) Finish(RigEnd.Window, window);
                else Finish(RigEnd.StartFailed, timeoutDetail);
                return false;
            }

            Clock.Sleep(T.Loop);
        }
    }

    private void Finish(RigEnd reason, string? detail)
    {
        end = reason;
        endDetail = detail;
    }

    // Reading.

    private void ReadServer()
    {
        if (server == null) return;
        var now = Clock.UtcNow;
        foreach (var line in server.Drain())
        {
            var text = line.Text;
            if (line.IsError)
            {
                serverErrors.Add(ErrorKey.Normalize(text, serverDir));
                if (text.StartsWith(HealTexts.HealPrefix, StringComparison.Ordinal)) healLines.Add(text);
                continue;
            }

            if (text.Contains("Time control: dropped ", StringComparison.Ordinal)) timeControlLines.Add(text);
            if (ServerHours.Relevant(text)) timedServerLines.Add(new TimedLine(now, text));
            if (HealCheck.IsHealLine(text)) healLines.Add(text);
            if (plan?.FactionList != null && FactionListCheck.Wanted(text)) factionListLines.Add(text);
            if (plan is { JoinPointBeforeRejoin: true })
            {
                if (text.StartsWith(JoinPointPrefix, StringComparison.Ordinal)) joinOrder.Add(JoinOrderCheck.Started);
                else if (text.StartsWith(JoinPointDonePrefix, StringComparison.Ordinal)) joinOrder.Add(JoinOrderCheck.Completed);
                else if (text.StartsWith(HealTexts.JoinPointAbortedPrefix, StringComparison.Ordinal)) joinOrder.Add(JoinOrderCheck.Aborted);
            }

            if (text.StartsWith(LoadedPrefix, StringComparison.Ordinal))
            {
                loaded = true;
                var m = LoadedTickText.Match(text);
                if (m.Success)
                {
                    lastLoadedTick = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    if (!startTickSet)
                    {
                        startTick = lastLoadedTick.Value;
                        startTickSet = true;
                    }
                }
            }
            else if (text.StartsWith(TicksPrefix, StringComparison.Ordinal))
            {
                var m = TicksText.Match(text);
                if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out var n))
                {
                    if (!clockSeen || n != clockValue) clockSince = now;
                    if (clockSeen && n > clockValue) clockAdvancedAt = now;
                    clockValue = n;
                    clockSeen = true;
                }
            }
            else if (text.StartsWith(DiffersPrefix, StringComparison.Ordinal) && text.Contains(DiffersMarker))
            {
                serverLines.Add(text);
                // A heal row expects this line: the run goes on to the heal and the end (HealCheck judges it).
                if (!ExpectsHeal) findingSeen = true;
            }
            else if (text.StartsWith(ReportedPrefix, StringComparison.Ordinal))
            {
                serverLines.Add(text);
                findingSeen = true;
            }
            else if (text.StartsWith(JoinPointPrefix, StringComparison.Ordinal)
                     || text.StartsWith(JoinPointDonePrefix, StringComparison.Ordinal))
            {
                serverLines.Add(text);
                if (text.StartsWith(JoinPointPrefix, StringComparison.Ordinal)) sampler?.MarkJoinPoint(now);
            }
            else if (text.StartsWith(WorldSize.Prefix, StringComparison.Ordinal))
            {
                if (WorldSize.TryParse(text) is { } size) worldSizes.Add(size with { Utc = now });
            }
            else if (text.Contains(OfflinePauseText, StringComparison.Ordinal))
                offlineLines.Add(text);
            else if (text.StartsWith(CommandLogPrefix, StringComparison.Ordinal))
                commandLogLines.Add(text);
            else if (text.StartsWith(TooFarPrefix, StringComparison.Ordinal))
                tooFar = TooFarRoles(text.Substring(TooFarPrefix.Length));
            else if (SyncStatsParser.IsSyncStatsLine(text))
                Gather(text);
        }
    }

    private static string TooFarRoles(string names)
    {
        var roles = new List<string>();
        foreach (var name in names.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = name.Trim();
            roles.Add(trimmed switch { "HarnessA" => "a", "HarnessB" => "b", _ => trimmed });
        }

        return roles.Count == 0 ? "none" : string.Join(", ", roles);
    }

    private void ReadRoles()
    {
        var now = Clock.UtcNow;
        foreach (var role in roles)
        {
            if (role.Process == null) continue;
            role.ExitSeen = role.Process.Child.HasExited;
            foreach (var e in role.Process.ReadEvents()) Handle(role, e, now);
            // K11: a role that is done and whose process has exited is absent: it does not play.
            if (role.ExitSeen && role.Done && role.ExitedAt == null)
            {
                role.ExitedAt = now;
                role.LastExitAt = now;
                role.Plays = false;
            }

            playSpans.Observe(role.Username, role.Plays, epoch, role.PlayTimer, clockValue);
            ReadDigest(role);
            foreach (var type in role.Windows.Where(w => now - w.Value.Last > TimeSpan.FromSeconds(5))
                         .Select(w => w.Key).ToList())
                role.Windows.Remove(type);
        }
    }

    /// Feeds the role's new digest lines to the comparer. A difference ends the run as a finding.
    private void ReadDigest(RoleState role)
    {
        if (role.DigestTail == null) return;
        foreach (var line in role.DigestTail.ReadNew())
            comparer.Add(role.Role, line);
        if (comparer.FirstDiff != null && !ExpectsHeal) findingSeen = true;
    }

    /// A heal row: the first difference is the fault the row applied, and the run goes on to the heal and the end.
    /// A client desync file (Desynced) still ends the run, so this changes no other row.
    private bool ExpectsHeal => plan != null && plan.Heal != HealKind.None;

    private void Handle(RoleState role, HarnessEvent e, DateTime now)
    {
        switch (e.Name)
        {
            case "beat":
                role.LastBeat = now;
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
        eventFirstRead.TryAdd((role.Role, e.Name), now);
        switch (e.Name)
        {
            case "boot":
            {
                var version = e.Get("version");
                if (version != installed.ModVersion && versionDetail == null)
                    versionDetail = $"{role.Role} runs {version}, the installed build is {installed.ModVersion}";
                break;
            }
            case "step" when e.Get("ok") == "false":
                planDetail ??= $"{role.Role} step {e.Get("n")} ({e.Get("verb")}): {e.Get(EventLine.TextKey)}";
                break;
            case "step" when e.Get("ok") == "true" && e.Get("verb") is "rejoin" or "connect":
                role.NextPlayingKind = e.Get("verb");
                if (plan is { JoinPointBeforeRejoin: true } && role.Role == "b" && e.Get("verb") == "rejoin")
                    joinOrder.Add(JoinOrderCheck.Rejoin);
                break;
            case "skip" when e.Get("verb") is { } verb && verb.StartsWith("fault-", StringComparison.Ordinal):
                planDetail ??= $"{role.Role} skipped {verb} at tick {e.Get("tick")}";
                break;
            case "hookerror":
                planDetail ??= $"{role.Role} tick hook: {e.Get(EventLine.TextKey)}";
                break;
            case "planerror":
                planDetail ??= $"{role.Role} plan line {e.Get("line")}: {e.Get(EventLine.TextKey)}";
                break;
            case "playing":
            {
                var timer = e.GetInt("timer") ?? 0;
                role.Plays = true;
                role.PlayTimer = timer;
                logMarkAtPlaying = commandLogLines.Count;
                role.LastPlayingAt = now;
                sampler?.MarkPlaying(role.Role, now);
                role.LastBeat = now;
                role.PlayStart = now;
                role.Windows.Clear();
                role.IgnoreDisconnected = false;
                if (role.NextPlayingKind != null)
                {
                    runEvents.Add(new RunEvent(epoch, timer, role.NextPlayingKind, role.Username));
                    Say($"{role.Role} playing at tick {timer} ({role.NextPlayingKind})");
                    role.NextPlayingKind = null;
                }

                break;
            }
            case "mark":
                role.Marks[e.Get("name") ?? ""] = e.GetInt("timer") ?? 0;
                break;
            case "desynced":
                role.Desynced = true;
                break;
            case "done":
                // K11: a role that reported done is no longer playing, so the end rules see it as absent.
                role.Done = true;
                role.Plays = false;
                break;
        }
    }

    // The poll gatherer.

    private void Gather(string text)
    {
        if (text.StartsWith("syncstats monitor", StringComparison.Ordinal))
        {
            if (block != null) CloseUnparsed();
            awaitingMonitor = false;
            block = new List<string> { text };
            return;
        }

        if (block == null) return;
        block.Add(text);
        if (!text.StartsWith("syncstats end", StringComparison.Ordinal)) return;

        var lines = block;
        block = null;
        try
        {
            var poll = SyncStatsParser.Parse(epoch, clockValue, lines);
            Append(Header(""), lines);
            polls.Add(poll);
            blocksClosed++;
            if (referenceTick != poll.Monitor.LastReferenceTick)
            {
                referenceTick = poll.Monitor.LastReferenceTick;
                referenceChangedAt = Clock.UtcNow;
            }

            if (poll.Players.Any(p => p.Diverged) && !ExpectsHeal) findingSeen = true;
        }
        catch (FormatException)
        {
            Append(Header("unparsed "),
                lines);
            blocksClosed++;
        }
    }

    private void CloseUnparsed()
    {
        if (block == null) return;
        Append(Header("unparsed "), block);
        block = null;
        blocksClosed++;
    }

    private string Header(string kind) =>
        $"# {kind}epoch={epoch.ToString(CultureInfo.InvariantCulture)} " +
        $"tick={clockValue.ToString(CultureInfo.InvariantCulture)} utc={Utc()}";

    private string Utc() => Clock.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    private void Append(string header, IReadOnlyList<string> lines)
    {
        var text = new StringBuilder();
        text.Append(header).Append('\n');
        foreach (var line in lines) text.Append(line).Append('\n');
        File.AppendAllText(Path.Combine(serverDir, "syncstats.log"), text.ToString(), new UTF8Encoding(false));
    }

    /// An open block that lacks its end line Poll after the command, and a command with no monitor line within Poll.
    private void Timeouts()
    {
        var now = Clock.UtcNow;
        if (block != null && now - pollSentAt >= T.Poll) CloseUnparsed();
        else if (block == null && awaitingMonitor && now - pollSentAt >= T.Poll)
        {
            awaitingMonitor = false;
            Append(Header("unparsed "),
                Array.Empty<string>());
            blocksClosed++;
        }
    }

    private void PollIfDue()
    {
        var now = Clock.UtcNow;
        if (lastPollAt != null && now - lastPollAt < T.Poll) return;
        lastPollAt = now;
        SendPoll();
    }

    /// A63: looks for a RimWorldWin64 that is not the run's own at most once per OwnerCheckInterval and keeps the
    /// first one it finds. The run ends at the next end check.
    private string? WatchForeignGame(bool now = false)
    {
        if (foreignDetail != null) return foreignDetail;
        var at = Clock.UtcNow;
        if (!now && lastForeignCheck != null && at - lastForeignCheck < Guard.OwnerCheckInterval) return null;
        lastForeignCheck = at;
        foreignDetail = Guard.FindForeignGameOf(Layout, ctx.Config, ctx.Processes, OwnPids());
        if (foreignDetail != null) foreignGameSeen = true;
        return foreignDetail;
    }

    // Two runs at once (design-parallel-rig.md).

    /// The slot and the input seed's reader lock with concurrentRuns 2; null with 1, and null with the refusal line
    /// when either is taken.
    private RunHold? TakeHold(RunRequest request, out string? refusal)
    {
        refusal = null;
        hold = null;
        slotPids.Clear();
        if (ctx.Config.ConcurrentRuns < 2) return null;
        var kind = RunSlots.KindFor(ctx.Config, request.Scenario, request.ModeA, request.ModeB, request.Exclusive);
        hold = RunHold.Take(Layout, kind, ctx.Config.ConcurrentRuns, request.Seed, out refusal);
        return hold;
    }

    private RunIdentity Self => ctx.Self ?? (self ??= RunIdentity.Current());

    /// The pid files of the batch slots' runs (none with concurrentRuns 1): a game of theirs that has just been killed
    /// is not foreign (section 7). Every file a slot record has named during this run stays in the list, so a game the
    /// last run of a slot killed stays exempt after the next run of that slot names its own folder. The run's own slot
    /// counts too: until the run names its folder, its record names the slot's previous run, whose games may still end.
    private IReadOnlyList<string> OtherSlotPids()
    {
        foreach (var path in Guard.OtherSlotPids(Layout, 0, ctx.Config.ConcurrentRuns))
            if (!slotPids.Contains(path, StringComparer.OrdinalIgnoreCase)) slotPids.Add(path);
        return slotPids;
    }

    private IReadOnlyList<string> OwnPids() => OtherSlotPids().Prepend(Path.Combine(runDir, "pids")).ToList();

    /// The registry session of every rig run with concurrentRuns 2 (section 6.5: a windowed run is a session of one).
    private RegistrySession? Session() => hold == null
        ? null
        : RegistrySession.For(Layout, new SessionMember(hold.Slot.Name, Self, runDir), ctx.Processes, Clock,
            ctx.Timings.Loop);

    private void SendPoll()
    {
        if (server == null || server.Child.HasExited) return;
        try
        {
            server.Send("status");
            server.Send("syncstats");
        }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            return;
        }

        pollSentAt = Clock.UtcNow;
        awaitingMonitor = true;
        pollsSent++;
    }

    // Ends.

    private RigEnd? CheckEnds(bool full)
    {
        var now = Clock.UtcNow;

        // 0. The owner's game (or another rig's) appeared: stop at once, before anything else.
        var foreign = WatchForeignGame();
        if (foreign != null) return Ended(RigEnd.OwnersGame, foreign);

        // 1. Finding.
        if (findingSeen || roles.Any(r => r.Desynced))
            return Ended(RigEnd.Finding, null);

        // 2. Crash.
        foreach (var role in roles)
            if (role.Process != null && role.ExitSeen && !RestartPending(role))
            {
                var code = role.Process.Child.ExitCode;
                return Ended(RigEnd.Crash,
                    role.Done ? $"{role.Role} quit before the end" : $"{role.Role} exited with code {code}");
            }

        if (server != null && server.Child.HasExited)
            return Ended(RigEnd.Crash, $"the server exited with code {server.Child.ExitCode}");

        // 3. Version, Plan, Window.
        if (versionDetail != null) return Ended(RigEnd.Version, versionDetail);
        if (planDetail != null) return Ended(RigEnd.Plan, planDetail);
        foreach (var role in roles)
        {
            var window = WindowDetail(role, false);
            if (window != null) return Ended(RigEnd.Window, window);
        }

        if (!full) return null;

        // 4. Hang.
        var hangSeconds = (int)T.Hang.TotalSeconds;
        foreach (var role in roles)
            if (role.Plays && now - role.LastBeat >= T.Hang && clockAdvancedAt != null && now - clockAdvancedAt <= T.Hang)
                return Ended(RigEnd.Hang, $"{role.Role}: no beat for {hangSeconds} s while the server clock moved");

        var lastPlayStart = roles.Max(r => r.PlayStart);
        var allPlay = roles.All(r => r.Plays);
        var playingRoles = roles.Where(r => r.Plays).Select(r => r.Role).ToList();
        var lone = playingRoles.Count == 1 ? roles.First(r => r.Plays) : null;

        // 4c. The server clock stands while one role plays alone.
        if (lone != null)
        {
            var standing = SoloProgress.ClockStood(lone.Role, playingRoles, lone.PlayStart, clockSeen, clockSince,
                clockValue, now, T.Hang);
            if (standing != null) return Ended(RigEnd.Hang, standing);
        }
        if (allPlay && clockSeen && now - Later(clockSince, lastPlayStart) >= T.Hang)
            return Ended(RigEnd.Hang,
                $"the server clock stood at {clockValue} for {hangSeconds} s; too far behind: {tooFar}");

        // 5. Paused.
        if (allPlay && clockAdvancedAt != null && now - clockAdvancedAt <= T.Hang && referenceTick != null
            && now - Later(referenceChangedAt, lastPlayStart) >= T.Paused)
            return Ended(RigEnd.Paused,
                $"the last reference opinion stood at {referenceTick} for {(int)T.Paused.TotalSeconds} s " +
                $"while the clock moved to {clockValue}");

        // 5b. One of the lone role's own maps stands while it plays alone.
        if (lone != null && plan!.OwnMaps != null && plan.OwnMaps.TryGetValue(lone.Role, out var ownMaps))
        {
            var stood = SoloProgress.Stood(lone.Role, playingRoles, lone.Events, lone.LatestPlan, ownMaps,
                lone.PlayStart, T.Paused);
            if (stood != null) return Ended(RigEnd.Paused, stood);
        }

        // 6. Slow.
        var budget = T.BudgetFactor * Scenarios.PlannedMinutes(plan!.Name, plan.EndTick, soloOptions);
        if (now - runStart > TimeSpan.FromMinutes(budget))
            return Ended(RigEnd.Slow, $"the run took more than {(int)Math.Round(budget)} minutes");

        // 7. Stopped.
        if (File.Exists(Layout.BusyPath)) return Ended(RigEnd.Stopped, "BUSY appeared");
        if (DiskStop(now) is { } disk) return Ended(RigEnd.Stopped, disk);

        // 8. ReachedEnd.
        if (roles.All(r => r.Marks.ContainsKey("end"))) return Ended(RigEnd.ReachedEnd, null);

        return null;
    }

    /// The disk rule of the soak (SoakLimits), looked at once a minute in a run that needs the owner window.
    private string? DiskStop(DateTime now)
    {
        if (ctx.FreeBytes == null || runDir.Length == 0 || now - lastDiskCheck < SoakLimits.CheckInterval)
            return null;
        lastDiskCheck = now;
        if (Scenarios.PlannedMinutes(plan!.Name, plan.EndTick, soloOptions) <= ctx.Config.MaxMinutes)
            return null;
        return SoakLimits.DiskStop(DirectorySize(runDir), ctx.FreeBytes(runDir), Path.GetPathRoot(runDir) ?? runDir);
    }

    private RigEnd Ended(RigEnd reason, string? detail)
    {
        Finish(reason, detail);
        return reason;
    }

    private static DateTime Later(DateTime x, DateTime y) => x > y ? x : y;

    /// "role: type for n s" for a role that does not play and shows a window that is not harmless: for the window
    /// limit, or at once when atPhaseLimit.
    private string? WindowDetail(RoleState role, bool atPhaseLimit)
    {
        if (role.Plays) return null;
        var now = Clock.UtcNow;
        // The connecting window stays open behind the window that blocks the join (LoginWindow, GamePasswordWindow), so
        // it is named last: the detail should name what blocks, also when the window limit fires on the connecting
        // window before the blocking window has been up that long.
        var shown = role.Windows
            .Where(w => !HarmlessWindows.Contains(w.Key) && !(role.IgnoreDisconnected && w.Key == "DisconnectedWindow"))
            .OrderBy(w => w.Key == "ConnectingWindow" ? 1 : 0).ThenBy(w => w.Value.First)
            .Select(w => (Type: w.Key, Shown: now - w.Value.First)).ToList();
        if (shown.Count == 0 || !(atPhaseLimit || shown.Any(w => w.Shown >= T.Window))) return null;
        var named = shown[0];
        return $"{role.Role}: {named.Type} for {(int)named.Shown.TotalSeconds} s";
    }

    /// A role whose process quit after its done, while a restart of that role is still to run, is no crash.
    private bool RestartPending(RoleState role) => role.Done && FirstUndoneRestart(role) != null;

    /// The role's restarts run in list order, one per exit: this is the one the next exit of the role feeds.
    private RestartInstanceAfterQuit? FirstUndoneRestart(RoleState role) =>
        plan?.Actions.OfType<RestartInstanceAfterQuit>().FirstOrDefault(r =>
            r.Role == role.Role && !actionsDone.Contains(r));

    /// A gap starts when every role's process has exited after done (gaps count from 1) and ends when one restarts.
    private void UpdateGap()
    {
        if (!inGap && roles.All(r => r.ExitedAt != null))
        {
            inGap = true;
            gaps++;
            gapStartedAt = Clock.UtcNow;
        }
        else if (inGap && roles.Any(r => r.ExitedAt == null))
        {
            inGap = false;
            gapStartedAt = null;
        }
    }

    /// True when the server has logged its "last player left" save since a role last played: only then has it seen the
    /// gap's last player leave, so a stop keeps that save and a kill can be judged.
    private bool GapLeaveSaved()
    {
        for (var i = commandLogLines.Count - 1; i >= logMarkAtPlaying; i--)
        {
            var saved = KillSafe.LastSaved(new[] { commandLogLines[i] });
            if (saved is { } s) return s.Trigger == "last player left";
        }

        return false;
    }

    /// True while a server restart of the current gap is due or running: no instance starts before it.
    private bool GapServerRestartPending() =>
        inGap && plan != null && plan.Actions.OfType<RestartServerInGap>().Any(s =>
            s.Gap == gaps && !actionsDone.Contains(s));

    /// R-FID1: tells the roles that the server's faction list exists, which opens B's forged moves (FactionListCheck.GateOpen). B's
    /// own timers cannot do it: a B that joins late finds them past already, and its forgeries would reach a server whose
    /// console join points (they run in this loop) have not given it a list yet.
    private void OpenFactionListGate()
    {
        if (plan?.FactionList == null || factionListGateOpened) return;
        if (!FactionListCheck.GateOpen(factionListLines, clockSeen ? clockValue : null, joinPointsSentAt)) return;
        factionListGateOpened = true;
        foreach (var role in roles)
            if (role.Process != null && !role.Process.Child.HasExited)
                role.Process.Signal(FactionListCheck.GateSignal);
        Say($"faction list gate open at clock {clockValue}");
    }

    /// A plan that rejoins B from its console join point (JoinPointBeforeRejoin) gets the role signal `joinpoint-done` once the
    /// server's log shows that join point completed (JoinOrderCheck.Done), for a `rejoin` step that waits on it (dlc-qctx3).
    private void OpenJoinPointSignal()
    {
        if (plan is not { JoinPointBeforeRejoin: true } || joinPointSignalled || !JoinOrderCheck.Done(joinOrder)) return;
        joinPointSignalled = true;
        foreach (var role in roles)
            if (role.Process != null && !role.Process.Child.HasExited)
                role.Process.Signal(JoinOrderCheck.DoneSignal);
        Say($"join point done signal at clock {clockValue}");
    }

    /// Runs the actions that are due. False when an action ended the run.
    private bool HandleActions()
    {
        if (plan == null) return true;
        UpdateGap();
        foreach (var action in plan.Actions)
        {
            if (actionsDone.Contains(action)) continue;
            switch (action)
            {
                case ConsoleAt console when clockSeen && clockValue >= console.Tick:
                    actionsDone.Add(action);
                    try
                    {
                        server!.Send(console.Command);
                    }
                    catch (Exception e) when (e is IOException or InvalidOperationException)
                    {
                        continue;
                    }

                    if (plan.JoinPointBeforeRejoin && console.Command == "joinpoint") joinOrder.Add(JoinOrderCheck.Sent);
                    if (plan.FactionList != null && console.Command == "joinpoint" && plan.Actions.OfType<ConsoleAt>()
                            .Where(c => c.Command == "joinpoint").All(actionsDone.Contains))
                        joinPointsSentAt = clockValue;
                    Say($"console {console.Command} for tick {console.Tick} at clock {clockValue}");
                    // The rig held the action until every role played (a slow b), so the row's timeline is void: a late-start finding.
                    if (LateStartGuard.ActionIsLate(console.Command, console.Tick, clockValue))
                        lateActions.Add(LateStartGuard.ActionText(console.Command, console.Tick, clockValue));
                    break;
                case ConsoleAfterEvent after when eventFirstRead.TryGetValue((after.Role, after.Event), out var first)
                                                  && Clock.UtcNow - first >= TimeSpan.FromSeconds(after.DelaySeconds):
                    // The action counts as done before the send: a send that throws is not retried, as with ConsoleAt.
                    actionsDone.Add(action);
                    try
                    {
                        server!.Send(after.Command);
                    }
                    catch (Exception e) when (e is IOException or InvalidOperationException)
                    {
                        continue;
                    }

                    if (plan.JoinPointBeforeRejoin && after.Command == "joinpoint") joinOrder.Add(JoinOrderCheck.Sent);
                    Say($"console {after.Command} after {after.Role}'s {after.Event}");
                    break;
                case RestartInstanceAfterQuit quit:
                {
                    var role = roles.First(r => r.Role == quit.Role);
                    if (role.Process == null || !role.ExitSeen || !role.Done || role.ExitedAt == null) continue;
                    if (!ReferenceEquals(FirstUndoneRestart(role), quit)
                        || GapServerRestartPending()) continue;
                    var afterExit = quit.AfterExitOf == null
                        ? null
                        : roles.FirstOrDefault(r => r.Role == quit.AfterExitOf);
                    var afterPlaying = quit.AfterPlayingOf == null
                        ? null
                        : roles.FirstOrDefault(r => r.Role == quit.AfterPlayingOf);
                    if (!RestartDue.Of(role.ExitedAt, afterExit?.LastExitAt, afterPlaying?.LastPlayingAt,
                            quit.AfterExitOf != null, quit.AfterPlayingOf != null, quit.DelaySeconds, Clock.UtcNow))
                        continue;
                    actionsDone.Add(action);
                    if (!RestartInstance(role, quit.Plan)) return false;
                    UpdateGap();
                    break;
                }
                case ReloadSettingsAfterMark reload when serverSettings != null &&
                                                         roles.All(r => r.Marks.ContainsKey(reload.Mark)):
                    // As the operator would: edit settings.toml, then reload. Done before the send, as with ConsoleAt.
                    actionsDone.Add(action);
                    serverSettings = serverSettings with { AllowUnsafeActions = reload.AllowUnsafeActions };
                    File.WriteAllText(Path.Combine(serverDir, "settings.toml"),
                        ServerSettingsWriter.Toml(serverSettings), new UTF8Encoding(false));
                    try
                    {
                        server!.Send("reload");
                    }
                    catch (Exception e) when (e is IOException or InvalidOperationException)
                    {
                        continue;
                    }

                    Say($"settings.toml: allowUnsafeActions = {(reload.AllowUnsafeActions ? "true" : "false")}, " +
                        $"then console reload after mark {reload.Mark}");
                    break;
                case RestartServerAfterMark restart when roles.All(r => r.Marks.ContainsKey(restart.Mark)):
                    if (restart.AfterJoinPoint && !JoinOrderCheck.Done(joinOrder) && !joinOrder.Contains(JoinOrderCheck.Aborted))
                    {
                        // The join point of the plan is still being made: a stop now would abort it. Wait for it, within the phase limit.
                        restartWaitSince ??= Clock.UtcNow;
                        if (Clock.UtcNow - restartWaitSince < T.Phase) continue;
                    }

                    // The restart plays the part of B's rejoin for the join point check: the replay must start from a completed join point.
                    if (restart.AfterJoinPoint) joinOrder.Add(JoinOrderCheck.Rejoin);
                    actionsDone.Add(action);
                    if (!RestartServer(true)) return false;
                    break;
                case RestartServerInGap inGapRestart when inGap && gaps == inGapRestart.Gap:
                    // Wait for the server to log the last player's leave, within the phase limit: a refused kill or a
                    // stop that suppresses the save comes only after that wait ran out.
                    if (!GapLeaveSaved() && gapStartedAt is { } began && Clock.UtcNow - began < T.Phase) continue;
                    actionsDone.Add(action);
                    if (!RestartServer(false, inGapRestart.Kill)) return false;
                    break;
            }
        }

        return true;
    }

    private bool RestartInstance(RoleState role, Plan next)
    {
        var harnessDir = RunLayout.HarnessDir(runDir, role.Role);
        role.Processes++;
        var planName = $"plan-{role.Processes.ToString(CultureInfo.InvariantCulture)}.txt";
        var planPath = Path.Combine(harnessDir, planName);
        File.WriteAllText(planPath, PlanText.Format(next), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(harnessDir, "signals.txt"), "");
        role.Process!.Dispose();
        role.Spec = role.Spec! with { PlanPath = planPath, Connect = $"127.0.0.1:{port}" };
        role.Done = false;
        role.Plays = false;
        role.ExitedAt = null;
        role.LatestPlan = next;
        role.ProcessEventsStart = role.Events.Count;
        role.NextPlayingKind = "connect";
        if (!StartRole(role, true)) return false;
        Say($"restart {role.Role} with {planName}");
        return WaitUntil(() => role.Plays, T.Phase,
            $"{role.Role} did not reach playing within {(int)T.Phase.TotalSeconds} s after its restart", role, true);
    }

    /// Restarts the server. With reconnect (a restart while the roles play) every role that has not reported done gets
    /// the reconnect signal and the rig waits for it to play again; in a gap (reconnect false) no role runs and no signal goes out. kill ends the
    /// server process through its handle instead of a stop, and only when KillSafe allows it (G54): a kill it refuses
    /// ends the run stopped.
    private bool RestartServer(bool reconnect, bool kill = false)
    {
        FinalPoll();
        Say($"server {(kill ? "kill" : "restart")} at tick {clockValue}" + (reconnect ? "" : " in gap " + gaps));
        foreach (var role in roles)
        {
            role.Plays = false;
            playSpans.Observe(role.Username, false, epoch, role.PlayTimer, clockValue);
            if (reconnect) role.IgnoreDisconnected = true;
        }

        bool stopped;
        if (kill)
        {
            ReadServer();
            if (!GapLeaveSaved() || !KillSafe.Check(commandLogLines, clockValue))
            {
                var saved = KillSafe.LastSaved(commandLogLines);
                Finish(RigEnd.Stopped, "the kill in the gap was refused: the server's last saved command log " +
                                       (saved is { } last
                                           ? $"is at tick {last.Tick} ({last.Trigger})"
                                           : "is missing") +
                                       $", the last polled clock is {clockValue}");
                return false;
            }

            // The kill ends the old server's epoch; the restart event below opens the next one.
            runEvents.Add(new RunEvent(epoch, clockValue, "kill", "server"));
            server!.Child.Kill();
            var killDeadline = Clock.UtcNow + T.Grace;
            while (!server.Child.HasExited && Clock.UtcNow < killDeadline) Clock.Sleep(T.Loop);
            stopped = server.Child.HasExited;
            if (!stopped)
            {
                Finish(RigEnd.Stopped, $"the killed server did not exit within {(int)T.Grace.TotalSeconds} s");
                return false;
            }
        }
        else stopped = server!.Stop(Clock, T.Grace, T.Loop);

        ReadServer();
        if (!kill && roles.Any(r => r.LatestPlan?.DigestPath != null))
        {
            // G54: a killed server keeps only its last periodic log write, so a repeated timer could compare two
            // histories. A server that exits with a non-zero code left through a failing stop path, which may have
            // cut the log the same way.
            string? why = null;
            if (!stopped) why = $"the server did not stop within {(int)T.Grace.TotalSeconds} s at the restart";
            else if (server.Child.ExitCode is { } code and not 0)
                why = $"the server exited with code {code} at the restart";
            if (why != null)
            {
                Finish(RigEnd.Stopped,
                    why + "; its command log may be cut, so a repeated timer would compare two histories");
                return false;
            }
        }

        server.Dispose();
        commandLogLines.Clear();
        logMarkAtPlaying = 0;
        epoch++;
        var now = Clock.UtcNow;
        loaded = false;
        lastLoadedTick = null;
        block = null;
        awaitingMonitor = false;
        clockSeen = false;
        clockAdvancedAt = null;
        clockSince = now;
        tooFar = "none";
        referenceTick = null;
        referenceChangedAt = now;
        lastPollAt = null;
        try
        {
            server = ServerProcess.Start(ctx.Runner, Path.Combine(buildDir, "server", "Server.exe"), serverDir,
                Path.Combine(serverDir, "server.log"), pids!);
            TrackServer();
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
        {
            Finish(RigEnd.StartFailed, $"could not start the server: {e.Message}");
            return false;
        }

        server.Child.Apply(ctx.Config.Priority, ctx.Config.Affinity);
        var loadLimit = T.Phase > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : T.Phase;
        if (!WaitUntil(() => lastLoadedTick != null, loadLimit,
                "the server did not load within 30 s after the restart", null))
            return false;
        epochsLoaded++;
        clockSince = Clock.UtcNow;
        referenceChangedAt = Clock.UtcNow;
        runEvents.Add(new RunEvent(epoch, lastLoadedTick!.Value, "restart", "server"));

        if (!reconnect) return true;
        // A role that reported done is away (it quit and waits for its own restart action): it gets no signal.
        foreach (var role in roles.Where(r => !r.Done))
        {
            role.Process!.Signal("reconnect");
            if (!WaitUntil(() => role.Plays, T.Phase,
                    $"{role.Role} did not reach playing within {(int)T.Phase.TotalSeconds} s", role, true))
                return false;
        }

        // Every role plays again: tell the plans (a read that must follow the return takes its time from this, not from a fixed timer).
        foreach (var role in roles.Where(r => !r.Done))
            role.Process!.Signal(JoinOrderCheck.ReturnedSignal);
        Say($"returned signal at clock {clockValue}");
        return true;
    }

    // 7. Stop.

    /// One status and syncstats poll, read to its end block (or Poll on the clock).
    private void FinalPoll()
    {
        if (server == null || server.Child.HasExited) return;
        var sentBefore = pollsSent;
        SendPoll();
        if (pollsSent <= sentBefore) return;
        var deadline = Clock.UtcNow + T.Poll;
        while (blocksClosed < pollsSent && Clock.UtcNow < deadline && !server.Child.HasExited)
        {
            ReadServer();
            if (blocksClosed >= pollsSent) break;
            Clock.Sleep(T.Loop);
        }

        ReadServer();
        Timeouts();
        if (block != null) CloseUnparsed();
    }

    /// A63: the owner's game runs, so the run's instances go at once, with no final poll and no grace. The server
    /// writes no registry value and goes too.
    private void StopAtOnce()
    {
        foreach (var role in roles)
            if (role.Process != null && !role.Process.Child.HasExited)
            {
                var child = role.Process.Child;
                child.Kill();
                role.Killed = true;
                Say($"killed {role.Role} pid {child.Id}");
            }

        if (server != null && !server.Child.HasExited)
        {
            var child = server.Child;
            child.Kill();
            Say($"killed the server pid {child.Id}");
        }

        ReadServer();
        ReadRoles();
    }

    private void Stop()
    {
        if (end == RigEnd.OwnersGame)
        {
            StopAtOnce();
            return;
        }

        FinalPoll();

        foreach (var role in roles)
            if (role.Process != null && !role.Process.Child.HasExited)
                role.Process.Signal("end");

        var graceEnd = Clock.UtcNow + T.Grace;
        while (roles.Any(r => r.Process != null && !r.Process.Child.HasExited) && Clock.UtcNow < graceEnd)
        {
            ReadRoles();
            // The owner's game may start while the instances quit: they go at once, as in the loop (A63).
            var foreign = WatchForeignGame();
            if (foreign != null)
            {
                // The run is not a pass any more: A63 ends it inconclusive, whatever the end marks said.
                if (end is RigEnd.ReachedEnd or RigEnd.Paused or RigEnd.Slow or RigEnd.Stopped)
                    Finish(RigEnd.OwnersGame, foreign);
                StopAtOnce();
                return;
            }

            Clock.Sleep(T.Loop);
        }

        server?.Stop(Clock, T.Grace, T.Loop);

        foreach (var role in roles)
            if (role.Process != null && !role.Process.Child.HasExited)
            {
                var child = role.Process.Child;
                child.Kill();
                role.Killed = true;
                Say($"killed {role.Role} pid {child.Id}");
            }

        ReadServer();
        ReadRoles();
    }

    // 8. Verdict.

    private int Conclude(RunRequest request, BuildInfo buildInfo, string versionLine)
    {
        if (runDir.Length == 0) return ExitCodes.Error;
        foreach (var role in roles) ReadDigest(role);
        // A plan failure written after the end mark (the unfinished-hash hookerror) still decides the run.
        if (end == RigEnd.ReachedEnd && planDetail != null) Finish(RigEnd.Plan, planDetail);
        if (end == RigEnd.ReachedEnd) CheckTickSteps();
        CheckpointFacts? checkpoints = null;
        if (request.Checkpoints > 0 || plan?.CheckpointTicks is { Count: > 0 })
            try
            {
                checkpoints = CheckpointFactsOf(request);
            }
            catch (SaveIgnoreException e)
            {
                // No comparison is sound without the list: the run ends as a plan error with its verdict.
                if (end == RigEnd.ReachedEnd) Finish(RigEnd.Plan, $"{SaveIgnoreList.FileName}: {e.Message}");
            }

        var facts = new RunFacts(request.Scenario, request.Mode, startTick, end, endDetail, epochsLoaded,
            roles.Select(r => r.Username).ToList(), polls.ToList(), runEvents.ToList(),
            roles.Select(r => new InstanceFacts(r.Role, r.Mode, r.Events.ToList())).ToList(), serverErrors.ToList(),
            serverLines.ToList(), DigestFactsOrNull(), checkpoints, playSpans.Close(clockValue),
            sampler == null ? null : ResourceSummary.Of(sampler, runStart), worldSizes.ToList(),
            LateActions: lateActions.ToList());
        facts = WithHoldAndFeel(facts);
        facts = WithLink(facts);
        facts = WithHeal(facts, request);
        facts = WithFactionList(facts);
        facts = WithRowChecks(facts);
        LastFacts = facts;
        Say($"end {end}" + (endDetail != null ? " " + endDetail : ""));

        var result = Multiplayer.Harness.Verdict.Decide(facts, ctx.Known);
        if (result.Result == "pass" && plan?.Output != null)
        {
            var failure = WriteSeedOutput(plan.Output, buildInfo, versionLine);
            if (failure != null)
            {
                Say($"seed {plan.Output.Name} failed: {failure}");
                result = result with { Result = "error", Reason = "seed", ExitCode = ExitCodes.Error, Detail = failure };
            }
        }

        if (File.Exists(RunTxt))
        {
            var names = Directory.Exists(serverDir)
                ? Directory.GetFileSystemEntries(serverDir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)
                : Enumerable.Empty<string?>();
            File.AppendAllText(RunTxt, $"serverFiles={string.Join(",", names)}\n");
        }

        IReadOnlyList<string> evidence = Array.Empty<string>();
        if (result.Result != "pass") evidence = Evidence.Collect(runDir);

        var info = new RunInfo(request.Scenario, installed.Sha, buildInfo.Sha, versionLine, request.ModeA,
            request.ModeB, (Clock.UtcNow - runStart).TotalSeconds, evidence, DebugMode: request.DebugMode,
            DevModeA: request.DevMode?.Contains('a') == true, DevModeB: request.DevMode?.Contains('b') == true,
            ModSet: modSet);
        var json = VerdictJson.Write(result, facts, info);
        File.WriteAllText(Path.Combine(runDir, "verdict.json"), json, new UTF8Encoding(false));
        var evidenceDir = Path.Combine(runDir, Evidence.FolderName);
        if (Directory.Exists(evidenceDir))
            File.WriteAllText(Path.Combine(evidenceDir, "verdict.json"), json, new UTF8Encoding(false));

        var reason = result.Reason.Length > 0 ? " " + result.Reason : "";
        Say($"verdict {result.Result}{reason} (exit {result.ExitCode})");
        return result.ExitCode;
    }

    /// Solo sessions plan, Task 10b: a run whose plan names each role's own maps gets the hold check and the feel
    /// figures. The digests are read whole from each role's file, which a restart appends to; a soak of about a million
    /// timers holds about 500,000 lines per role. Each line is cut to its timer and map ticks as it is read
    /// (HoldCheck.SlimDigest), which leaves about a third of the level 0 text. The check's parsed lines and per-map
    /// series still hold every timer, so the peak of Conclude falls by less than the text does.
    private RunFacts WithHoldAndFeel(RunFacts facts)
    {
        if (plan?.OwnMaps == null) return facts;
        var digests = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var (role, rolePlan) in new[] { ("a", plan.PlanA), ("b", plan.PlanB) })
            if (rolePlan.DigestPath != null && File.Exists(rolePlan.DigestPath))
                digests[role] = ReadLinesShared(rolePlan.DigestPath, HoldCheck.SlimDigest);
        var events = roles.ToDictionary(r => r.Role, r => (IReadOnlyList<HarnessEvent>)r.Events.ToList());
        var speedSteps = new Dictionary<string, IReadOnlyList<int>>();
        foreach (var role in new[] { "a", "b" })
        {
            var plans = new List<Plan> { role == "a" ? plan.PlanA : plan.PlanB };
            plans.AddRange(plan.Actions.OfType<RestartInstanceAfterQuit>().Where(r => r.Role == role)
                .Select(r => r.Plan));
            speedSteps[role] = HoldCheck.SpeedTimers(plans, events.GetValueOrDefault(role) ?? [],
                plan.OwnMaps.GetValueOrDefault(role) ?? []);
        }

        var lines = serverLines.Concat(offlineLines).ToList();
        var planEnd = plan.EndTick + StartShift.StartOf(plan.Name, seedInfo);
        var hold = HoldCheck.Of(new HoldFacts(digests, lines, events, plan.OwnMaps, speedSteps, planEnd,
            plan.HeldHashes ?? [], (role, tick) => ReadShaOf(role, tick)));
        var feel = FeelMetrics.Of(new FeelFacts(events, lines, worldSizes.ToList(), facts.Resources,
            timedServerLines.ToList(), runStart));
        var soak = SoakHours.Wanted(plan.Name) ? SoakHours.Of(feel, facts.Resources, worldSizes.ToList()) : null;
        if (soak != null) WriteSoakHours(soak);
        return facts with { Hold = hold, Feel = feel, Soak = soak };
    }

    /// Visit link plan, Task 25a: a run whose plans hold a link-read step gets the link checks over each role's events,
    /// the names its plans (and its restarts' plans) planned and the scenario's expectations.
    /// The drift healing oracle (HealCheck): R-HEAL1 for a heal row, the off switch for fault-count and fault-trace on a
    /// Log row whose server knows the [desync] table (the rig then wrote heal = false). A run that ended before the heal
    /// (a crash, a plan error) gets the same judgement, whose violations explain what is missing; the verdict reads the
    /// end first when it is an error.
    private RunFacts WithHeal(RunFacts facts, RunRequest request)
    {
        if (plan == null || roles.Length < 2) return facts;
        var off = plan.Heal == HealKind.None && request.Mode == StandaloneDesyncCheck.Log && desyncTableKnown &&
                  request.Scenario is "fault-count" or "fault-trace";
        if (plan.Heal == HealKind.None && !off) return facts;

        var a = roles.Single(r => r.Role == "a");
        var b = roles.Single(r => r.Role == "b");
        // The faults of the plan as the shifted steps hold them (a seed that starts late shifts every timer). A heal row's
        // faults are relative to B's join, so the timers B wrote with the fault events decide (HealCheck.FaultTimersOf).
        var faultNumbers = plan.PlanB.Steps.Where(s => s.Verb == "fault-count").Select(s => s.Condition.Number).Order().ToList();
        var faultTimers = HealCheck.FaultTimersOf(b.Events.ToList(), faultNumbers);
        var healFacts = new HealFacts(healLines.ToList(), a.Username, b.Username, a.Events.ToList(), b.Events.ToList(),
            ReadWhole(plan.PlanA.DigestPath), ReadWhole(plan.PlanB.DigestPath), polls.ToList(),
            ReadWhole(Path.Combine(serverDir, "status.json")), faultTimers.First, faultTimers.Second);
        var result = off ? HealCheck.JudgeOff(healFacts)
            : plan.Heal == HealKind.Twice ? HealCheck.JudgeTwice(healFacts) : HealCheck.Judge(healFacts);
        return facts with { Heal = result };
    }

    // The text of a file another process wrote, null when it is absent or cannot be read.
    private static string? ReadWhole(string? path)
    {
        if (path == null || !File.Exists(path)) return null;
        try
        {
            return string.Join("\n", ReadLinesShared(path));
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// R-FID1: the server's lines about the world's faction list, judged once at the end of the run (FactionListCheck). A plan
    /// with no expectation gets none, and the result names how many lines it read, so a run that read nothing is no pass.
    private RunFacts WithFactionList(RunFacts facts) =>
        plan?.FactionList is { } expect
            ? facts with
            {
                ServerLog = FactionListCheck.Check(factionListLines.ToList(), expect,
                    FactionListCheck.SkippedLegs(facts.Instances.FirstOrDefault(i => i.Role == "b")?.Events ?? []))
            }
            : facts;

    /// The checks of the viewer rows: the cross-role comparison of the raw readings (ViewerAgreeCheck) and the proof that B's rejoin
    /// came after the plan's join point had completed (JoinOrderCheck). A plan that asks for neither gets neither.
    private RunFacts WithRowChecks(RunFacts facts)
    {
        if (plan is { ViewerAgree: true })
        {
            var a = facts.Instances.FirstOrDefault(i => i.Role == "a");
            var b = facts.Instances.FirstOrDefault(i => i.Role == "b");
            if (a != null && b != null)
                facts = facts with { ViewerAgree = ViewerAgreeCheck.Check(a.Events, b.Events) };
        }

        if (plan is { JoinPointBeforeRejoin: true })
            facts = facts with { JoinOrder = new JoinOrderResult(JoinOrderCheck.Problem(joinOrder)) };
        if (plan is { ViewRestores: > 0 } && facts.Instances.FirstOrDefault(i => i.Role == "b") is { } bInstance)
            facts = facts with { ViewRestore = ViewRestoreCheck.Check(bInstance.Events, plan.ViewRestores, PresenceRows.IsLate(plan.Name)) };
        return facts;
    }

    private RunFacts WithLink(RunFacts facts)
    {
        if (plan == null) return facts;
        var (plannedA, plannedB) = VisitLinkCheck.PlannedNames(plan);
        if (plannedA.Count == 0 && plannedB.Count == 0 && plan.LinkExpects == null) return facts;
        var byRole = roles.ToDictionary(r => r.Role, r => (IReadOnlyList<HarnessEvent>)r.Events.ToList());
        var link = VisitLinkCheck.Check(new LinkFacts(byRole.GetValueOrDefault("a") ?? [],
            byRole.GetValueOrDefault("b") ?? [], plannedA, plannedB, plan.LinkExpects ?? [], plan.LinkSeries,
            timeControlLines.ToList(), plan.AbsentServerLines));
        return facts with { Link = link };
    }

    private IReadOnlyList<KeyValuePair<string, string>>? ReadShaOf(string role, int tick)
    {
        var path = Path.Combine(RunLayout.HarnessDir(runDir, role), SaveFiles.Sha(tick));
        return File.Exists(path) ? SaveElements.ReadSha(File.ReadAllText(path)) : null;
    }

    /// Reads a file another process may append to. A slim function keeps only the part of each line the caller reads,
    /// so a soak's digests do not sit whole in memory (the bound of Task 12's soak row).
    private static List<string> ReadLinesShared(string path,
        Func<IEnumerable<string>, IEnumerable<string>>? slim = null)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        IEnumerable<string> Raw()
        {
            while (reader.ReadLine() is { } line) yield return line;
        }

        return (slim == null ? Raw() : slim(Raw())).ToList();
    }

    private void WriteSoakHours(SoakTable table)
    {
        try
        {
            File.WriteAllLines(Path.Combine(runDir, "soak-hours.txt"), SoakHours.Format(table),
                new UTF8Encoding(false));
        }
        catch (IOException)
        {
            // The text is a convenience; verdict.json carries the same table.
        }
    }

    /// The two-colony seed of a passing second-colony run (Task 11). Null when written, else the failure.
    private string? WriteSeedOutput(SeedOutput output, BuildInfo buildInfo, string versionLine)
    {
        var colony = roles.Where(r => r.Role == "b").SelectMany(r => r.Events).FirstOrDefault(e => e.Name == "colony");
        if (colony == null) return "b wrote no colony event";
        if (!int.TryParse(colony.Get("faction"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var faction)
            || !int.TryParse(colony.Get("map"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var map)
            || !int.TryParse(colony.Get("timer"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var timer))
            return "b's colony event has no faction, map and timer";

        var completed = false;
        foreach (var line in serverLines)
        {
            if (!line.StartsWith(JoinPointDonePrefix, StringComparison.Ordinal)) continue;
            var number = new string(line.Substring(JoinPointDonePrefix.Length).TakeWhile(char.IsDigit).ToArray());
            if (int.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var at) && at >= timer)
                completed = true;
        }

        if (!completed) return $"no join point completed after the colony (tick {timer})";
        if (seedInfo.MapIds.Count == 0) return "the input seed holds no map save";

        // A run that makes a seed stores it at its last timer (ruling A96 d), so the seed starts where the run ended.
        if (plan != null && SeedGeneration.MakesSeed(plan.Name) &&
            SeedGeneration.Refusal(plan.EndTick, SavedExport.StoredTick(Path.Combine(serverDir, "Saved")),
                SeedGeneration.LastJoinPointTick(serverLines)) is { } generation)
            return generation;

        var target = Layout.SeedZip(output.Name);
        var placed = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var export = SavedExport.ToReplayZip(Path.Combine(serverDir, "Saved"), target,
                new[] { new SeedColony(seedInfo.HostFactionId, seedInfo.MapIds[0]), new SeedColony(faction, map) });
            placed = true;

            // The printed tick of a completed join point is the clock at the end of its upload, which can lie after the
            // snapshot, so the export itself must hold the colony.
            if (export.Tick < timer)
                return RemoveSeed(output.Name, $"the export holds tick {export.Tick}, before the colony (tick {timer})");
            var info = SeedInfo.FromZip(output.Name, target);
            if (!info.MapIds.Contains(map))
                return RemoveSeed(output.Name,
                    $"the export holds maps {string.Join(",", info.MapIds)} and lacks the colony's map {map}");
            File.WriteAllText(Layout.SeedText(output.Name),
                SeedCommand.ExportedSeedText(output.Name, output.From, buildInfo, versionLine, info,
                    Path.GetFileName(runDir), Clock.UtcNow), new UTF8Encoding(false));
        }
        catch (Exception e) when (e is SavedExportException or IOException or InvalidDataException
                                      or InvalidOperationException or UnauthorizedAccessException)
        {
            return placed ? RemoveSeed(output.Name, e.Message) : e.Message;
        }

        Say($"seed {output.Name} written: {target}");
        return null;
    }

    /// A failure after the zip was placed leaves no seed: the zip and its seed.txt go, the replaced seed's too.
    private string RemoveSeed(string name, string failure)
    {
        foreach (var path in new[] { Layout.SeedZip(name), Layout.SeedText(name) })
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }

        return failure;
    }

    /// A tick step that no step or skip event names, in a run that reached its end, ends the run as a plan error.
    private void CheckTickSteps()
    {
        foreach (var role in roles)
        {
            if (role.LatestPlan == null || !role.Marks.TryGetValue("end", out var endTimer)) continue;
            var events = role.Events.Skip(role.ProcessEventsStart).ToList();
            var unrun = PlanCheck.UnrunTickSteps(role.LatestPlan, events, endTimer);
            if (unrun.Count == 0) continue;
            Finish(RigEnd.Plan,
                $"{role.Role} never ran tick step {unrun[0].Index} ({unrun[0].Verb} at tick {unrun[0].Tick})");
            return;
        }
    }

    /// G62: every scheduled tick whose save-<t>.sha one side holds is an item; a tick neither side holds was never
    /// reached and is left out.
    private CheckpointFacts CheckpointFactsOf(RunRequest request)
    {
        var ignore = SaveIgnoreList.Load(Path.Combine(ctx.ExeDir, SaveIgnoreList.FileName));
        var items = new List<CheckpointItem>();
        foreach (var tick in Scenarios.CheckpointTimers(request.Scenario, seedInfo, request.Checkpoints, request.Ticks,
                     plan?.CheckpointTicks))
            if (SaveHashes.CompareAt(RunLayout.HarnessDir(runDir, "a"), RunLayout.HarnessDir(runDir, "b"), tick,
                    ignore) is { } item)
                items.Add(item);

        return new CheckpointFacts(CheckpointTrust.IsTrusted(Layout, installed.Sha), items);
    }

    private DigestFacts? DigestFactsOrNull()
    {
        var onA = plan?.PlanA.DigestPath != null;
        var onB = plan?.PlanB.DigestPath != null;
        if (!onA && !onB) return null;
        return new DigestFacts(onA, onB, plan!.PlanA.Sample, plan.PlanB.Sample, comparer.Summary());
    }

    private void Say(string text) => ctx.Out.WriteLine($"[{Clock.LocalNow:HH:mm:ss}] {text}");
}

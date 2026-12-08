using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using Multiplayer.Common;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// The run verb: mp-harness run <scenario> [options] (spec 3.3, G34).
public static class RunCommand
{
    private static readonly (string Flag, string Slice)[] SliceFlags =
        { ("fuzz", "S2") };

    private static readonly string[] KnownFlags =
        { "windowed", "mixed", "password", "no-digest", "debugmode", "fuzz", "force", "trade", "solo", "exclusive" };

    // The options of solo-cycles, and the settings of the solo scenarios (solo sessions plan, Task 11).
    private static readonly string[] SoloCyclesOptions =
        { "cycles", "stretch", "gap", "restart-every", "kill-every", "idle-gap" };

    private static readonly string[] SoloSettingOptions = { "factions", "hold", "autosave" };

    private static bool IsKnownCulture(string name) =>
        name.Length > 0 && CultureInfo.GetCultures(CultureTypes.AllCultures)
            .Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    private static string Usage() =>
        "usage: mp-harness run <scenario> [--ticks N] [--speed 1|2|3] [--mode Log|Report] [--seed <name>] " +
        "[--build <sha>] [--exclusive] [--modset <name>] [--server-autosave M] [--culture-b <name>] [--desync-table auto|on|off] " +
        "[--sample K] [--no-digest] [--checkpoints K] [--windowed|--mixed] [--password] [--out-seed <name>] [--force] " +
        "[--devmode a|b|ab] [--debugmode] [--save-seed <name>] [--root <dir>]\n" +
        "solo scenarios: [--cycles C] [--stretch S] [--gap G] [--restart-every R] [--kill-every K] [--idle-gap M@g] " +
        "[--factions Remember|Owned] [--hold on|off] [--autosave day|off|N] [--trade] [--solo] [--speed-b 1|2|3]\n" +
        "second-colony also takes [--scenario <def>] [--ideo <preset> [--structure <meme|random>]] " +
        "[--cancel-first <def>] [--map-size 200|225|250]\n" +
        $"scenarios: {string.Join(", ", Scenarios.AllNames)}, {ReplayTwice.Name}, {HostedRun.Name}";

    /// The solo options of a run: refused on a scenario they do not belong to, null for a scenario without them (the
    /// solo and pair scenarios, and pods-usable under --solo, carry them). failure holds the exit code of a refusal.
    private static SoloOptions? SoloOptionsOf(HarnessArgs args, string scenario, TextWriter output, out int? failure)
    {
        failure = null;
        foreach (var option in SoloCyclesOptions)
            if (args.Option(option) != null && scenario != SoloScenarios.Name)
            {
                failure = UsageError(output, $"--{option} belongs to solo-cycles");
                return null;
            }

        if (args.Flag("trade"))
        {
            failure = UsageError(output, scenario != SoloScenarios.Name
                ? "--trade belongs to solo-cycles"
                : "--trade needs the economy rows of the solo plan (Task 11b)");
            return null;
        }

        if (args.Flag("solo") && scenario != "pods-usable")
        {
            failure = UsageError(output, "--solo belongs to pods-usable and caravan-delivery");
            return null;
        }

        var podsSolo = scenario == "pods-usable" && args.Flag("solo");
        if (args.Option("speed-b") != null && !podsSolo)
        {
            failure = UsageError(output,
                scenario != "pods-usable" ? "--speed-b belongs to pods-usable" : "--speed-b needs --solo");
            return null;
        }

        var soloScenario = Scenarios.SoloNames.Contains(scenario);
        foreach (var option in SoloSettingOptions)
            if (args.Option(option) != null && !soloScenario && !podsSolo)
            {
                failure = UsageError(output, scenario == "pods-usable"
                    ? $"--{option} needs --solo"
                    : $"--{option} belongs to the solo and pair scenarios and pods-usable --solo");
                return null;
            }

        if (!soloScenario && !podsSolo) return null;

        var hold = args.Option("hold");
        if (hold != null && hold is not ("on" or "off"))
        {
            failure = UsageError(output, "--hold needs on or off");
            return null;
        }

        IReadOnlyList<IdleGap>? idleGaps = null;
        if (args.Option("idle-gap") is { } idle)
        {
            idleGaps = SoloOptions.ParseIdleGaps(idle);
            if (idleGaps == null)
            {
                failure = UsageError(output, $"--idle-gap needs <minutes>@<gap>, got '{idle}'");
                return null;
            }
        }

        var defaults = new SoloOptions();
        var solo = new SoloOptions(args.IntOption("cycles", defaults.Cycles),
            args.IntOption("stretch", defaults.Stretch), args.IntOption("gap", defaults.GapSeconds),
            args.IntOption("restart-every", defaults.RestartEvery), args.IntOption("kill-every", defaults.KillEvery),
            idleGaps, args.Option("factions") ?? defaults.Factions, hold != "off", args.Option("autosave"), false,
            args.Option("speed-b") == null ? null : args.IntOption("speed-b", 0));
        if (solo.Refusal() is { } refusal)
        {
            failure = UsageError(output, refusal);
            return null;
        }

        return solo;
    }

    /// Whether the rig request carries the debug game mode: the flag, for every scenario but hosted.
    public static bool RigDebugMode(HarnessArgs args, bool hosted) => args.Flag("debugmode") && !hosted;

    public static int Execute(HarnessArgs args, TextWriter output) => Execute(args, output, null);

    /// <summary>`inspect` is a test seam: when given, the request that would start is handed to it and the run ends
    /// there with exit 0, before the check for Windows.</summary>
    public static int Execute(HarnessArgs args, TextWriter output, Action<RunRequest>? inspect)
    {
        foreach (var (flag, slice) in SliceFlags)
            if (args.Flag(flag))
            {
                output.WriteLine($"--{flag} belongs to slice {slice}");
                return ExitCodes.Error;
            }

        var unknown = args.UnknownFlags(KnownFlags);
        if (unknown.Count > 0)
            return UsageError(output, $"unknown flag: --{unknown[0]}");
        if (args.Positional.Count != 1)
            return UsageError(output, "run needs one scenario");
        var scenario = args.Positional[0];
        if (!Scenarios.AllNames.Contains(scenario) && scenario != ReplayTwice.Name && scenario != HostedRun.Name)
            return UsageError(output, $"unknown scenario: {scenario}");
        var hosted = scenario == HostedRun.Name;
        if (args.Flag("windowed") && args.Flag("mixed"))
            return UsageError(output, "--windowed and --mixed exclude each other");

        var solo = SoloOptionsOf(args, scenario, output, out var soloFailure);
        if (soloFailure != null) return soloFailure.Value;

        if (scenario == SoloScenarios.Name && args.Option("ticks") != null)
            return UsageError(output,
                "--ticks does not apply to solo-cycles: the run's length follows --cycles and --stretch");
        var ticks = scenario == SoloScenarios.Name
            ? solo!.Ticks
            : args.IntOption("ticks", Scenarios.DefaultTicks(scenario));
        var speed = args.IntOption("speed", 3);
        if (ticks < 1) return UsageError(output, "--ticks needs a positive number");
        if (speed < 1 || speed > 3) return UsageError(output, "--speed needs 1, 2 or 3");
        if (Scenarios.TicksRefusal(scenario, ticks) is { } ticksRefusal) return UsageError(output, ticksRefusal);

        var sample = args.IntOption("sample", 600);
        if (sample < 1) return UsageError(output, "--sample needs a positive number");
        var checkpoints = args.IntOption("checkpoints", Scenarios.DefaultCheckpoints(scenario));
        if (args.Option("checkpoints") != null && checkpoints < 1)
            return UsageError(output, "--checkpoints needs a positive number");
        var digest = !args.Flag("no-digest");
        if (checkpoints > 0 && !Scenarios.TakesCheckpointsFlag(scenario))
            return UsageError(output, $"--checkpoints does not apply to {scenario}");
        if (!digest && scenario is "aa" or "hook-one-sided" or "fault-state")
            return UsageError(output, $"--no-digest does not apply to {scenario}");
        if (scenario == "fault-state" && Scenarios.FaultStateSampleRefusal(ticks, sample) is { } sampleRefusal)
            return UsageError(output, sampleRefusal);
        if (scenario == ReplayTwice.Name)
            foreach (var option in new[] { "sample", "checkpoints" })
                if (args.Option(option) != null)
                    return UsageError(output, $"--{option} does not apply to {scenario}");
        if (scenario == ReplayTwice.Name && !digest)
            return UsageError(output, $"--no-digest does not apply to {scenario}");

        var mode = StandaloneDesyncCheck.Report;
        var modeText = args.Option("mode");
        if (modeText != null && !Enum.TryParse(modeText, true, out mode) || mode == StandaloneDesyncCheck.Off)
            return UsageError(output, "--mode needs Log or Report");
        if (HealCheck.ModeRefusal(scenario, mode) is { } healRefusal)
            return UsageError(output, healRefusal);

        // Whether the build's server knows the [desync] table: auto scans the build, on and off state the answer.
        var desyncTableText = args.Option("desync-table");
        if (desyncTableText != null && (hosted || scenario == ReplayTwice.Name))
            return UsageError(output, "--desync-table applies to rig scenarios");
        if (!ServerBuildProbe.TryParseChoice(desyncTableText, out var desyncTable))
            return UsageError(output, "--desync-table needs auto, on or off");

        var devMode = args.Option("devmode");
        if (devMode != null && (hosted || scenario == ReplayTwice.Name))
            return UsageError(output, "--devmode applies to rig scenarios");
        if (args.Option("build") != null && (hosted || scenario == ReplayTwice.Name))
            return UsageError(output, "--build applies to rig scenarios");
        // Item 8a: the server's [history] autosaveMinutes. The rig writes it into the server's settings.toml.
        var serverAutosaveSet = args.Option("server-autosave") != null;
        if (serverAutosaveSet && (hosted || scenario == ReplayTwice.Name))
            return UsageError(output, "--server-autosave applies to rig scenarios");
        var serverAutosave = args.IntOption("server-autosave", 0);
        if (serverAutosaveSet && serverAutosave is < 1 or > ServerAutosave.MaxMinutes)
            return UsageError(output, $"--server-autosave needs 1 to {ServerAutosave.MaxMinutes} minutes");
        // The culture of instance B (-mpculture), for the rig's culture rows.
        var cultureB = args.Option("culture-b");
        if (cultureB != null && (hosted || scenario == ReplayTwice.Name))
            return UsageError(output, "--culture-b applies to rig scenarios");
        if (cultureB != null && !IsKnownCulture(cultureB))
            return UsageError(output, "--culture-b needs a culture name such as de-DE");
        if (devMode != null && devMode is not ("a" or "b" or "ab"))
            return UsageError(output, "--devmode needs a, b or ab");
        var economy = ExchangeScenarios.Names.Contains(scenario);
        var visit = VisitScenarios.Names.Contains(scenario);
        if (args.Flag("debugmode") && !hosted && !economy && !visit && !Scenarios.NeedsDebugMode(scenario))
            return UsageError(output,
                "--debugmode applies to hosted and the economy scenarios and cable-first-use and the visit link's");
        // Scenarios.NeedsDebugMode covers the economy scenarios that need it, the visit link's and cable-first-use.
        if (Scenarios.NeedsDebugMode(scenario) && !args.Flag("debugmode"))
            return UsageError(output, $"{scenario} needs --debugmode");
        var modSetName = args.Option("modset");
        if (modSetName != null && scenario == ReplayTwice.Name)
            return UsageError(output, "--modset applies to rig and hosted scenarios");
        if (modSetName != null && !RunLayout.IsPlainName(modSetName))
            return UsageError(output, $"--modset needs a plain name, got '{modSetName}'");
        CreateFactionArgs? create = null;
        if (CreateFactionArgs.Options.Any(o => args.Option(o) != null))
        {
            if (scenario != "second-colony")
                return UsageError(output,
                    $"{string.Join(", ", CreateFactionArgs.Options.Select(o => "--" + o))} belong to second-colony");
            var createArgs = new List<string> { Scenarios.ColonyBName };
            foreach (var option in CreateFactionArgs.Options)
                if (args.Option(option) is { } value)
                    createArgs.AddRange(new[] { "--" + option, value });
            if (CreateFactionArgs.Check(createArgs) is { } createRefusal)
                return UsageError(output, createRefusal);
            create = CreateFactionArgs.Parse(createArgs);
        }
        var saveSeed = args.Option("save-seed");
        if (modSetName != null && (saveSeed != null || scenario == "second-colony"))
            return UsageError(output, "a seed written under --modset would hold the set's content and carry no record " +
                                      "of it: run without --modset to write a seed");
        if (saveSeed != null && !hosted)
            return UsageError(output, "--save-seed belongs to hosted");
        if (saveSeed != null && !RunLayout.IsPlainName(saveSeed))
            return UsageError(output, $"--save-seed needs a plain name, got '{saveSeed}'");
        if (hosted)
            foreach (var option in new[] { "checkpoints", "mode" })
                if (args.Option(option) != null)
                    return UsageError(output, $"--{option} does not apply to hosted");
        var launchA = args.Flag("windowed") || args.Flag("mixed") ? LaunchMode.Windowed : LaunchMode.Batch;
        var launchB = args.Flag("windowed") ? LaunchMode.Windowed : LaunchMode.Batch;
        if ((VisitScenarios.ModeRefusal(scenario, launchA, launchB)
                ?? DlcScenarios.ModeRefusal(scenario, launchA, launchB)
                ?? DlcRowsScenarios.ModeRefusal(scenario, launchA, launchB)
                ?? PresenceRows.ModeRefusal(scenario, launchA, launchB)
                ?? SitterScenarios.ModeRefusal(scenario, launchA, launchB)) is { } modeRefusal)
            return UsageError(output, modeRefusal);
        if (economy || visit || WorldNewsScenarios.Names.Contains(scenario) || DlcScenarios.Names.Contains(scenario))
        {
            if (checkpoints > 0)
                return UsageError(output, $"--checkpoints does not apply to {scenario}");
            if (devMode != null)
                return UsageError(output, $"--devmode does not apply to {scenario}");
        }
        if (Scenarios.SoloNames.Contains(scenario) && devMode != null)
            return UsageError(output, $"--devmode does not apply to {scenario}");
        if (hosted && args.Flag("password"))
            return UsageError(output, "--password does not apply to hosted");

        var seed = args.Option("seed") ?? DlcScenarios.DefaultSeed(scenario) ?? DlcRowsScenarios.SeedOf(scenario) ?? MapGenDialsScenarios.SeedOf(scenario) ?? "plain";
        if (!RunLayout.IsPlainName(seed))
            return UsageError(output, $"--seed needs a plain name, got '{seed}'");

        var outSeed = args.Option("out-seed") ?? "two-colony";
        if (args.Option("out-seed") != null && scenario != "second-colony")
            return UsageError(output, "--out-seed belongs to second-colony");
        if (!RunLayout.IsPlainName(outSeed))
            return UsageError(output, $"--out-seed needs a plain name, got '{outSeed}'");

        var layout = new RunLayout(args.Root);
        var seedZip = layout.SeedZip(seed);
        if (File.Exists(seedZip))
        {
            SeedInfo info;
            try
            {
                info = SeedInfo.FromZip(seed, seedZip);
            }
            catch (Exception e) when (e is InvalidDataException or InvalidOperationException or IOException
                                          or UnauthorizedAccessException)
            {
                output.WriteLine($"seed {seed}: {e.Message}");
                return ExitCodes.Error;
            }

            if (Scenarios.Refusal(scenario, info, solo != null) is { } refusal)
            {
                output.WriteLine(refusal);
                return ExitCodes.Error;
            }

            SeedFacts? facts = null;
            try
            {
                if (File.Exists(layout.SeedFacts(seed))) facts = SeedFacts.Read(layout.SeedFacts(seed));
            }
            catch (InvalidDataException e)
            {
                output.WriteLine(e.Message);
                return ExitCodes.Error;
            }

            if (Scenarios.FactsRefusal(scenario, info, facts) is { } factsRefusal)
            {
                output.WriteLine(factsRefusal);
                return ExitCodes.Error;
            }

            // econ-seed-b names its output seed from the source seed's info, so this check needs the block.
            if (scenario == "econ-seed-b" && !args.Flag("force")
                && File.Exists(layout.SeedZip(ExchangeScenarios.OutputSeedName(info))))
            {
                var written = ExchangeScenarios.OutputSeedName(info);
                output.WriteLine($"seed {written} exists at {layout.SeedZip(written)}: pass --force to replace it");
                return ExitCodes.Error;
            }
        }

        // second-colony names its output seed from --out-seed, so this check holds even when the source seed is absent.
        if (scenario == "second-colony" && !args.Flag("force") && File.Exists(layout.SeedZip(outSeed)))
        {
            output.WriteLine($"seed {outSeed} exists at {layout.SeedZip(outSeed)}: pass --force to replace it");
            return ExitCodes.Error;
        }

        if (hosted && saveSeed != null && !args.Flag("force") && File.Exists(layout.SeedZip(saveSeed)))
        {
            output.WriteLine($"seed {saveSeed} exists at {layout.SeedZip(saveSeed)}: pass --force to replace it");
            return ExitCodes.Error;
        }

        var modeA = args.Flag("windowed") || args.Flag("mixed") ? LaunchMode.Windowed : LaunchMode.Batch;
        var modeB = args.Flag("windowed") ? LaunchMode.Windowed : LaunchMode.Batch;
        var request = new RunRequest(scenario, seed, ticks, speed, mode, modeA, modeB, args.Flag("password"),
            sample, digest, outSeed, checkpoints, devMode, RigDebugMode(args, hosted), solo);
        var hostedRequest = new HostedRequest(seed, ticks, speed, sample, digest, args.Flag("debugmode"), saveSeed,
            args.Flag("force"), modeA, modeB, modSetName);
        // Two runs at once (design-parallel-rig.md): the build the run must find installed, and the exclusive slot.
        request = request with
        {
            Build = args.Option("build"), Exclusive = args.Flag("exclusive"), ModSet = modSetName, Create = create,
            ServerAutosaveMinutes = serverAutosave, CultureB = cultureB, DesyncTable = desyncTable
        };

        if (inspect != null)
        {
            inspect(request);
            return ExitCodes.Pass;
        }

        if (!OperatingSystem.IsWindows())
        {
            output.WriteLine("run needs Windows");
            return ExitCodes.Error;
        }

        return RunOnWindows(args, output, request, hostedRequest);
    }

    [SupportedOSPlatform("windows")]
    private static int RunOnWindows(HarnessArgs args, TextWriter output, RunRequest request, HostedRequest hosted)
    {
        var context = BuildContext(args, output, out var failure);
        if (context == null) return failure;
        if (request.Scenario == HostedRun.Name) return HostedRun.Run(context, hosted);
        return request.Scenario == ReplayTwice.Name
            ? ReplayTwice.Run(context, request)
            : new Rig(context).Run(request);
    }

    /// The real context of a run or a seed: null, with the exit code in failure, when the configuration is missing.
    [SupportedOSPlatform("windows")]
    internal static RigContext? BuildContext(HarnessArgs args, TextWriter output, out int failure)
    {
        failure = ExitCodes.Pass;
        var layout = new RunLayout(args.Root);
        HarnessConfig? config;
        try
        {
            config = HarnessConfig.Load(layout.ConfigPath);
        }
        catch (HarnessConfigException e)
        {
            output.WriteLine($"harness.toml: {e.Message}");
            failure = ExitCodes.Error;
            return null;
        }

        if (config == null)
        {
            output.WriteLine($"refused: harness.toml is missing at {layout.ConfigPath}");
            failure = ExitCodes.Refused;
            return null;
        }

        var exeDir = AppContext.BaseDirectory;
        KnownErrors known;
        try
        {
            known = KnownErrors.Load(Path.Combine(exeDir, KnownErrors.FileName));
        }
        catch (Exception e) when (e is KnownErrorsException or IOException)
        {
            output.WriteLine($"cannot read {KnownErrors.FileName}: {e.Message}");
            failure = ExitCodes.Error;
            return null;
        }

        return new RigContext(layout, config, new ProcessRunner(), new SystemProcessTable(),
            new WindowsUnityPrefsStore(Guard.UnityKey), known, output, RigTimings.Default, new SystemClock(),
            PortFree, exeDir, new SystemProcessStats(), FreeBytesOf);
    }

    /// The free bytes on the drive of a path (SoakLimits); the largest value when the drive cannot be read, so an
    /// unreadable drive does not stop a run.
    private static long FreeBytesOf(string path)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return long.MaxValue;
        }
    }

    /// The seed verb: mp-harness seed <name> [--force] (spec 3.3).
    public static int ExecuteSeed(HarnessArgs args, TextWriter output)
    {
        var unknown = args.UnknownFlags(new[] { "force" });
        if (unknown.Count > 0)
            return SeedUsageError(output, $"unknown flag: --{unknown[0]}");
        if (args.Positional.Count != 1)
            return SeedUsageError(output, "seed needs one name");
        var name = args.Positional[0];
        if (!SeedCommand.Seeds.ContainsKey(name))
            return SeedUsageError(output, $"unknown seed: {name}");
        if (!OperatingSystem.IsWindows())
        {
            output.WriteLine("seed needs Windows");
            return ExitCodes.Error;
        }

        return SeedOnWindows(args, output, name);
    }

    private static int SeedUsageError(TextWriter output, string message)
    {
        output.WriteLine($"usage: mp-harness seed <name> [--force] [--root <dir>]");
        output.WriteLine($"seeds: {string.Join(", ", SeedCommand.Seeds.Keys)}");
        output.WriteLine(message);
        return ExitCodes.Error;
    }

    [SupportedOSPlatform("windows")]
    private static int SeedOnWindows(HarnessArgs args, TextWriter output, string name)
    {
        var context = BuildContext(args, output, out var failure);
        return context == null ? failure : SeedCommand.Run(context, name, args.Flag("force"));
    }

    private static int UsageError(TextWriter output, string message)
    {
        output.WriteLine(Usage());
        output.WriteLine(message);
        return ExitCodes.Error;
    }

    private static bool PortFree(int port)
    {
        try
        {
            using var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}

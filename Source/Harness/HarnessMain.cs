using System.Text;

namespace Multiplayer.Harness;

public static class HarnessMain
{
    public static readonly Dictionary<string, Func<HarnessArgs, TextWriter, int>> Verbs = new()
    {
        ["help"] = (_, output) =>
        {
            output.Write(Usage());
            return ExitCodes.Pass;
        },
        ["clean"] = Clean,
        ["run"] = RunCommand.Execute,
        ["seed"] = RunCommand.ExecuteSeed,
        ["status"] = HarnessStatus.Status,
        ["selftest"] = HarnessStatus.Selftest,
        ["prepare-build"] = HarnessStatus.PrepareBuild,
        ["sleep"] = Sleep,
        ["compare"] = CompareVerb.Execute,
        ["export-seed"] = ExportSeedVerb.Execute,
        ["derive-upgrade-seed"] = UpgradeSeedVerb.Execute,
        ["replay"] = ReplayVerb.Execute,
        ["savediff"] = SaveDiffVerb.Execute,
        ["facts"] = FactsVerb.Execute,
        ["modset"] = ModSetVerb.Execute,
        ["archive-census"] = ArchiveCensusVerb.Execute,
    };

    /// Verbs that exist for the harness itself and stay out of the usage text.
    private static readonly HashSet<string> HiddenVerbs = new() { "sleep" };

    private static readonly Dictionary<string, string> VerbSummaries = new()
    {
        ["help"] = "print this text",
        ["status"] = "print the limits, the game copy, the installed build, the guard and the registry; --baseline records the registry",
        ["selftest"] = "check the registry guard, the process control and the slot locks on this PC (Windows only)",
        ["prepare-build"] = "install a built mod into the game copy: prepare-build <sha>",
        ["run"] = "run a scenario with a server and two game instances: run <scenario> [--ticks N] [--seed name]",
        ["seed"] = "generate a seed replay zip with one game instance: seed <name> [--force]",
        ["compare"] = "compare two digest logs: compare <a> <b>",
        ["export-seed"] = ExportSeedVerb.Usage,
        ["derive-upgrade-seed"] = UpgradeSeedVerb.Usage,
        ["replay"] = ReplayVerb.Usage,
        ["savediff"] = SaveDiffVerb.Usage,
        ["facts"] = FactsVerb.Usage,
        ["modset"] = ModSetVerb.Usage,
        ["archive-census"] = ArchiveCensusVerb.Usage,
        ["clean"] = "end leftover processes of earlier runs; --older <N>d prunes old passing runs",
    };

    /// The hidden verb selftest starts as its child: sleeps the given number of seconds.
    private static int Sleep(HarnessArgs args, TextWriter output)
    {
        var seconds = args.Positional.Count == 1 && int.TryParse(args.Positional[0], out var s) ? s : 0;
        Thread.Sleep(TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 3600)));
        return ExitCodes.Pass;
    }

    /// Refuses with exit 4 while harness.lock is held; otherwise ends the processes listed in every runs\*\pids whose
    /// id, image and start time still match, prunes old passing runs when --older is given, and prints each line.
    private static int Clean(HarnessArgs args, TextWriter output)
    {
        var layout = new RunLayout(args.Root);
        var older = args.Option("older");
        TimeSpan? olderThan = null;
        if (older != null)
        {
            var digits = older.EndsWith("d", StringComparison.OrdinalIgnoreCase) ? older.Substring(0, older.Length - 1) : older;
            if (!int.TryParse(digits, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var days) || days < 0)
                throw new FormatException($"--older needs a number of days such as 14d, got '{older}'");
            olderThan = TimeSpan.FromDays(days);
        }

        using var runLock = RunLock.TryAcquire(layout.LockPath);
        if (runLock == null)
        {
            output.WriteLine($"refused: {layout.LockPath} is held by a running harness");
            return ExitCodes.Refused;
        }

        var table = new SystemProcessTable();
        if (Directory.Exists(layout.RunsDir))
            foreach (var run in Directory.GetDirectories(layout.RunsDir).OrderBy(d => d, StringComparer.Ordinal))
            {
                // A replay's localising rerun keeps its own pid file.
                foreach (var pids in new[] { Path.Combine(run, "pids"), Path.Combine(run, "rerun", "pids") })
                {
                    if (!File.Exists(pids)) continue;
                    foreach (var line in Cleaner.Clean(table, PidFile.Read(pids), layout.Root))
                        output.WriteLine(line);
                }
            }

        if (olderThan != null)
            foreach (var line in Cleaner.PruneRuns(layout, DateTime.UtcNow, olderThan.Value))
                output.WriteLine(line);

        return ExitCodes.Pass;
    }

    public static int Run(string[] args, TextWriter output)
    {
        HarnessArgs parsed;
        try
        {
            parsed = HarnessArgs.Parse(args);
        }
        catch (ArgumentException e)
        {
            output.Write(Usage());
            output.WriteLine(e.Message);
            return ExitCodes.Error;
        }

        if (!Verbs.TryGetValue(parsed.Verb, out var verb))
        {
            output.Write(Usage());
            output.WriteLine($"unknown verb: {parsed.Verb}");
            return ExitCodes.Error;
        }

        // Only a run loads a set; the other verbs would ignore the option and look as if they had used it.
        if (parsed.Option("modset") != null && parsed.Verb is not ("run" or "modset"))
        {
            output.WriteLine($"--modset belongs to run, not {parsed.Verb}");
            return ExitCodes.Error;
        }

        try
        {
            return verb(parsed, output);
        }
        catch (FormatException e)
        {
            output.WriteLine(e.Message);
            return ExitCodes.Error;
        }
    }

    private static string Usage()
    {
        var text = new StringBuilder();
        text.AppendLine("usage: mp-harness <verb> [--root <dir>] [options]");
        foreach (var verb in Verbs.Keys.Where(v => !HiddenVerbs.Contains(v)).OrderBy(v => v, StringComparer.Ordinal))
            text.AppendLine($"  {verb,-14}{(VerbSummaries.TryGetValue(verb, out var s) ? s : "")}".TrimEnd());
        return text.ToString();
    }
}

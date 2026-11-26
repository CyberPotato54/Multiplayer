using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// The ids and values a seed run learned, as `key=value` lines in seeds\<name>\facts.txt (Part C, plan variables and
/// facts). The orchestrator writes them into the plans of runs on the seed.
public sealed record SeedFacts(IReadOnlyDictionary<string, string> Values)
{
    /// Reads key=value lines; a line that starts with '#' (after blanks) is a comment. A duplicate key, a key that is
    /// no plan variable name and a value that is empty or holds whitespace throw InvalidDataException.
    public static SeedFacts Read(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var lines = File.ReadAllLines(path);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var eq = line.IndexOf('=');
            if (eq <= 0)
                throw new InvalidDataException($"{path} line {i + 1}: expected key=value");
            var key = line.Substring(0, eq);
            var value = line.Substring(eq + 1);
            if (!PlanText.IsBindName(key))
                throw new InvalidDataException($"{path} line {i + 1}: '{key}' is not a variable name");
            if (!ValidValue(value))
                throw new InvalidDataException($"{path} line {i + 1}: the value of {key} is empty or holds whitespace");
            if (!values.TryAdd(key, value))
                throw new InvalidDataException($"{path} line {i + 1}: {key} is there twice");
        }

        return new SeedFacts(values);
    }

    private static bool ValidValue(string value) =>
        value.Length > 0 && value.IndexOfAny([' ', '\t', '\r', '\n']) < 0;

    /// Writes the lines sorted by key, ordinal, with a newline after each.
    public void Write(string path)
    {
        var text = new StringBuilder();
        foreach (var pair in Values.OrderBy(p => p.Key, StringComparer.Ordinal))
            text.Append(pair.Key).Append('=').Append(pair.Value).Append('\n');
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
    }

    /// The facts plus the `bind` events. A key bound twice to two values (or to a value the facts already hold with
    /// another value) throws InvalidDataException; the same value twice is one fact.
    public SeedFacts With(IEnumerable<HarnessEvent> binds)
    {
        var values = new Dictionary<string, string>(Values, StringComparer.Ordinal);
        foreach (var e in binds)
        {
            if (e.Name != "bind") continue;
            var name = e.Get("name");
            var value = e.Get("value");
            if (name == null || value == null || !PlanText.IsBindName(name) || !ValidValue(value))
                throw new InvalidDataException($"a bind event has no usable name and value: {EventLine.Format(e)}");
            if (values.TryGetValue(name, out var old) && old != value)
                throw new InvalidDataException($"{name} is bound to {old} and to {value}");
            values[name] = value;
        }

        return new SeedFacts(values);
    }

    /// The facts plus beaconPowered, taken from the beacon (aBeacon) in the run's last saved copy of its map (aMap):
    /// server/Saved/maps/&lt;aMap&gt;.dat, a gzip of the map's save text. The value is measured, not bound, so it
    /// replaces one the input facts held. A map without that beacon removes the fact (a missing fact is refused); a
    /// facts set without aBeacon or aMap, a run without that map file and a map file that is not a number change
    /// nothing.
    public SeedFacts WithBeaconPower(string runDir)
    {
        if (!Has("aBeacon") || !Has("aMap")
            || !int.TryParse(this["aMap"], NumberStyles.None, CultureInfo.InvariantCulture, out var mapId))
            return this;
        var path = Path.Combine(runDir, "server", "Saved", "maps",
            mapId.ToString(CultureInfo.InvariantCulture) + ".dat");
        if (!File.Exists(path)) return this;

        string text;
        using (var file = File.OpenRead(path))
        using (var gz = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress))
        using (var reader = new StreamReader(gz, new UTF8Encoding(false)))
            text = reader.ReadToEnd();

        var on = BeaconPower.PowerOn(text, this["aBeacon"]);
        var values = new Dictionary<string, string>(Values, StringComparer.Ordinal);
        if (on == null)
            values.Remove(BeaconPower.FactKey);
        else
            values[BeaconPower.FactKey] = on.Value ? "true" : "false";
        return new SeedFacts(values);
    }

    /// The facts plus the food of the colonies and the caravan (ledger ruling A93 c), measured in the run's last saved
    /// copy of each map (server/Saved/maps/&lt;id&gt;.dat) and of the world (server/Saved/world.dat), both gzips of the
    /// save text. For colony a (aFaction, aMap) and colony b (bFaction, bMap) the living humans (aColonists,
    /// bColonists), those with a Malnutrition hediff (aHungry, bHungry) and the survival meals in the faction's allowed
    /// set (aMeals, bMeals); for the caravan (caravan) its living pawns (caravanPawns) and the survival meals they
    /// carry (caravanMeals). The values are measured, so they replace ones the input facts held. A colony without both
    /// facts or without its map file changes nothing, and so does a saved file that is no XML text (the export's own
    /// tests save bytes that are none); a world without that caravan removes the two caravan facts, and a run
    /// without a world file or a facts set without caravan changes nothing.
    public SeedFacts WithColonyFood(string runDir)
    {
        var values = new Dictionary<string, string>(Values, StringComparer.Ordinal);
        foreach (var (prefix, factionKey, mapKey) in new[] { ("a", "aFaction", "aMap"), ("b", "bFaction", "bMap") })
        {
            if (!Has(factionKey) || !Has(mapKey)
                || !int.TryParse(this[factionKey], NumberStyles.None, CultureInfo.InvariantCulture, out var faction)
                || !int.TryParse(this[mapKey], NumberStyles.None, CultureInfo.InvariantCulture, out var mapId))
                continue;
            var text = ReadSaved(Path.Combine(runDir, "server", "Saved", "maps",
                mapId.ToString(CultureInfo.InvariantCulture) + ".dat"));
            if (text == null || !ColonyFood.IsXml(text)) continue;
            values[prefix + "Colonists"] = ColonyFood.Colonists(text, faction).ToString(CultureInfo.InvariantCulture);
            values[prefix + "Hungry"] = ColonyFood.Hungry(text, faction).ToString(CultureInfo.InvariantCulture);
            values[prefix + "Meals"] = ColonyFood.AllowedMeals(text, faction).ToString(CultureInfo.InvariantCulture);
        }

        if (Has("caravan") && ReadSaved(Path.Combine(runDir, "server", "Saved", "world.dat")) is { } world
            && ColonyFood.IsXml(world))
        {
            var caravan = ColonyFood.CaravanOf(world, this["caravan"]);
            if (caravan == null)
            {
                values.Remove(ColonyFood.CaravanPawnsFact);
                values.Remove("caravanMeals");
            }
            else
            {
                values[ColonyFood.CaravanPawnsFact] = caravan.Pawns.ToString(CultureInfo.InvariantCulture);
                values["caravanMeals"] = caravan.Meals.ToString(CultureInfo.InvariantCulture);
            }
        }

        return new SeedFacts(values);
    }

    // The text of a gzipped saved file, or null when the file does not exist.
    private static string? ReadSaved(string path)
    {
        if (!File.Exists(path)) return null;
        using var file = File.OpenRead(path);
        using var gz = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress);
        using var reader = new StreamReader(gz, new UTF8Encoding(false));
        return reader.ReadToEnd();
    }

    public string this[string key] =>
        Values.TryGetValue(key, out var value) ? value : throw new KeyNotFoundException($"the facts hold no {key}");

    public bool Has(string key) => Values.ContainsKey(key);
}

/// The facts verb: mp-harness facts <run folder> <seed name> [--export].
public static class FactsVerb
{
    public const string Usage = "write a seed's facts from a run: facts <run folder> <seed name> [--export]";

    private const string JoinPointDonePrefix = "Join point completed at tick ";

    private static readonly Regex LogPrefix = new(@"^\d\d:\d\d:\d\d\.\d\d\d ", RegexOptions.CultureInvariant);

    public static int Execute(HarnessArgs args, TextWriter output)
    {
        var unknown = args.UnknownFlags(["export"]);
        if (unknown.Count > 0) return UsageError(output, $"unknown flag: --{unknown[0]}");
        if (args.Positional.Count != 2) return UsageError(output, "facts needs a run folder and a seed name");
        var name = args.Positional[1];
        if (!RunLayout.IsPlainName(name)) return UsageError(output, $"the seed name must be plain, got '{name}'");

        var layout = new RunLayout(args.Root);
        var runDir = args.Positional[0];
        if (!Directory.Exists(runDir)) runDir = Path.Combine(layout.RunsDir, args.Positional[0]);
        if (!Directory.Exists(runDir))
        {
            output.WriteLine($"no run folder {args.Positional[0]}");
            return ExitCodes.Error;
        }

        runDir = Path.GetFullPath(runDir);
        HarnessConfig? config;
        try
        {
            config = HarnessConfig.Load(layout.ConfigPath);
        }
        catch (HarnessConfigException e)
        {
            output.WriteLine($"harness.toml: {e.Message}");
            return ExitCodes.Error;
        }

        try
        {
            return Run(layout, runDir, name, args.Flag("export"), config?.ConcurrentRuns >= 2, output);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException
                                      or SavedExportException)
        {
            output.WriteLine(e.Message);
            return ExitCodes.Error;
        }
    }

    private static int Run(RunLayout layout, string runDir, string name, bool export, bool concurrent,
        TextWriter output)
    {
        var verdict = ReadVerdictResult(runDir);
        if (verdict != null && verdict != "pass")
        {
            output.WriteLine($"the run's verdict is {verdict}: its facts are not used");
            return ExitCodes.Error;
        }

        var runTxt = KeyValues.Read(Path.Combine(runDir, "run.txt")) ?? new Dictionary<string, string>();
        var isRigRun = runTxt.ContainsKey("scenario");
        if (isRigRun && verdict == null)
        {
            output.WriteLine("the run has no verdict.json: its facts are not used");
            return ExitCodes.Error;
        }
        if (isRigRun && SeedGeneration.MakesSeed(runTxt["scenario"]) &&
            int.TryParse(runTxt.GetValueOrDefault("ticks"), NumberStyles.None, CultureInfo.InvariantCulture,
                out var lastTimer) &&
            SeedGeneration.Refusal(lastTimer, SavedExport.StoredTick(Path.Combine(runDir, "server", "Saved")),
                SeedGeneration.LastJoinPointTick(ServerLogLines(Path.Combine(runDir, "server", "server.log")))) is
                { } generation)
        {
            output.WriteLine(generation);
            return ExitCodes.Error;
        }

        // A rig run keeps the seed it started from in `seed`; a seed run (no scenario) has none.
        var input = runTxt.ContainsKey("scenario") ? runTxt.GetValueOrDefault("seed") : null;

        // Two runs at once (design-parallel-rig.md section 9): the facts go to their seed under its writer lock, and
        // the input seed's facts are read under its reader lock when it is another seed.
        using var seedLocks = concurrent ? new SeedLocks(layout) : null;
        if (seedLocks != null && (seedLocks.Write(name)
                                  ?? (input != null && RunLayout.IsPlainName(input) ? seedLocks.Read(input) : null))
            is { } refusal)
        {
            output.WriteLine(refusal);
            return ExitCodes.Refused;
        }

        var facts = new SeedFacts(new Dictionary<string, string>());
        if (input != null && File.Exists(layout.SeedFacts(input)))
            facts = SeedFacts.Read(layout.SeedFacts(input));

        var binds = new List<HarnessEvent>();
        foreach (var role in new[] { "a", "b", "seed" })
        {
            var path = Path.Combine(RunLayout.HarnessDir(runDir, role), "events.log");
            if (!File.Exists(path)) continue;
            foreach (var line in File.ReadAllLines(path))
                if (line.Length > 0 && EventLine.TryParse(line, out var e) && e.Name == "bind")
                    binds.Add(e);
        }

        if (!isRigRun && !SeedStepDone(runDir, runTxt.GetValueOrDefault("seed")))
        {
            output.WriteLine("the seed run did not finish its seed step: its facts are not used");
            return ExitCodes.Error;
        }

        // `arrived` is the run's own marker that the export checks against its join point. A run that binds it on an
        // input seed made the same way (dlc-seed on two-colony-trade) replaces the input's, which names an older run.
        if (binds.Any(b => b.Get("name") == "arrived") && facts.Has("arrived"))
            facts = new SeedFacts(facts.Values.Where(p => p.Key != "arrived").ToDictionary(p => p.Key, p => p.Value,
                StringComparer.Ordinal));

        facts = facts.With(binds).WithBeaconPower(runDir).WithColonyFood(runDir);
        if (!export)
        {
            facts.Write(layout.SeedFacts(name));
            output.WriteLine($"facts of {name} written: {layout.SeedFacts(name)} ({facts.Values.Count} facts)");
            return ExitCodes.Pass;
        }

        if (!facts.Has("arrived"))
        {
            output.WriteLine("the caravan did not arrive");
            return ExitCodes.Error;
        }

        if (!int.TryParse(facts["arrived"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var arrived))
        {
            output.WriteLine($"arrived is not a tick: {facts["arrived"]}");
            return ExitCodes.Error;
        }

        if (!JoinPointCompletedAtOrAfter(Path.Combine(runDir, "server", "server.log"), arrived))
        {
            output.WriteLine($"no join point completed after the arrival (tick {arrived})");
            return ExitCodes.Error;
        }

        foreach (var key in new[] { "aFaction", "aMap", "bFaction", "bMap" })
            if (!facts.Has(key))
            {
                output.WriteLine($"the facts hold no {key}: the seed has no colony to export");
                return ExitCodes.Error;
            }

        var colonies = new[]
        {
            new SeedColony(Int(facts["aFaction"]), Int(facts["aMap"])),
            new SeedColony(Int(facts["bFaction"]), Int(facts["bMap"])),
        };
        var target = layout.SeedZip(name);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        SavedExport.ToReplayZip(Path.Combine(runDir, "server", "Saved"), target, colonies);
        var info = SeedInfo.FromZip(name, target);
        var sha = runTxt.GetValueOrDefault("build", "");
        var build = BuildInfo.Read(layout.BuildDir(sha))
                    ?? new BuildInfo(sha, sha, runTxt.GetValueOrDefault("modVersion", ""));
        File.WriteAllText(layout.SeedText(name),
            SeedCommand.ExportedSeedText(name, input ?? "", build, runTxt.GetValueOrDefault("game", ""), info,
                Path.GetFileName(runDir), DateTime.UtcNow), new UTF8Encoding(false));
        facts.Write(layout.SeedFacts(name));
        output.WriteLine($"seed {name} written: {target}");
        return ExitCodes.Pass;
    }

    private static int Int(string text)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
            throw new InvalidDataException($"'{text}' is not a number");
        return n;
    }

    /// The result of the run's verdict.json, or null when the run wrote none (a seed run writes none).
    /// True when the seed role's event log says the seed verb of `seed` finished ok.
    private static bool SeedStepDone(string runDir, string? seed)
    {
        if (seed == null) return false;
        var verb = SeedCommand.VerbOf(seed);
        var path = Path.Combine(RunLayout.HarnessDir(runDir, "seed"), "events.log");
        if (!File.Exists(path)) return false;
        foreach (var line in File.ReadAllLines(path))
            if (line.Length > 0 && EventLine.TryParse(line, out var e) && e.Name == "step"
                && e.Get("verb") == verb && e.Get("ok") == "true")
                return true;
        return false;
    }

    private static string? ReadVerdictResult(string runDir)
    {
        var path = Path.Combine(runDir, "verdict.json");
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.String
                ? r.GetString()
                : "unreadable";
        }
        catch (JsonException)
        {
            return "unreadable";
        }
    }

    /// True when a server log line (not an error line) says a join point completed at a tick of at least `tick`.
    private static bool JoinPointCompletedAtOrAfter(string logPath, int tick)
    {
        if (!File.Exists(logPath)) return false;
        foreach (var raw in File.ReadAllLines(logPath))
        {
            var line = LogPrefix.Replace(raw, "", 1);
            if (!line.StartsWith(JoinPointDonePrefix, StringComparison.Ordinal)) continue;
            var digits = new string(line.Substring(JoinPointDonePrefix.Length).TakeWhile(char.IsDigit).ToArray());
            if (int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var at) && at >= tick)
                return true;
        }

        return false;
    }

    // The lines of the server log without their time prefix; none when there is no log.
    private static IEnumerable<string> ServerLogLines(string logPath) =>
        File.Exists(logPath) ? File.ReadAllLines(logPath).Select(l => LogPrefix.Replace(l, "", 1)) : [];

    private static int UsageError(TextWriter output, string message)
    {
        output.WriteLine("usage: " + Usage);
        output.WriteLine(message);
        return ExitCodes.Error;
    }
}

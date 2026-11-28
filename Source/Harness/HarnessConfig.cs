using System.Globalization;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;

namespace Multiplayer.Harness;

/// A local time window "HH:mm-HH:mm" that may cross midnight.
public sealed record OwnerWindow(TimeSpan From, TimeSpan To)
{
    private static readonly Regex Shape = new(@"^(\d{2}):(\d{2})-(\d{2}):(\d{2})$");

    /// [From, To) when From is not after To, else the window runs through midnight.
    public bool Contains(DateTime local)
    {
        var t = local.TimeOfDay;
        return From <= To ? t >= From && t < To : t >= From || t < To;
    }

    /// An empty text gives null. Throws FormatException for anything but HH:mm-HH:mm.
    public static OwnerWindow? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Shape.Match(text.Trim());
        if (!m.Success) throw new FormatException($"'{text}' is not HH:mm-HH:mm");
        return new OwnerWindow(Time(m, 1, text), Time(m, 3, text));
    }

    private static TimeSpan Time(Match m, int group, string text)
    {
        var h = int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);
        var min = int.Parse(m.Groups[group + 1].Value, CultureInfo.InvariantCulture);
        if (h > 23 || min > 59) throw new FormatException($"'{text}' is not a time of day");
        return new TimeSpan(h, min, 0);
    }
}

public sealed class HarnessConfigException(string message) : Exception(message);

/// harness.toml (G18). Unknown keys and bad values throw HarnessConfigException naming the key.
public sealed record HarnessConfig(string SteamGame, int MaxInstances, string Priority, long Affinity,
    int MaxMinutes, OwnerWindow? OwnerWindow, IReadOnlyList<string> BusyProcesses, int ConcurrentRuns = 1,
    double PhaseScale = 1.0)
{
    /// Where Steam installs RimWorld when its library sits in Steam's own folder.
    public const string DefaultSteamGame = @"C:\Program Files (x86)\Steam\steamapps\common\RimWorld";
    private static readonly string[] Priorities = { "Idle", "BelowNormal", "Normal" };

    private static readonly string[] Keys =
    {
        "steamGame", "maxInstances", "priority", "affinity", "maxMinutes", "ownerWindow", "busyProcesses",
        "concurrentRuns", "phaseScale"
    };

    public static HarnessConfig Parse(string toml)
    {
        TomlTable root;
        try
        {
            root = Toml.ToModel(toml);
        }
        catch (TomlException e)
        {
            throw new HarnessConfigException($"harness.toml is not valid TOML: {e.Message}");
        }

        foreach (var key in root.Keys)
            if (!Keys.Contains(key))
                throw new HarnessConfigException($"unknown key '{key}'");

        var steamGame = Str(root, "steamGame", DefaultSteamGame);
        if (steamGame.Length == 0) throw new HarnessConfigException("steamGame must not be empty");

        var maxInstances = Int(root, "maxInstances", 2);
        if (maxInstances < 1 || maxInstances > 64)
            throw new HarnessConfigException("maxInstances must be between 1 and 64");

        var priority = Str(root, "priority", "BelowNormal");
        if (!Priorities.Contains(priority))
            throw new HarnessConfigException("priority must be Idle, BelowNormal or Normal");

        var affinity = Int(root, "affinity", 0);
        if (affinity < 0) throw new HarnessConfigException("affinity must not be negative");

        var maxMinutes = Int(root, "maxMinutes", 15);
        if (maxMinutes < 1 || maxMinutes > 24 * 60)
            throw new HarnessConfigException("maxMinutes must be between 1 and 1440");

        OwnerWindow? window;
        try
        {
            window = OwnerWindow.Parse(Str(root, "ownerWindow", ""));
        }
        catch (FormatException e)
        {
            throw new HarnessConfigException($"ownerWindow: {e.Message}");
        }

        var busy = new List<string>();
        if (root.TryGetValue("busyProcesses", out var raw))
        {
            if (raw is not TomlArray array)
                throw new HarnessConfigException("busyProcesses must be an array of strings");
            busy = new List<string>();
            foreach (var item in array)
            {
                if (item is not string name || name.Length == 0)
                    throw new HarnessConfigException("busyProcesses must be an array of strings");
                busy.Add(name);
            }
        }

        // Two batch-only runs at once (design-parallel-rig.md). A string "2" is no integer and gets the same message.
        var concurrentRuns = 1L;
        if (root.TryGetValue("concurrentRuns", out var runs))
        {
            if (runs is not long count || count is not (1 or 2))
                throw new HarnessConfigException("concurrentRuns must be 1 or 2");
            concurrentRuns = count;
        }

        // A slower machine's phase limits (RigTimings.Scaled): an integer or a float, 1 to 5.
        var phaseScale = 1.0;
        if (root.TryGetValue("phaseScale", out var scale))
        {
            var value = scale switch { long whole => (double)whole, double real => real, _ => double.NaN };
            if (!(value >= 1.0 && value <= 5.0))
                throw new HarnessConfigException("phaseScale must be a number from 1 to 5");
            phaseScale = value;
        }

        return new HarnessConfig(steamGame, (int)maxInstances, priority, affinity, (int)maxMinutes, window, busy,
            (int)concurrentRuns, phaseScale);
    }

    /// Null when the file does not exist.
    public static HarnessConfig? Load(string path) =>
        File.Exists(path) ? Parse(File.ReadAllText(path)) : null;

    /// The G18 file with its recommended values and a comment line per key.
    public static string Template =>
        string.Join("\n",
            "# The folder of the Steam RimWorld install the game copy is made from.",
            $"steamGame = '{DefaultSteamGame}'",
            "# Most game instances one run may start at the same time.",
            "maxInstances = 2",
            "# Process priority of game and server: Idle, BelowNormal or Normal.",
            "priority = \"BelowNormal\"",
            "# CPU affinity mask of the instances; 0 sets no mask.",
            "affinity = 0",
            "# A batch run planned at most this many minutes long may start any time the guard allows.",
            "maxMinutes = 15",
            "# Local time window HH:mm-HH:mm (may cross midnight) in which windowed, mixed and longer runs may start; empty means never.",
            "ownerWindow = \"\"",
            "# A run refuses to start while a process with one of these names runs, for example [\"blender\"]; empty means none.",
            "busyProcesses = []",
            "# Runs that may run at the same time: 1 (one at a time) or 2 (two batch-only runs); older harness builds refuse the key.",
            "# Multiplies the phase limits of a run (reaching playing, a window that stands) on a slower machine: 1 to 5, default 1; older harness builds refuse the key.",
            "");

    private static string Str(TomlTable root, string key, string fallback)
    {
        if (!root.TryGetValue(key, out var raw)) return fallback;
        if (raw is string s) return s;
        throw new HarnessConfigException($"{key} must be a string");
    }

    private static long Int(TomlTable root, string key, long fallback)
    {
        if (!root.TryGetValue(key, out var raw)) return fallback;
        if (raw is long l) return l;
        throw new HarnessConfigException($"{key} must be an integer");
    }
}

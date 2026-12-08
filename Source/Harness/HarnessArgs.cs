using System.Globalization;

namespace Multiplayer.Harness;

public static class ExitCodes
{
    public const int Pass = 0, Desync = 1, Inconclusive = 2, Error = 3, Refused = 4, Fail = 5;
}

/// The command line: a verb, positional words, options that take a value and flags that do not.
public sealed class HarnessArgs
{
    public static readonly IReadOnlySet<string> ValueOptions =
        new HashSet<string> { "root", "in", "faction", "ticks", "speed", "mode", "seed", "older", "saved", "out", "colonies", "sample", "out-seed", "checkpoints", "save-every", "reload-every", "dense", "roundtrip", "devmode", "save-seed", "cycles", "stretch", "gap", "restart-every", "kill-every", "idle-gap", "factions", "hold", "autosave", "speed-b", "build", "modset", "workshop", "scenario", "ideo", "structure", "cancel-first", "map-size", "server-autosave", "culture-b", "desync-table" };

    private readonly Dictionary<string, string> options = new();
    private readonly HashSet<string> flags = new();

    private HarnessArgs(string verb, List<string> positional)
    {
        Verb = verb;
        Positional = positional;
    }

    public string Verb { get; }
    public IReadOnlyList<string> Positional { get; }

    /// The harness root as an absolute, canonical path, so a game image the OS reads back (which has no "." or ".."
    /// segments) compares against the same spelling as the root.
    public string Root => ResolveRoot(RootOption(), RootEnvironment(), AppContext.BaseDirectory);

    /// The first of: --root, MP_HARNESS_ROOT, the root of the build this mp-harness runs from
    /// (RunLayout.InstalledRoot), and RunLayout.DefaultRoot.
    public static string ResolveRoot(string? option, string? environment, string baseDirectory) =>
        Path.GetFullPath(option
                         ?? environment
                         ?? RunLayout.InstalledRoot(baseDirectory)
                         ?? RunLayout.DefaultRoot);

    private string? RootOption()
    {
        var root = Option("root");
        if (root != null && string.IsNullOrWhiteSpace(root)) throw new FormatException("--root needs a path");
        return root;
    }

    /// An unset or empty MP_HARNESS_ROOT names no root; one of only spaces is an error.
    private static string? RootEnvironment()
    {
        var root = NonEmpty(Environment.GetEnvironmentVariable("MP_HARNESS_ROOT"));
        if (root != null && string.IsNullOrWhiteSpace(root)) throw new FormatException("MP_HARNESS_ROOT needs a path");
        return root;
    }

    public bool Flag(string name) => flags.Contains(name);

    public string? Option(string name) => options.TryGetValue(name, out var value) ? value : null;

    /// Throws FormatException when the option is present and not an integer.
    public int IntOption(string name, int fallback)
    {
        var text = Option(name);
        if (text == null) return fallback;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw new FormatException($"--{name} needs an integer, got '{text}'");
        return value;
    }

    public IReadOnlyList<string> UnknownFlags(IEnumerable<string> known)
    {
        var set = new HashSet<string>(known);
        return flags.Where(f => !set.Contains(f)).OrderBy(f => f, StringComparer.Ordinal).ToList();
    }

    /// Throws ArgumentException for a value option without a value.
    public static HarnessArgs Parse(string[] args)
    {
        if (args.Length == 0) return new HarnessArgs("help", new List<string>());

        var positional = new List<string>();
        var parsed = new HarnessArgs(args[0], positional);
        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal) || arg.Length == 2)
            {
                positional.Add(arg);
                continue;
            }

            var name = arg.Substring(2);
            if (ValueOptions.Contains(name))
            {
                if (i + 1 >= args.Length)
                    throw new ArgumentException($"--{name} needs a value");
                parsed.options[name] = args[++i];
            }
            else parsed.flags.Add(name);
        }

        return parsed;
    }

    private static string? NonEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;
}

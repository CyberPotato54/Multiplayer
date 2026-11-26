using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>The arguments of the create-faction verb: the faction name, an optional starting item Def:count, then
/// options as pairs. --scenario names the ScenarioDef picked on the Create Faction tab (Crashlanded when absent).
/// --ideo names the IdeoPresetDef picked on the ideoligion page, and --structure the structure meme or random; without
/// --ideo the driver skips that page and the command carries no preset. --cancel-first names a ScenarioDef: the driver
/// opens the pages with it, cancels them and waits CancelWaitTicks before it creates. --map-size picks one of the
/// tab's sizes (design-sync 2c); without it the command carries DefaultMapSize, the map every earlier row made.
/// </summary>
public sealed record CreateFactionArgs(string Name, string? Item = null, string? Scenario = null, string? Ideo = null,
    string? Structure = null, string? CancelFirst = null, int? MapSize = null)
{
    /// <summary>The sizes the Create Faction tab offers (MapSizeRules.Offered in Common; a test keeps them equal).
    /// </summary>
    public static readonly IReadOnlyList<int> MapSizes = [200, 225, 250];

    /// <summary>The size without --map-size.</summary>
    public const int DefaultMapSize = 250;

    public int MapSizeOrDefault => MapSize ?? DefaultMapSize;

    /// <summary>The timer ticks between the cancel of --cancel-first and the creation (row R2-3).</summary>
    public const int CancelWaitTicks = 600;

    /// <summary>The value of --structure that leaves the structure on Random, the page's default.</summary>
    public const string RandomStructure = "random";

    public static readonly IReadOnlyList<string> Options =
        ["scenario", "ideo", "structure", "cancel-first", "map-size"];

    /// <summary>The arguments as the plan writes them.</summary>
    public IReadOnlyList<string> ToArgs()
    {
        var args = new List<string> { Name };
        if (Item != null) args.Add(Item);
        void Add(string option, string? value)
        {
            if (value == null) return;
            args.Add("--" + option);
            args.Add(value);
        }

        Add("scenario", Scenario);
        Add("ideo", Ideo);
        Add("structure", Structure);
        Add("cancel-first", CancelFirst);
        Add("map-size", MapSize?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return args;
    }

    /// <summary>The parsed arguments; throws ArgumentException with the refusal text.</summary>
    public static CreateFactionArgs Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
            throw new ArgumentException("the faction name is missing");
        var name = args[0];
        if (name.StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"the faction name is missing before '{name}'");
        var at = 1;
        string? item = null;
        if (at < args.Count && !args[at].StartsWith("--", StringComparison.Ordinal))
        {
            item = args[at];
            if (ColonyFood.CheckStartingItem(item) is { } refusal)
                throw new ArgumentException(refusal);
            at++;
        }

        var values = new Dictionary<string, string>();
        while (at < args.Count)
        {
            var token = args[at];
            if (!token.StartsWith("--", StringComparison.Ordinal) || !Options.Contains(token.Substring(2)))
                throw new ArgumentException(
                    $"'{token}' is not one of {string.Join(", ", Options.Select(o => "--" + o))}");
            var option = token.Substring(2);
            if (values.ContainsKey(option))
                throw new ArgumentException($"--{option} is given twice");
            if (at + 1 >= args.Count || args[at + 1].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"--{option} needs a value");
            values[option] = args[at + 1];
            at += 2;
        }

        string? Value(string option) => values.TryGetValue(option, out var v) ? v : null;
        var structure = Value("structure");
        if (structure != null && Value("ideo") == null)
            throw new ArgumentException("--structure needs --ideo: the structure is picked on the ideoligion page");
        foreach (var option in new[] { "scenario", "ideo", "structure", "cancel-first" })
            if (Value(option) is { } v && !IsDefName(v))
                throw new ArgumentException($"--{option} needs a def name, got '{v}'");
        int? mapSize = null;
        if (Value("map-size") is { } sizeText)
        {
            if (!int.TryParse(sizeText, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var size) || !MapSizes.Contains(size))
                throw new ArgumentException(
                    $"--map-size must be one of {string.Join(", ", MapSizes)}, got '{sizeText}'");
            mapSize = size;
        }

        return new CreateFactionArgs(name, item, Value("scenario"), Value("ideo"), structure, Value("cancel-first"),
            mapSize);
    }

    /// <summary>The refusal text for the arguments, or null when they parse.</summary>
    public static string? Check(IReadOnlyList<string> args)
    {
        try
        {
            Parse(args);
            return null;
        }
        catch (ArgumentException e)
        {
            return e.Message;
        }
    }

    // A def name: letters, digits and underscores.
    private static bool IsDefName(string text) =>
        text.Length > 0 && text.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
}

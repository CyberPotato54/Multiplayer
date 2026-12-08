using System.Globalization;
using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>Where a devaction acts: the PC's viewed map (or the map named by map), a cell of it, the cell of a pawn, or
/// the world (no map), or the debug window's own click on the node (Click: the node's Enter, so the mod's own
/// MpDebugAction chooses the command's map from the sender's view).</summary>
public enum DevActionScope { ViewedMap, Cell, Pawn, World, Click }

/// <summary>The arguments of devaction &lt;label&gt; [child ...] [at &lt;x&gt;,&lt;z&gt; | pawn &lt;id&gt;] [map &lt;id&gt; |
/// world | ui] (A234 L7). Label is the normalized top label (lower case, no spaces, may end in "..."); Children are the
/// child tokens, matched by DebugLabels.ChildMatches; Map is the map id or $name, null for the viewed map; X and Z are
/// the cell of at; Pawn is the thing id or $name of pawn.</summary>
public sealed record DevActionArgs(string Label, IReadOnlyList<string> Children, DevActionScope Scope, string? Map,
    int X, int Z, string? Pawn)
{
    private const string Verb = "devaction";

    /// <summary>The reserved words. Each may appear once, after the children.</summary>
    public static readonly IReadOnlyList<string> Keywords = ["at", "pawn", "map", "world", "ui"];

    /// <summary>The parsed arguments of a step whose $names the runner has filled; throws ArgumentException with the
    /// one-line reason.</summary>
    public static DevActionArgs Parse(IReadOnlyList<string> args)
    {
        var result = Read(args, names: false, out var reason);
        return result ?? throw new ArgumentException(reason);
    }

    /// <summary>The reason the plan's arguments are refused, or null. A $name stands for a number here (the runner
    /// fills it before the verb parses).</summary>
    public static string? Check(IReadOnlyList<string> args)
    {
        Read(args, names: true, out var reason);
        return reason;
    }

    /// <summary>The DebugActionType name of a pawn tool, which acts on the pawns standing on the command's cell.
    /// </summary>
    public const string PawnToolType = "ToolMapForPawns";

    /// <summary>True when devaction pins the pawn with Toggle Movement before it sends the node: only for a pawn tool.
    /// </summary>
    public static bool NeedsPin(string? actionType) => actionType == PawnToolType;

    private static DevActionArgs? Read(IReadOnlyList<string> args, bool names, out string? reason)
    {
        reason = null;
        if (args.Count == 0)
            return Refuse("the label is missing", out reason);
        var label = args[0];
        if (Keywords.Contains(label))
            return Refuse($"the label must not be a keyword, got '{label}'", out reason);
        if (label.Length == 0 || label != label.ToLowerInvariant())
            return Refuse($"the label must be lower case without spaces, got '{label}'", out reason);

        var children = new List<string>();
        var i = 1;
        while (i < args.Count && !Keywords.Contains(args[i]))
            children.Add(args[i++]);

        bool at = false, pawnSeen = false, mapSeen = false, world = false, ui = false;
        int x = 0, z = 0;
        string? map = null, pawn = null;
        while (i < args.Count)
        {
            var word = args[i];
            switch (word)
            {
                case "at":
                    if (at)
                        return Refuse("at appears twice", out reason);
                    at = true;
                    var cell = i + 1 < args.Count ? args[i + 1] : "";
                    if (!TryCell(cell, names, out x, out z))
                        return Refuse($"at needs x,z, got '{cell}'", out reason);
                    i += 2;
                    break;
                case "pawn":
                    if (pawnSeen)
                        return Refuse("pawn appears twice", out reason);
                    pawnSeen = true;
                    if (i + 1 >= args.Count)
                        return Refuse("pawn needs a thing id or a $name", out reason);
                    if (!IdOrName(args[i + 1], names))
                        return Refuse($"pawn needs a thing id or a $name, got '{args[i + 1]}'", out reason);
                    pawn = args[i + 1];
                    i += 2;
                    break;
                case "map":
                    if (mapSeen)
                        return Refuse("map appears twice", out reason);
                    mapSeen = true;
                    if (i + 1 >= args.Count)
                        return Refuse("map needs a map id or a $name", out reason);
                    if (!IdOrName(args[i + 1], names))
                        return Refuse($"map needs a map id or a $name, got '{args[i + 1]}'", out reason);
                    map = args[i + 1];
                    i += 2;
                    break;
                case "world":
                    if (world)
                        return Refuse("world appears twice", out reason);
                    world = true;
                    i++;
                    break;
                case "ui":
                    if (ui)
                        return Refuse("ui appears twice", out reason);
                    ui = true;
                    i++;
                    break;
                default:
                    return Refuse($"only at, pawn, map, world and ui may follow the children, got '{word}'", out reason);
            }
        }

        if (at && pawnSeen)
            return Refuse("at and pawn exclude each other", out reason);
        if (world && (at || pawnSeen || mapSeen))
            return Refuse("world excludes at, pawn and map", out reason);

        if (ui && (at || pawnSeen || mapSeen || world))
            return Refuse("ui excludes at, pawn, map and world", out reason);

        var scope = world ? DevActionScope.World
            : ui ? DevActionScope.Click
            : pawnSeen ? DevActionScope.Pawn
            : at ? DevActionScope.Cell
            : DevActionScope.ViewedMap;
        return new DevActionArgs(label, children, scope, map, x, z, pawn);
    }

    private static DevActionArgs? Refuse(string text, out string? reason)
    {
        reason = Verb + ": " + text;
        return null;
    }

    private static bool TryCell(string text, bool names, out int x, out int z)
    {
        x = z = 0;
        // A $name stands for a whole cell as well (a `*>name` read of thing-cell keeps one as x,z): the runner substitutes it first.
        if (names && IsName(text) && text.IndexOf(',') < 0)
            return true;
        var parts = text.Split(',');
        if (parts.Length != 2)
            return false;
        return TryCoordinate(parts[0], names, out x) && TryCoordinate(parts[1], names, out z);
    }

    private static bool TryCoordinate(string text, bool names, out int value)
    {
        value = 0;
        if (names && IsName(text))
            return true;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool IdOrName(string text, bool names) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _) || names && IsName(text);

    private static bool IsName(string text) => text.Length > 1 && text[0] == '$';
}

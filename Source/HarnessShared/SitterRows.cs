using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>
/// The rules of the colony sitter rows (R-SIT1 to R-SIT5) that need no game: the refusal lines the driver counts (the read key
/// `sitter-refusals`), the grammar of the key `chat-lines` and the arguments of the verb `sitter-try`.
///
/// Every refusal of a sitter's command is a Player.log warning on every PC (SitterTexts.RefusedLog: `Sitter: refused <what> for a
/// sitter in faction N.`, <what> being the synced method or the guard's name), and every refusal of the owner check is the line
/// `<what>: refused a command from faction N, the owner's faction is M.` (SessionIssuer.Allows). A row that sends a refused
/// command reads the count to prove the command arrived on this PC and was refused exactly once, not lost on the way and not
/// judged twice. The texts are those of SitterTexts and SessionIssuer; a test compares them.
/// </summary>
public static class SitterRows
{
    /// <summary>The start of every sitter refusal line (SitterTexts.RefusedLog).</summary>
    public const string Prefix = "Sitter: refused ";

    /// <summary>The middle of every owner check refusal line (SessionIssuer.Allows).</summary>
    public const string OwnerFragment = ": refused a command from faction ";

    private const string OwnerTail = ", the owner's faction is ";

    /// <summary>The colony difficulty refusals use the same words; their own read key counts them (RefusalLines).</summary>
    private const string DifficultyPrefix = "Colony difficulty: refused a command from faction ";

    /// <summary>The start of the line the tile guard of Settle writes (SettleTexts.TileHasMapFormat and TileNotValidFormat; a test
    /// compares them). It is neither a sitter nor an owner refusal, so only the key `guard` counts it.</summary>
    public const string SettleGuardPrefix = "Settle refused: ";

    /// <summary>The timers R-SIT3 gives A's caravan to walk to the settle tile (the run's second plan is that much longer). The
    /// verb `bind-settle-tile` writes the run-scope precondition `settle-walk` when its estimate of the walk is longer. Rig round 10's estimate
    /// was 23,092 ticks (the walk itself took about 70 s of play), so 20,000 ended a healthy run inconclusive; 30,000 is that estimate and a quarter.</summary>
    public const int SettleWalkTimers = 30000;

    /// <summary>The keys of the read `sitter-refusals`, in the order the docs give them. `any` counts every sitter refusal line,
    /// `owner` every owner check refusal line; `banish`, `abandon`, `enter` and `settle` count the sitter's refusal lines of that command only;
    /// `guard` counts the lines of the Settle tile guard.</summary>
    public static readonly IReadOnlyList<string> Keys = ["any", "banish", "abandon", "enter", "settle", "owner", "guard"];

    // The fragment of the `what` that each kind of command is logged under.
    private static readonly (string Key, string Fragment)[] Kinds =
    [
        ("banish", "PawnBanishUtility"),
        ("abandon", "SettlementAbandonUtility"),
        ("enter", "Caravan order to another colony's map"),
        ("settle", "SettleInEmptyTileUtility"),
    ];

    public static bool IsSitterRefusal(string? line) =>
        !string.IsNullOrEmpty(line) && line!.StartsWith(Prefix, StringComparison.Ordinal);

    public static bool IsOwnerRefusal(string? line) =>
        !string.IsNullOrEmpty(line) && !line!.StartsWith(DifficultyPrefix, StringComparison.Ordinal) &&
        line.IndexOf(OwnerFragment, StringComparison.Ordinal) > 0 && line.IndexOf(OwnerTail, StringComparison.Ordinal) > 0;

    public static bool IsGuardRefusal(string? line) =>
        !string.IsNullOrEmpty(line) && line!.StartsWith(SettleGuardPrefix, StringComparison.Ordinal);

    public static bool Matches(string? line) => IsSitterRefusal(line) || IsOwnerRefusal(line) || IsGuardRefusal(line);

    /// <summary>The keys a line counts under, none for a line that is no refusal.</summary>
    public static IReadOnlyList<string> KeysOf(string line)
    {
        var keys = new List<string>();
        if (IsSitterRefusal(line))
        {
            keys.Add("any");
            foreach (var (key, fragment) in Kinds)
                if (line.IndexOf(fragment, Prefix.Length, StringComparison.Ordinal) >= 0)
                {
                    keys.Add(key);
                    break;
                }
        }
        else if (IsGuardRefusal(line))
        {
            keys.Add("guard");
        }
        else if (IsOwnerRefusal(line))
        {
            // The kind keys count the sitter's refusals only: a row that sends a command in phase 1 (the owner check refuses it) and again
            // as a sitter in phase 2 reads one banish line, not two (rig round 6 read 2 where the row claimed 1).
            keys.Add("owner");
        }

        return keys;
    }

    // ---- chat-lines <text>: how many received chat lines contain the text ----

    /// <summary>A text of the key `chat-lines`: letters, digits and `_ ( ) . , ' : / -`, where `_` stands for a space (a plan
    /// argument holds no space). A line that holds the text, with each `_` read as a space, counts.</summary>
    public static bool IsChatText(string s) =>
        s.Length > 0 && s.Length <= 120 && s.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or
            '_' or '(' or ')' or '.' or ',' or '\'' or ':' or '/' or '-');

    public static string ChatFragment(string text) => text.Replace('_', ' ');

    // ---- sitter-try <kind> <args> ----

    /// <summary>The kinds of `sitter-try` and the number of arguments each takes.</summary>
    public static readonly IReadOnlyDictionary<string, int> TryKinds = new Dictionary<string, int>
    {
        ["banish"] = 1, ["abandon"] = 1, ["enter"] = 2, ["settle"] = 1,
    };

    /// <summary>`sitter-try settle` takes an optional second argument: `force` sends the settle even where the player who runs the
    /// caravan would not (a tile that is not valid or has a map), to show that the product's guard refuses it.</summary>
    public const string ForceArgument = "force";

    /// <summary>The reason the arguments of `sitter-try` are refused, or null. banish takes a pawn id, abandon a map id and enter a
    /// caravan id and a map id; each may be a $name.</summary>
    public static string? CheckSitterTry(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
            return "sitter-try takes a kind: " + string.Join(", ", TryKinds.Keys);
        if (!TryKinds.TryGetValue(args[0], out var count))
            return $"sitter-try: the kind must be one of {string.Join(", ", TryKinds.Keys)}, got '{args[0]}'";
        if (args[0] == "settle" && args.Count == 3)
            return args[2] == ForceArgument && DlcChecks.IdOrName(args[1]) ? null : $"sitter-try settle: the second argument must be {ForceArgument}, got '{args[2]}'";
        if (args.Count != count + 1)
            return $"sitter-try {args[0]} takes {count} {(count == 1 ? "argument" : "arguments")}, got {args.Count - 1}";
        for (var i = 1; i < args.Count; i++)
            if (!DlcChecks.IdOrName(args[i]))
                return $"sitter-try {args[0]}: argument {i} must be an id or a $name, got '{args[i]}'";
        return null;
    }
}

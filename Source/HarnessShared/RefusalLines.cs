using System;
using System.Collections.Generic;

namespace Multiplayer.Harness.Shared;

/// <summary>The refusal lines of colony difficulty that the rig counts (the read key `refusals`). Every refusal of
/// ColonyDifficulty.Apply and AdminApply is a Player.log warning on every PC: `Colony difficulty: refused a command from
/// faction N: <reason>`, and the issuer check logs its own line, `Colony difficulty: refused a command from faction N, the
/// owner's faction is M.`. A row that sends a refused command reads the count to prove the command arrived and was refused for the
/// reason it names, not lost on the way. The texts are those of ColonyDifficultyTexts (a test compares them).</summary>
public static class RefusalLines
{
    public const string Prefix = "Colony difficulty: refused a command from faction ";

    /// <summary>The reason keys of the read, in the order the docs give them. `any` counts every refusal line.</summary>
    public static readonly IReadOnlyList<string> Keys = ["any", "forged", "cooldown", "range", "multifaction", "locked", "nothing"];

    // The fragment of the line each key looks for, after the prefix.
    private static readonly (string Key, string Fragment)[] Fragments =
    [
        ("forged", ", the owner's faction is "),
        ("cooldown", ": You changed the dials recently."),
        ("range", ": A value is out of range:"),
        ("multifaction", ": Colony difficulty only exists in a game with colonies"),
        ("locked", ": The server admin has locked colony difficulty."),
        ("nothing", ": Nothing changed."),
    ];

    public static bool Matches(string? line) => !string.IsNullOrEmpty(line) && line!.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The keys a line counts under: `any` first, then the reason it names, none for a line that is no refusal.</summary>
    public static IReadOnlyList<string> KeysOf(string line)
    {
        var keys = new List<string>();
        if (!Matches(line))
            return keys;
        keys.Add("any");
        foreach (var (key, fragment) in Fragments)
            if (line.IndexOf(fragment, Prefix.Length, StringComparison.Ordinal) >= 0)
            {
                keys.Add(key);
                break;
            }

        return keys;
    }
}

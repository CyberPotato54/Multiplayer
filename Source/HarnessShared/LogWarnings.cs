using System;
using System.Collections.Generic;

namespace Multiplayer.Harness.Shared;

/// <summary>
/// The warning lines of the game's log that the rig counts (the read key `log-warnings`). A row that must show a line never
/// came reads its count on each role: the line `Couldn't set the faction context for map gen at N: ...` of
/// `FactionContextSetters` is logged when the faction of a map generation could not be found, which left the generation to the
/// local colony's world data on that client. The text is the product's (a test compares it with the source). The counting is
/// done by the driver's log callback, like the refusal lines of colony difficulty.
/// </summary>
public static class LogWarnings
{
    public const string FactionContext = "faction-context";

    /// <summary>The start of the product's line, up to the words that follow it.</summary>
    public const string FactionContextPrefix = "Couldn't set the faction context";

    /// <summary>The subjects of the read key.</summary>
    public static readonly IReadOnlyList<string> Keys = [FactionContext];

    private static readonly (string Key, string Prefix)[] Prefixes = [(FactionContext, FactionContextPrefix)];

    public static bool Matches(string? line) => KeysOf(line).Count > 0;

    /// <summary>The keys a line counts under, none for a line that is none of them.</summary>
    public static IReadOnlyList<string> KeysOf(string? line)
    {
        var keys = new List<string>();
        if (string.IsNullOrEmpty(line))
            return keys;
        foreach (var (key, prefix) in Prefixes)
            if (line!.StartsWith(prefix, StringComparison.Ordinal))
                keys.Add(key);
        return keys;
    }
}

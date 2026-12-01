using System;

namespace Multiplayer.Common.Social;

/// <summary>
/// What a colony's machines report to the server: a big threat on its map (one of six kinds) or a fallen colonist.
/// The names are the words of the chat line the client sends, never a translated label.
/// </summary>
public enum ColonyReportKind : byte
{
    Raid, Siege, Manhunters, Mechs, Infestation, Other, Death
}

/// <summary>The words of <see cref="ColonyReportKind"/> in a chat line. An enum cannot hold methods, so they live here.</summary>
public static class ColonyReportKinds
{
    public const int Count = 7;

    private static readonly string[] Words = { "raid", "siege", "manhunters", "mechs", "infestation", "other", "death" };

    public static string Word(ColonyReportKind kind) => (int)kind >= 0 && (int)kind < Count ? Words[(int)kind] : "other";

    /// <summary>True for the six threat kinds, false for a death.</summary>
    public static bool IsThreat(ColonyReportKind kind) => kind != ColonyReportKind.Death;

    /// <summary>Accepts the six threat kinds and death, in lower case only. Anything else is refused.</summary>
    public static bool TryParse(string? text, out ColonyReportKind kind)
    {
        kind = ColonyReportKind.Other;
        if (text == null) return false;
        for (var i = 0; i < Count; i++)
            if (string.Equals(text, Words[i], StringComparison.Ordinal))
            {
                kind = (ColonyReportKind)i;
                return true;
            }

        return false;
    }

    /// <summary>The kind of a typed /distress: an unknown word, and death, become other.</summary>
    public static ColonyReportKind ParseThreat(string? text) =>
        TryParse(text, out var kind) && IsThreat(kind) ? kind : ColonyReportKind.Other;
}

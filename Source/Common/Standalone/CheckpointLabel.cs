using System;
using System.Text.RegularExpressions;

namespace Multiplayer.Common;

/// <summary>The label of a named checkpoint. It comes from a command argument, so it is checked before any use.</summary>
public static class CheckpointLabel
{
    public const int MaxLength = 24;

    private static readonly Regex Pattern = new(@"^[a-z][a-z0-9_-]{0,23}\z");
    private static readonly string[] Reserved = { "latest", "list", "remove", "confirm", "none" };

    /// <summary>Lower-cased label, or null when the text is not a label. Never throws.</summary>
    public static string? Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var lower = text!.Trim().ToLowerInvariant();
        return Pattern.IsMatch(lower) ? lower : null;
    }

    public static bool IsReserved(string label) => Array.IndexOf(Reserved, label) >= 0;

    /// <summary>The three labels that server code takes: before a heal, a mod re-pin and an upgrade.</summary>
    public static readonly string[] AutoLabels = { "auto-heal", "auto-pin", "auto-upgrade" };

    public static bool IsAuto(string label) => Array.IndexOf(AutoLabels, label) >= 0;
}

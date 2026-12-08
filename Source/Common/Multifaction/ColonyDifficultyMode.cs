#nullable enable
using System;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// Who may change the dials of a colony. Free: the colony's own players, one change per world day. Locked: only an admin.
/// It is a saved world rule (the game component); the server key <c>colonyDifficulty</c> supplies the mode of a new world.
/// </summary>
public enum ColonyDifficultyMode : byte
{
    Free = 0,
    Locked = 1,
}

public static class ColonyDifficultyModes
{
    /// <summary>The toml spelling of <paramref name="mode"/>.</summary>
    public static string Name(ColonyDifficultyMode mode) => mode == ColonyDifficultyMode.Locked ? "locked" : "free";

    /// <summary>"free" or "locked", case-insensitive. Anything else (and null) is not a mode.</summary>
    public static bool TryParse(string? text, out ColonyDifficultyMode mode)
    {
        mode = ColonyDifficultyMode.Free;
        if (text == null) return false;
        if (string.Equals(text, "free", StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.Equals(text, "locked", StringComparison.OrdinalIgnoreCase)) return false;
        mode = ColonyDifficultyMode.Locked;
        return true;
    }

    /// <summary>The mode of a saved byte, or null when the byte is no mode (a switch ignores such a value).</summary>
    public static ColonyDifficultyMode? FromByte(byte value) =>
        value <= (byte)ColonyDifficultyMode.Locked ? (ColonyDifficultyMode)value : null;
}

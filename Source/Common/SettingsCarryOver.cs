using System;
using System.IO;

namespace Multiplayer.Common;

/// <summary>
/// RimWorld names a mod's settings file after the mod's folder. The Workshop copy lives in a folder named by the item
/// number, so the first start copies the settings file of the old folder once.
/// </summary>
public static class SettingsCarryOver
{
    // The mod class keeps its name, so it is the same in the old and the new file name.
    public const string HandleName = "Multiplayer";

    public static string FileName(string folderName) => $"Mod_{folderName}_{HandleName}.xml";

    public static string? SourceFor(string configDir, string folderName)
    {
        if (string.Equals(folderName, ForkIds.OldFolderName, StringComparison.OrdinalIgnoreCase))
            return null;

        var from = Path.Combine(configDir, FileName(ForkIds.OldFolderName));
        var to = Path.Combine(configDir, FileName(folderName));
        return !File.Exists(to) && File.Exists(from) ? from : null;
    }

    /// <summary>
    /// Copies the old settings file and returns its path. Returns null when nothing was copied. A copy that fails hands
    /// one line to warn (T5-a), so the player can see why the settings did not carry over.
    /// </summary>
    public static string? Apply(string configDir, string folderName, Action<string>? warn = null)
    {
        var from = SourceFor(configDir, folderName);
        if (from == null) return null;

        try
        {
            File.Copy(from, Path.Combine(configDir, FileName(folderName)), overwrite: false);
            return from;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            warn?.Invoke($"Multiplayer: could not copy the settings of the old Multiplayer folder from {from}: " +
                         $"{e.GetType().Name}: {e.Message}");
            return null;
        }
    }
}

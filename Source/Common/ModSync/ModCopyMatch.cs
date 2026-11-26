using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

public enum CopyKind { Local, Steam }

public enum ModMatchReason { MatchesLocal, MatchesSteam, Differs, Missing }

/// <summary>
/// One installed copy of a package id: where it came from, its folder name and its compared files (path to hash).
/// MadeBySync: a local copy that holds <see cref="ModFolderSwap.MarkerFile"/>, so a sync made it and may replace it.
/// </summary>
public sealed record ModCopy(CopyKind Kind, string FolderName, IReadOnlyDictionary<string, int> Files,
    bool MadeBySync = false);

public static class ModCopyMatch
{
    /// <summary>
    /// The state of one listed mod against every installed copy of its package id. A copy matches when it has the same
    /// compared files with the same hashes as the server's list.
    /// </summary>
    public static ModMatchReason Reason(IReadOnlyDictionary<string, int> serverFiles, IReadOnlyList<ModCopy> copies)
    {
        if (copies.Any(c => c.Kind == CopyKind.Local && Matches(serverFiles, c)))
            return ModMatchReason.MatchesLocal;
        if (copies.Any(c => c.Kind == CopyKind.Steam && Matches(serverFiles, c)))
            return ModMatchReason.MatchesSteam;
        return copies.Count > 0 ? ModMatchReason.Differs : ModMatchReason.Missing;
    }

    public static bool Matches(IReadOnlyDictionary<string, int> serverFiles, ModCopy copy)
    {
        if (serverFiles.Count != copy.Files.Count) return false;
        foreach (var file in serverFiles)
            if (!copy.Files.TryGetValue(file.Key, out var hash) || hash != file.Value)
                return false;
        return true;
    }

    public static string Text(ModMatchReason reason, IReadOnlyList<ModCopy>? copies = null,
        bool hasWorkshopId = true) =>
        reason switch
        {
            ModMatchReason.MatchesLocal => "Matches (frozen copy)",
            ModMatchReason.MatchesSteam => "Matches (Steam copy, not frozen yet)",
            ModMatchReason.Differs when copies != null && copies.All(c => c.Kind == CopyKind.Local) =>
                "Your copy in the Mods folder has another version than the server's list",
            ModMatchReason.Differs => "Steam has a newer or older version than the server's list",
            _ when !hasWorkshopId => "Missing: this mod is not on the Workshop; ask the owner for it",
            _ => "Missing: press Get the server's mods or Subscribe to missing on the Mod list tab",
        };
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

public sealed record ServerConfig(string ModId, string FileName, string Contents);

/// <summary>The small decisions of the Sync with server restart: the active list and the configs.</summary>
public static class ModSyncRules
{
    public const string SteamPostfix = "_steam";

    /// <summary>
    /// The id that goes in the active mods list for a listed mod. A mod with a local copy uses the plain package id
    /// (the local copy takes it and the Workshop copy gets the _steam suffix). Otherwise an active copy stays and a
    /// mod not yet active uses the Steam copy, as Fix and Restart did before.
    /// </summary>
    public static string ActiveId(string packageId, string? activeUniqueId, bool hasLocalCopy)
    {
        if (hasLocalCopy) return packageId;
        if (activeUniqueId != null) return activeUniqueId;
        if (packageId.IndexOf("ludeon", StringComparison.OrdinalIgnoreCase) >= 0) return packageId;
        return packageId + SteamPostfix;
    }

    /// <summary>
    /// True when a part of a config file name sent by the server (its mod id or its file name) holds no path: no
    /// separator, no drive or stream colon, no ".." and no NUL. Only such parts may name a file the client writes.
    /// </summary>
    public static bool IsSafeConfigName(string? part) =>
        !string.IsNullOrEmpty(part) && part!.IndexOfAny(UnsafeNameChars) < 0 && !part.Contains("..");

    private static readonly char[] UnsafeNameChars = { '/', '\\', ':', '\0' };

    /// <summary>The server's configs that a sync writes: not on the ignore list and not a read error.</summary>
    public static List<ServerConfig> ConfigsToWrite(IEnumerable<ServerConfig> configs,
        IReadOnlyCollection<string> ignored) =>
        configs
            .Where(c => c.FileName != "ERROR" &&
                        !ignored.Any(i => string.Equals(i, c.ModId, StringComparison.OrdinalIgnoreCase)))
            .ToList();

    /// <summary>
    /// The local settings files a sync sets aside: each belongs to a listed mod that is not on the ignore list and has
    /// no entry in the server's configs. The mod then falls back to its defaults, as it does on the owner's PC, so the
    /// config compare no longer counts the extra file as a difference.
    /// </summary>
    public static List<(string ModId, string FileName)> ConfigsToSetAside(IEnumerable<string> listedModIds,
        IEnumerable<ServerConfig> serverConfigs, IReadOnlyCollection<string> ignored,
        IEnumerable<(string ModId, string FileName)> local)
    {
        var listed = listedModIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var server = serverConfigs.Select(c => (c.ModId.ToLowerInvariant(), c.FileName)).ToHashSet();

        return local
            .Where(l => listed.Contains(l.ModId) &&
                        !ignored.Any(i => string.Equals(i, l.ModId, StringComparison.OrdinalIgnoreCase)) &&
                        !server.Contains((l.ModId.ToLowerInvariant(), l.FileName)))
            .ToList();
    }

    /// <summary>
    /// The configs whose file is missing or has other contents. A file that already matches is left alone.
    /// </summary>
    public static List<ServerConfig> ChangedConfigs(IEnumerable<ServerConfig> configs,
        Func<ServerConfig, string?> existingContents) =>
        configs.Where(c => existingContents(c) != c.Contents).ToList();
}

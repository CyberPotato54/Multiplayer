using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>One marker-bearing folder of the Mods folder, as the Frozen mod copies window lists it.</summary>
/// <param name="Folder">The folder name inside the Mods folder.</param>
/// <param name="Active">This folder itself is in the active mod list.</param>
/// <param name="ModActive">Another copy of the same package id is in the active mod list.</param>
public sealed record FrozenCopy(string Folder, string Name, string PackageId, bool Active, bool ModActive);

public enum FrozenRemoval { Unused, All }

public sealed record FrozenRemovalResult(IReadOnlyList<string> Moved, IReadOnlyList<string> Failed, string Destination);

/// <summary>
/// Q4: finds the folders that Sync with server made and moves them to MpModSync/removed-date. Nothing here deletes. Only
/// a folder that is a direct child of the Mods folder, holds the sync marker, is not a link and is not active ever moves.
/// A move is one rename inside one volume, so it either happens whole or not at all, and it can be undone by hand.
/// </summary>
public static class FrozenCopies
{
    public const string RemovedPrefix = "removed-";
    public const string RemovedDateFormat = "yyyy-MM-dd";

    /// <summary>
    /// True for exactly the folder names RemovedFolderFor makes: removed- and a date, and nothing else. A leftover such as
    /// removed-foo.mpold, or the staging folder of a mod named removed-foo, is not one.
    /// </summary>
    public static bool IsRemovedFolderName(string name) =>
        name.StartsWith(RemovedPrefix, StringComparison.Ordinal) &&
        name.Length == RemovedPrefix.Length + RemovedDateFormat.Length &&
        DateTime.TryParseExact(name.Substring(RemovedPrefix.Length), RemovedDateFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out _);

    /// <summary>The staging folder beside the Mods folder (the same place ModSyncClient uses).</summary>
    public static string StagingRootOf(string modsFolder) =>
        Path.Combine(Directory.GetParent(modsFolder.TrimEnd('/', '\\'))!.FullName, "MpModSync");

    /// <summary>The names of the folders directly inside modsFolder that hold the sync marker, in ordinal order.</summary>
    public static List<string> MarkedFolders(string modsFolder)
    {
        var result = new List<string>();
        if (!Directory.Exists(modsFolder)) return result;

        foreach (var dir in Directory.GetDirectories(modsFolder))
        {
            var name = Path.GetFileName(dir);
            if (name.EndsWith(ModFolderSwap.StageSuffix, StringComparison.Ordinal) ||
                name.EndsWith(ModFolderSwap.OldSuffix, StringComparison.Ordinal))
                continue;
            if (ModFolderSwap.IsMadeBySync(dir)) result.Add(name);
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }

    /// <summary>
    /// The copies a removal takes. An active copy never. Unused takes only copies whose package id is not active through
    /// another copy either. All takes every copy that is not active itself.
    /// </summary>
    public static List<FrozenCopy> Select(IEnumerable<FrozenCopy> copies, FrozenRemoval scope) =>
        copies.Where(c => !c.Active && (scope == FrozenRemoval.All || !c.ModActive)).ToList();

    public static string StateOf(FrozenCopy copy) =>
        copy.Active ? FrozenCopiesTexts.StateInUse
        : copy.ModActive ? FrozenCopiesTexts.StateSteamActive
        : FrozenCopiesTexts.StateNotInUse;

    public static string RemovedFolderFor(string stagingRoot, DateTime day) =>
        Path.Combine(stagingRoot, RemovedPrefix + day.ToString(RemovedDateFormat, CultureInfo.InvariantCulture));

    private static string Normal(string path) => Path.GetFullPath(path).TrimEnd('/', '\\');

    private static bool IsLink(string path) =>
        (new DirectoryInfo(path).Attributes & FileAttributes.ReparsePoint) != 0;

    private static bool IsDirectChildOf(string parentFull, string childFull) =>
        string.Equals(Path.GetDirectoryName(childFull)?.TrimEnd('/', '\\'), parentFull, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Moves each named folder of modsFolder into the removed folder of day. A name that is not the name of a folder
    /// found by listing modsFolder is skipped, and so is a folder that no longer exists, that holds no marker, or whose
    /// full path is in activeFolderPaths. A folder that is a symbolic link or junction, or whose resolved path is not a
    /// direct child of modsFolder, is refused and listed as failed. A move that throws is listed as failed and the
    /// rest go on. Directory.Move renames inside one volume in one step, so a failed move leaves the folder where it was.
    /// </summary>
    public static FrozenRemovalResult MoveToRemoved(string modsFolder, string stagingRoot, IEnumerable<string> folders,
        IEnumerable<string> activeFolderPaths, DateTime day)
    {
        // The active set is read once per batch: the loop below runs on the main thread, so nothing changes it between moves.
        // The caller reads the active list immediately before this call, which is the re-check for every move.
        var active = new HashSet<string>(activeFolderPaths.Select(Normal), StringComparer.OrdinalIgnoreCase);
        var root = Normal(modsFolder);
        var staging = Normal(stagingRoot);
        var destination = RemovedFolderFor(stagingRoot, day);
        var moved = new List<string>();
        var failed = new List<string>();

        // A name is taken only from a listing of the root, never from text.
        var listed = new HashSet<string>(MarkedFolders(modsFolder), StringComparer.Ordinal);

        foreach (var folder in folders)
        {
            if (folder.Length == 0 || folder == "." || folder == ".." || folder != Path.GetFileName(folder)) continue;
            if (!listed.Contains(folder)) continue;

            try
            {
                var from = Path.Combine(modsFolder, folder);
                var fullFrom = Normal(from);
                if (!Directory.Exists(from) || !ModFolderSwap.IsMadeBySync(from)) continue;
                if (active.Contains(fullFrom)) continue;

                if (!IsDirectChildOf(root, fullFrom) || IsLink(from))
                {
                    failed.Add(folder);
                    continue;
                }

                Directory.CreateDirectory(destination);
                if (IsLink(destination) || !IsDirectChildOf(staging, Normal(destination)))
                {
                    failed.Add(folder);
                    continue;
                }

                var to = UniqueIn(destination, folder);
                if (!IsDirectChildOf(Normal(destination), Normal(to)))
                {
                    failed.Add(folder);
                    continue;
                }

                try
                {
                    Directory.Move(from, to);
                }
                catch
                {
                    // A rename is whole or not at all. If it is gone from the Mods folder and is at the target, it moved.
                    if (!Directory.Exists(from) && Directory.Exists(to)) moved.Add(folder);
                    else failed.Add(folder);
                    continue;
                }

                moved.Add(folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                          or NotSupportedException or System.Security.SecurityException)
            {
                failed.Add(folder);
            }
        }

        return new FrozenRemovalResult(moved, failed, destination);
    }

    private static string UniqueIn(string destination, string folder)
    {
        var target = Path.Combine(destination, folder);
        for (var n = 2; Directory.Exists(target); n++)
        {
            if (n > 99) throw new IOException($"Too many removed copies named {folder} in {destination}.");
            target = Path.Combine(destination, $"{folder}-{n}");
        }

        return target;
    }
}

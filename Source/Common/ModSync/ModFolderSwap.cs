using System;
using System.IO;
using System.Linq;

namespace Multiplayer.Common;

public enum SwapResult { Swapped, SwappedOldNotRemoved }

/// <summary>
/// Puts a copy of one mod folder into the game's Mods folder. The copy is built in a staging folder outside the folder
/// the game scans, About last, and moved into place in one step, so a failed or interrupted copy never leaves a folder
/// that the game could load. The old copy is moved to the staging folder first and moved back if the swap fails.
/// </summary>
public static class ModFolderSwap
{
    public const string StageSuffix = ".mpsync";
    public const string OldSuffix = ".mpold";

    /// <summary>
    /// The file a sync puts at the top of each copy it makes. Only a folder that holds it is replaced by a later sync.
    /// The game compares assemblies, Defs and Patches only, so the file changes no comparison.
    /// </summary>
    public const string MarkerFile = "MpSyncCopy.txt";

    public const string MarkerText =
        "Multiplayer's Sync with server made this folder from your Steam copy of the mod.\n" +
        "A later sync replaces this folder, and every change in it, when the server's version changes.\n" +
        "Delete this file to keep the folder as your own copy: a sync then leaves it alone.\n";

    public static bool IsMadeBySync(string folder) => File.Exists(Path.Combine(folder, MarkerFile));

    /// <summary>
    /// Clears what an interrupted sync left: staged folders (also the ones an earlier build left in the Mods folder)
    /// and old copies. An old copy whose mod folder is gone is moved back, because it is then the only copy.
    /// The removed-<date> folders of the Frozen mod copies window are left alone.
    /// </summary>
    public static void ClearLeftovers(string modsFolder, string stagingRoot)
    {
        if (Directory.Exists(stagingRoot))
        {
            foreach (var dir in Directory.GetDirectories(stagingRoot))
            {
                var name = Path.GetFileName(dir);
                if (FrozenCopies.IsRemovedFolderName(name)) continue;
                if (name.EndsWith(OldSuffix, StringComparison.Ordinal))
                {
                    var target = Path.Combine(modsFolder, name[..^OldSuffix.Length]);
                    if (!Directory.Exists(target))
                    {
                        TryMove(dir, target);
                        continue;
                    }
                }

                TryDelete(dir);
            }
        }

        if (!Directory.Exists(modsFolder)) return;
        foreach (var dir in Directory.GetDirectories(modsFolder))
        {
            var name = Path.GetFileName(dir);
            if (name.EndsWith(StageSuffix, StringComparison.Ordinal) ||
                name.EndsWith(OldSuffix, StringComparison.Ordinal))
                TryDelete(dir);
        }
    }

    /// <param name="replacesLocal">True when the plan expects a frozen copy at the target.</param>
    /// <param name="copyFile">Copies one file (from, to); File.Copy when null. The tests inject a failure here.</param>
    public static SwapResult Replace(string source, string target, string stagingRoot, bool replacesLocal,
        Action<string, string>? copyFile = null)
    {
        if (Directory.Exists(target) && !(replacesLocal && IsMadeBySync(target)))
            throw new IOException($"The folder {target} is in the way: it is not a copy this sync made. " +
                                  "Remove or rename it, then sync again.");

        var name = Path.GetFileName(target);
        var staged = Path.Combine(stagingRoot, name + StageSuffix);
        var old = Path.Combine(stagingRoot, name + OldSuffix);

        Directory.CreateDirectory(stagingRoot);
        if (Directory.Exists(staged)) Directory.Delete(staged, true);
        if (Directory.Exists(old)) Directory.Delete(old, true);

        try
        {
            CopyDirectory(source, staged, copyFile ?? ((a, b) => File.Copy(a, b, true)), true);
            File.WriteAllText(Path.Combine(staged, MarkerFile), MarkerText);
        }
        catch
        {
            TryDelete(staged);
            throw;
        }

        try
        {
            if (Directory.Exists(target)) Directory.Move(target, old);
            Directory.Move(staged, target);
        }
        catch
        {
            if (!Directory.Exists(target) && Directory.Exists(old)) TryMove(old, target);
            TryDelete(staged);
            throw;
        }

        if (!Directory.Exists(old)) return SwapResult.Swapped;
        return TryDelete(old) ? SwapResult.Swapped : SwapResult.SwappedOldNotRemoved;
    }

    private static void CopyDirectory(string from, string to, Action<string, string> copyFile, bool top)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
            copyFile(file, Path.Combine(to, Path.GetFileName(file)));

        // The top level copies About last: a folder that holds About/About.xml is one the game takes for a mod.
        var dirs = Directory.GetDirectories(from)
            .OrderBy(d => top && string.Equals(Path.GetFileName(d), "About", StringComparison.OrdinalIgnoreCase)
                ? 1
                : 0)
            .ThenBy(d => d, StringComparer.Ordinal)
            .ToList();
        foreach (var dir in dirs)
            CopyDirectory(dir, Path.Combine(to, Path.GetFileName(dir)), copyFile, false);
    }

    private static bool TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void TryMove(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}

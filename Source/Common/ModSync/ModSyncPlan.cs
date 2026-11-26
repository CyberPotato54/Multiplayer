using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>One mod of the server's list with its compared files and every installed copy of its package id.</summary>
public sealed record ModSyncEntry(string PackageId, IReadOnlyDictionary<string, int> ServerFiles,
    IReadOnlyList<ModCopy> Copies, bool HasWorkshopId = true);

/// <summary>Copy the Steam folder SourceFolder into the game's Mods folder as TargetFolder.</summary>
public sealed record ModCopyAction(string PackageId, string SourceFolder, string TargetFolder, bool ReplacesLocal);

/// <summary>
/// What Sync with server does with the server's list. NotSyncable holds Ludeon mods and the fork when no installed
/// copy matches: a sync never copies them, so the player fixes them another way.
/// </summary>
public sealed record ModSyncPlan(
    IReadOnlyList<ModCopyAction> Copies,
    IReadOnlyList<string> AlreadyLocal,
    IReadOnlyList<string> AskOwner,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> LocalConflicts,
    IReadOnlyList<string> NotSyncable,
    IReadOnlyDictionary<string, string>? ConflictFolders = null,
    IReadOnlyCollection<string>? NoWorkshopId = null,
    IReadOnlyCollection<string>? UnmarkedSteamName = null)
{
    public const string AskOwnerText = "Ask the owner: Steam no longer has the version the server uses.";

    /// <summary>
    /// The conflict line for a local folder with the Steam folder's name and no sync marker. A copy that a build before
    /// the marker made looks the same as the player's own copy, so the player decides.
    /// </summary>
    public static string UnmarkedText(string folder) =>
        $"your copy in the folder {folder} has another version and no {ModFolderSwap.MarkerFile}. If an earlier Sync " +
        "made it, delete the folder, then sync again. If you changed it, move it out of the Mods folder first";

    public bool NothingToCopy => Copies.Count == 0;

    /// <summary>True when no listed mod is left that a sync cannot settle.</summary>
    public bool CanSync =>
        AskOwner.Count == 0 && Missing.Count == 0 && LocalConflicts.Count == 0 && NotSyncable.Count == 0;

    /// <summary>The rule of the Sync window: the plan settles, the version matches and there is something to do.
    /// The caller adds <c>&& !Copying</c>, a state of the window.</summary>
    public static bool CanStart(ModSyncPlan plan, bool versionDiffers, int serverModCount) =>
        plan.CanSync && !versionDiffers && (!plan.NothingToCopy || serverModCount > 0);

    /// <summary>One line per mod the sync copies or cannot settle, with the player-facing name from nameOf.</summary>
    public IReadOnlyList<string> Describe(Func<string, string> nameOf)
    {
        var lines = new List<string>();
        foreach (var copy in Copies)
            lines.Add($"{nameOf(copy.PackageId)}: " +
                      (copy.ReplacesLocal
                          ? "replace your frozen copy from your Steam copy"
                          : "copy from your Steam copy"));
        lines.AddRange(AskOwner.Select(id => $"{nameOf(id)}: {AskOwnerText}"));
        lines.AddRange(Missing.Select(id => $"{nameOf(id)}: " +
            ModCopyMatch.Text(ModMatchReason.Missing, null, NoWorkshopId?.Contains(id) != true)));
        lines.AddRange(LocalConflicts.Select(id =>
        {
            if (UnmarkedSteamName != null && UnmarkedSteamName.Contains(id) &&
                ConflictFolders != null && ConflictFolders.TryGetValue(id, out var own))
                return $"{nameOf(id)}: {UnmarkedText(own)}";

            var folder = ConflictFolders != null && ConflictFolders.TryGetValue(id, out var f)
                ? $"the folder {f}"
                : "the Mods folder";
            return $"{nameOf(id)}: your own copy in {folder} has another version; remove it, then sync again";
        }));
        lines.AddRange(NotSyncable.Select(id => $"{nameOf(id)}: " + NotSyncableText(id)));
        return lines;
    }

    public const string ForkNotSyncableText =
        "a sync does not copy the Multiplayer mod; Steam updates it, and Update now asks Steam for the server's build at once";

    public const string LudeonNotSyncableText =
        "a sync does not copy the game or its expansions; update the game in Steam, and verify the game files if a " +
        "file differs. If you do not own this expansion, take it off the list with the owner";

    public static string NotSyncableText(string packageId) =>
        ForkIds.IsFork(packageId) || ForkIds.IsUpstream(packageId)
            ? ForkNotSyncableText
            : LudeonNotSyncableText;

    /// <summary>The line of the Sync window when the RimWorld version differs: a sync cannot change it.</summary>
    public static string VersionDiffersText(string serverVersion, string localVersion) =>
        $"RimWorld {localVersion} here, {serverVersion} on the server. A sync cannot change the game version: update " +
        "RimWorld, or ask the owner to re-pin the server on your version.";

    /// <summary>
    /// Ludeon's mods (the game and its expansions), the fork and the upstream Multiplayer mod: a sync never copies them.
    /// </summary>
    public static bool NeverCopied(string packageId) =>
        packageId.StartsWith("ludeon.", StringComparison.OrdinalIgnoreCase) ||
        ForkIds.IsFork(packageId) ||
        ForkIds.IsUpstream(packageId);

    /// <summary>
    /// After a clean join: true when the server holds the list and any active mod other than Ludeon's and the fork is
    /// still a Workshop copy, so the player is offered to freeze it.
    /// </summary>
    public static bool ShouldOfferFreeze(bool serverHoldsList,
        IEnumerable<(string PackageId, bool WorkshopCopy)> active, bool inBootstrap = false, bool alreadyShown = false) =>
        serverHoldsList && !inBootstrap && !alreadyShown &&
        active.Any(m => m.WorkshopCopy && !NeverCopied(m.PackageId));

    /// <summary>
    /// One entry per package id of the server's list, in the list's order. A package id listed again, in any letter
    /// case, is skipped, so serverFilesOf and copiesOf run once per mod however often a list names it (final sweep
    /// L-6: copiesOf hashes every installed copy).
    /// </summary>
    public static List<ModSyncEntry> Entries(IEnumerable<(string PackageId, bool HasWorkshopId)> listed,
        Func<string, IReadOnlyDictionary<string, int>> serverFilesOf, Func<string, IReadOnlyList<ModCopy>> copiesOf)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<ModSyncEntry>();
        foreach (var (packageId, hasWorkshopId) in listed)
        {
            if (packageId == null || !seen.Add(packageId)) continue;
            entries.Add(new ModSyncEntry(packageId, serverFilesOf(packageId), copiesOf(packageId), hasWorkshopId));
        }

        return entries;
    }

    public static ModSyncPlan Build(IReadOnlyList<ModSyncEntry> serverList)
    {
        var copies = new List<ModCopyAction>();
        var alreadyLocal = new List<string>();
        var askOwner = new List<string>();
        var missing = new List<string>();
        var conflicts = new List<string>();
        var notSyncable = new List<string>();
        var conflictFolders = new Dictionary<string, string>();
        var noWorkshopId = new List<string>();
        var unmarked = new List<string>();

        foreach (var entry in serverList)
        {
            var reason = ModCopyMatch.Reason(entry.ServerFiles, entry.Copies);

            if (NeverCopied(entry.PackageId))
            {
                if (reason is ModMatchReason.Differs or ModMatchReason.Missing)
                    notSyncable.Add(entry.PackageId);
                continue;
            }

            switch (reason)
            {
                case ModMatchReason.MatchesLocal:
                    alreadyLocal.Add(entry.PackageId);
                    break;
                case ModMatchReason.Differs:
                    askOwner.Add(entry.PackageId);
                    break;
                case ModMatchReason.Missing:
                    missing.Add(entry.PackageId);
                    if (!entry.HasWorkshopId) noWorkshopId.Add(entry.PackageId);
                    break;
                default:
                    var steam = entry.Copies.First(c =>
                        c.Kind == CopyKind.Steam && ModCopyMatch.Matches(entry.ServerFiles, c));
                    var locals = entry.Copies.Where(c => c.Kind == CopyKind.Local).ToList();
                    // Only a copy that a sync made is replaced. A player's own folder with the Steam folder's name
                    // (hand-made, or converted to local by a mod manager) is a conflict and is kept (final sweep L-7).
                    var replaces = locals.Any(c => c.FolderName == steam.FolderName && c.MadeBySync);
                    if (locals.Count > 0 && !replaces)
                    {
                        conflicts.Add(entry.PackageId);
                        conflictFolders[entry.PackageId] = string.Join(", ", locals.Select(c => c.FolderName));
                        // A frozen copy from a build before the marker looks like this
                        if (locals.Count == 1 && locals[0].FolderName == steam.FolderName)
                            unmarked.Add(entry.PackageId);
                    }
                    else
                        copies.Add(new ModCopyAction(entry.PackageId, steam.FolderName, steam.FolderName, replaces));
                    break;
            }
        }

        return new ModSyncPlan(copies, alreadyLocal, askOwner, missing, conflicts, notSyncable,
            conflictFolders, noWorkshopId, unmarked);
    }
}

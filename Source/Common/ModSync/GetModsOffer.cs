using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

/// <summary>A mod of a server list that the Get the server's mods button can download.</summary>
public readonly record struct GetModsItem(string PackageId, string Name, ulong WorkshopId);

/// <summary>One installed copy of a mod, read from the player's Mods and Steam folders.</summary>
public readonly record struct InstalledModCopy(string PackageId, string Name, ulong WorkshopId, bool Active);

public enum GetModsMode : byte
{
    None,

    /// <summary>Subscribe to what the list in the window holds, as the button does today.</summary>
    TodaysSubscribe,

    /// <summary>Download the planned list's mods and leave the active mods as they are.</summary>
    DownloadOnly,

    /// <summary>Download the verified list's mods, then run Sync with server.</summary>
    DownloadThenSync
}

/// <summary>The decisions of the Get the server's mods button, free of the game and of Steam.</summary>
public static class GetModsOffer
{
    public static List<GetModsItem> ItemsOf(IEnumerable<PlannedModData> planned) =>
        planned.Select(p => new GetModsItem(p.packageId, p.name, p.workshopId)).ToList();

    /// <summary>
    /// The listed mods that are not installed. Ludeon's mods and the fork are skipped, a package id listed again in any
    /// letter case counts once, and a mod without a Workshop id stays in the result.
    /// </summary>
    public static List<GetModsItem> Missing(IEnumerable<GetModsItem> listed, Func<string, bool> installed)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<GetModsItem>();
        foreach (var item in listed)
        {
            if (item.PackageId == null || ModSyncPlan.NeverCopied(item.PackageId)) continue;
            if (!seen.Add(item.PackageId)) continue;
            if (!installed(item.PackageId)) result.Add(item);
        }

        return result;
    }

    /// <summary>
    /// <see cref="Missing"/>, read again once when the first read finds a mod with a Workshop id missing. A cached read can
    /// only say "missing" too often (a mod downloaded since), so only that answer is worth the rebuild. reread returns
    /// true when the installed mods were read again; the list is then recomputed from the fresh reads.
    /// </summary>
    public static List<GetModsItem> MissingRechecked(IReadOnlyCollection<GetModsItem> listed,
        Func<string, bool> installed, Func<bool> reread)
    {
        var missing = Missing(listed, installed);
        if (WithWorkshopId(missing) == 0) return missing;
        return reread() ? Missing(listed, installed) : missing;
    }

    public static int WithWorkshopId(IEnumerable<GetModsItem> items) => items.Count(i => i.WorkshopId != 0);

    /// <summary>
    /// A verified list (the pin) downloads, then syncs. An unverified list that misses mods with a Workshop id keeps
    /// today's Subscribe button for them. Only when it misses none does a verified planned list with mods to get turn
    /// the button into a download.
    /// </summary>
    public static GetModsMode ForJoinWindow(bool listVerified, int listMissingWithId, bool plannedVerified,
        int plannedMissingWithId)
    {
        if (listVerified) return GetModsMode.DownloadThenSync;
        if (listMissingWithId > 0) return GetModsMode.TodaysSubscribe;
        return plannedVerified && plannedMissingWithId > 0 ? GetModsMode.DownloadOnly : GetModsMode.TodaysSubscribe;
    }

    /// <summary>Without Steam the downloads cannot start, so the refusal window offers no button.</summary>
    public static GetModsMode ForRefusal(bool steamRunning, bool plannedVerified, int plannedMissingWithId) =>
        steamRunning && plannedVerified && plannedMissingWithId > 0 ? GetModsMode.DownloadOnly : GetModsMode.None;

    /// <summary>Without Steam the downloads cannot start, so the clean join offers nothing.</summary>
    public static bool ForCleanJoin(bool steamRunning, bool plannedVerified, int plannedMissingWithId, bool alreadyOffered) =>
        steamRunning && plannedVerified && plannedMissingWithId > 0 && !alreadyOffered;

    public static string? DisabledReason(bool steamRunning, int missingWithId)
    {
        if (!steamRunning) return GetModsTexts.NoSteam;
        return missingWithId == 0 ? GetModsTexts.NothingMissing : null;
    }
}

public static class PlannedModReport
{
    /// <summary>
    /// Every installed copy with a Workshop id whose package id the planned list names, in the installed order, up to
    /// the packet's limit. The package id is the planned spelling and the name is cut as the packet writer needs. A
    /// copy whose package id is longer than the packet allows is left out.
    /// </summary>
    public static ReportedModCopy[] Copies(IEnumerable<PlannedModData> planned, IEnumerable<InstalledModCopy> installed)
    {
        var spelling = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in planned)
            if (p.packageId != null) spelling.TryAdd(p.packageId, p.packageId);

        var result = new List<ReportedModCopy>();
        foreach (var copy in installed)
        {
            if (result.Count >= ClientPlannedModIdsPacket.MaxCopies) break;
            if (copy.WorkshopId == 0 || copy.PackageId == null || !spelling.TryGetValue(copy.PackageId, out var id))
                continue;
            if (Encoding.UTF8.GetByteCount(id) > PlannedModData.MaxPackageIdBytes) continue;
            result.Add(new ReportedModCopy
            {
                packageId = id,
                name = PlannedModListFile.CutName(copy.Name ?? ""),
                workshopId = copy.WorkshopId,
                active = copy.Active
            });
        }

        return result.ToArray();
    }
}

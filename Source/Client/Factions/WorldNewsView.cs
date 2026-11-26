#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The History tab's list of world news (spec 6.8, W5). A colony player's tab lists the own archive together with the
/// spectator's entries whose route at display time (<see cref="ArchiveRouting.DisplayRouteOf(IArchivable)"/>) is the viewer's colony
/// or world-wide and that are not marked spectator-only, in the id order the archives sort by. This is display only:
/// nothing moves between archives, and the tab's pins act on the own archive (<c>Archive.Pin</c> does nothing for an
/// entry the archive does not hold). Besides the two letter patches this is the only reader of the local faction.
/// </summary>
public static class WorldNewsView
{
    /// <summary>
    /// The longest time in real seconds a merged list is kept while the archives keep their counts and the viewer stays.
    /// A command can destroy a thing while the game is paused and no count changes, so a key on the game tick alone
    /// would keep a stale route. The same bound covers the other changes the key does not see: an archive at its cap
    /// that drops one entry as it adds one, a new spectator-only mark, and a change in the real player factions. The
    /// clock is the interface's real-time clock and is never written to synced state.
    /// </summary>
    public const float RebuildSeconds = 1f;

    // One merged list per own archive. The table holds an entry only while its archive is alive, so the list of an ended
    // game does not keep that game in memory.
    private static readonly ConditionalWeakTable<Archive, Cached> cache = new();

    private sealed class Cached
    {
        public float builtAt;
        public Archive? spectator;
        public int viewerId;
        public int ownCount;
        public int spectatorCount;
        public List<IArchivable>? list;
    }

    /// <summary>
    /// What the History tab lists for <paramref name="archive"/>. Without a client, outside a multifaction game, while
    /// the viewer (<c>Multiplayer.RealPlayerFaction</c>) is null or the spectator, and when the spectator's archive is
    /// missing or is <paramref name="archive"/>, it is the archive's own list. Otherwise it is the merge of the own list
    /// and the spectator's (<see cref="WorldNewsMerge.Merge{T}"/>). The merge is kept per own archive and made again when
    /// either list's count, the viewer or the spectator's archive changes, or <see cref="RebuildSeconds"/> after the last
    /// merge. A spectator entry whose display route throws is left out and logged once. A fault outside one entry's
    /// route gives the own list for the interval and is logged once.
    /// </summary>
    public static List<IArchivable> ListFor(Archive archive)
    {
        var own = archive.ArchivablesListForReading;

        // Multiplayer.RealPlayerFaction dereferences the game when there is a client, so the game is checked first.
        var game = Multiplayer.game;
        if (Multiplayer.Client == null || game?.gameComp is not { multifaction: true }) return own;

        var viewer = Multiplayer.RealPlayerFaction;
        var worldComp = game.worldComp;
        if (viewer == null || worldComp == null || viewer == worldComp.spectatorFaction) return own;

        var spectatorArchive = ArchiveRouting.SpectatorArchive();
        if (spectatorArchive == null || spectatorArchive == archive) return own;

        var spectatorList = spectatorArchive.ArchivablesListForReading;
        var now = UnityEngine.Time.realtimeSinceStartup;
        var cached = cache.GetOrCreateValue(archive);
        if (cached.list != null && now - cached.builtAt < RebuildSeconds && cached.spectator == spectatorArchive &&
            cached.viewerId == viewer.loadID && cached.ownCount == own.Count && cached.spectatorCount == spectatorList.Count)
            return cached.list;

        // Read once for the whole merge.
        var viewerId = viewer.loadID;
        try
        {
            var spectatorId = worldComp.spectatorFaction?.loadID;
            var real = ArchiveRouting.RealPlayerIds();
            var marks = worldComp.spectatorOnlyNews;
            cached.list = WorldNewsMerge.Merge(own, spectatorList, KeyOf,
                e => Shows(e, spectatorId, real, marks, viewerId));
        }
        catch (Exception e)
        {
            // A fault outside one entry's route gives the own list for the interval, so the tab neither throws nor
            // retries on every frame.
            Log.ErrorOnce($"MP: The History tab lists the own archive only: the merge failed: {e}", MergeFailedKey);
            cached.list = own;
        }

        cached.builtAt = now;
        cached.spectator = spectatorArchive;
        cached.viewerId = viewerId;
        cached.ownCount = own.Count;
        cached.spectatorCount = spectatorList.Count;
        return cached.list;
    }

    // Whether a spectator entry shows for the viewer. The entries can be arbitrarily old, so a route that throws on one
    // stale entry (for example a part of an ended, cleaned-up quest) leaves out that entry and logs once, and the rest of
    // the page is listed. The merge has already read the entry's sort key, so reading it here does not throw.
    private static bool Shows(IArchivable entry, int? spectatorId, List<int> real, SpectatorNewsMarks? marks, int viewerId)
    {
        var key = KeyOf(entry);
        try
        {
            return WorldNewsMerge.Shows(ArchiveRouting.DisplayRouteOf(entry, spectatorId, real),
                marks != null && marks.Contains(entry.GetUniqueLoadID()), viewerId);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"MP: The History tab leaves out {entry.GetType().Name} {key}: its display route failed: {e}",
                ErrorKey(entry.GetType().FullName, key));
            return false;
        }
    }

    private const int MergeFailedKey = 0x574E5601;

    // The same key for the same entry on every call: its type name and its sort key, hashed without the runtime's
    // string hash.
    private static int ErrorKey(string? typeName, int key)
    {
        unchecked
        {
            var hash = 0x574E5600;
            foreach (var c in typeName ?? "") hash = hash * 31 + c;
            return hash * 31 + key;
        }
    }

    /// <summary>
    /// The id an archive sorts by in multiplayer (<c>SortArchivablesById</c>, Client/Patches/Determinism.cs): the
    /// dialog's, letter's or message's ID, else the creation tick.
    /// </summary>
    public static int KeyOf(IArchivable item) => item switch
    {
        ArchivedDialog dialog => dialog.ID,
        Letter letter => letter.ID,
        Message message => message.ID,
        _ => item.CreatedTicksGame,
    };
}

/// <summary>
/// The History tab's messages page reads <c>Find.Archive.ArchivablesListForReading</c> once (decompile
/// RimWorld/MainTabWindow_History.cs:159) and lists, counts and describes entries from that list. The read becomes a call
/// of <see cref="WorldNewsView.ListFor"/> with the same archive on the stack. Outside a colony's multifaction game the
/// view returns the archive's own list, so the page is unchanged at the main menu, in single player and in a game
/// without multifaction.
/// </summary>
[HarmonyPatch(typeof(MainTabWindow_History), "DoMessagesPage")]
public static class HistoryTabWorldNewsPatch
{
    static readonly MethodInfo ListForReading =
        AccessTools.PropertyGetter(typeof(Archive), nameof(Archive.ArchivablesListForReading));

    static readonly MethodInfo ListFor = AccessTools.Method(typeof(WorldNewsView), nameof(WorldNewsView.ListFor));

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
    {
        var patched = 0;

        foreach (var inst in insts)
        {
            if (inst.operand as MethodInfo == ListForReading)
            {
                inst.opcode = OpCodes.Call;
                inst.operand = ListFor;
                patched++;
            }

            yield return inst;
        }

        if (patched == 0)
            Log.Error("MP: Couldn't find Archive.ArchivablesListForReading in MainTabWindow_History.DoMessagesPage. Was the original method changed?");
    }
}

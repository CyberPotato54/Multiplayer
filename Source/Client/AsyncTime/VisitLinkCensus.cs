using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Patches;
using Multiplayer.Client.Util;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.AsyncTime;

/// <summary>
/// The census of the visit link (addendum 3.5, Task 19), the one place that reads the game for the link. TickPatch.DoTick
/// runs it at every CensusInterval Timer value, between ConstantTicker.Tick and Timer += 1, on every client, also while
/// simulating and in a replay. It maps maps and pawns to plain observations by map id and faction id and leaves every
/// decision to VisitLinkObservations and VisitLinkRules. It reads only the fields of addendum 3.5 "What the census may
/// read": never the local faction, the viewed map, the session, the settings or the game's tick count, and it draws no
/// random number and makes no thing, letter or message (CensusReadsTest).
/// </summary>
public static class VisitLinkCensus
{
    /// <summary>
    /// The running limit the rig's visit-limit verb sets (Task 25b), null in production. The census builds its input
    /// with it in place of VisitLinkRules.MaxRunningTicks, and the link reading shows it. Only HarnessDriver assigns it.
    /// </summary>
    public static int? MaxRunningOverride;

    /// <summary>
    /// This client's counters since the last load or join, for the rig and the strip. Not saved and never compared
    /// across clients, apart from LastInputHash and LastVisitors, which are equal on every client at one Timer value.
    /// </summary>
    public static class Stats
    {
        public static int Runs, Started, Ended, Suspended, Resumed, FixUps, Faults;

        /// <summary>EndLink, KeepLink or LinkAgain from a sender outside the pair (VL6, Task 24).</summary>
        public static int SenderRefused;

        public static string LastEndReason; // null until a link ends
        public static int LastInputHash;

        /// <summary>The visitor counts of the last census input; null until the first census since the load.</summary>
        public static IReadOnlyDictionary<VisitKey, int> LastVisitors;

        public static void Reset()
        {
            Runs = Started = Ended = Suspended = Resumed = FixUps = Faults = SenderRefused = 0;
            LastEndReason = null;
            LastInputHash = 0;
            LastVisitors = null;
        }
    }

    public static void Run(int timer)
    {
        // Steps 1 and 2. Every client takes the same shortcut, so the digest entry below is skipped on all of them.
        if (Multiplayer.Client == null) return;
        var links = Multiplayer.game?.worldComp?.visitLinks;
        var gameComp = Multiplayer.game?.gameComp;
        if (links == null || gameComp == null) return;

        var state = links.State;
        var enabled = gameComp.asyncTime && gameComp.multifaction && gameComp.visitLink;
        if (!enabled && state.Edges.Count == 0 && state.Dismissed.Count == 0 && state.Declined.Count == 0 &&
            state.Requests.Count == 0)
            return;

        // Step 3, rule 4: no command runs and no tick is in progress here, so a synced call reached from the census
        // would send a command from every client.
        var dontSyncBefore = Multiplayer.dontSync;
        Multiplayer.dontSync = true;
        try
        {
            // Steps 4 and 5: the maps by id, each map's parent and home test, the colonists of each host map, the real
            // factions and the speeds.
            var maps = Find.Maps.OrderBy(m => m.uniqueID).ToList();
            var real = PlayerFactions.AllReal().ToList();
            var factions = new Dictionary<int, Faction>();
            foreach (var faction in real)
                factions[faction.loadID] = faction;

            var observations = new List<MapObservation>(maps.Count);
            var speeds = new SortedDictionary<int, byte>();
            foreach (var map in maps)
            {
                var parent = map.ParentFaction;
                if (parent != null) factions[parent.loadID] = parent;
                var isHome = MapRouting.IsHomeOf(map, parent);
                var colonists = isHome && PlayerFactions.IsReal(parent) ? ColonistFactionIds(map) : Array.Empty<int>();
                observations.Add(new MapObservation(map.uniqueID, parent?.loadID, isHome, colonists));
                if (map.AsyncTime() is { } time)
                    speeds[map.uniqueID] = (byte)time.DesiredTimeSpeed;
            }

            // Step 6: the groups, the running counts and the suspended edges before the rules change them.
            var before = links.Index.Groups.ToList();
            var ran = state.Edges.ToDictionary(p => p.Key, p => p.Value.RunningTicks);
            var suspendedBefore = new HashSet<VisitKey>(state.Edges.Where(p => p.Value.Suspended).Select(p => p.Key));

            var input = VisitLinkObservations.Build(timer, enabled, observations, real.Select(f => f.loadID),
                state.Edges.Keys.ToList(), (host, visitor) => IsHostile(factions, host, visitor), speeds,
                MaxRunningOverride ?? VisitLinkRules.MaxRunningTicks);
            var result = VisitLinkRules.Census(state, input);

            // Step 7: the start rule over the parts a change joins, the joined home and the fix-up.
            var after = links.Index.Groups;
            var joinedHomes = result.Changes.Where(c => c.Kind == VisitChangeKind.JoinedHome).Select(c => c.MapId)
                .ToList();
            var writes = VisitLinkRules.SpeedsAfterCensus(before, after, speeds, joinedHomes);
            var speedsNow = new SortedDictionary<int, byte>(speeds);
            foreach (var map in maps)
            {
                if (!writes.TryGetValue(map.uniqueID, out var speed) || !speeds.ContainsKey(map.uniqueID)) continue;
                WriteSpeed(map, speed);
                speedsNow[map.uniqueID] = speed;
            }

            LogFixUps(before, after, writes);

            // Step 8: under LowestWins each map whose group set changed takes the lowest vote over its group after
            // (Task 22). Under the other modes a split leaves each part as it is (addendum 3.4).
            if (gameComp.IsLowestWins)
                foreach (var split in VisitLinkVotes.AfterCensus(before, after))
                    speedsNow[split.Key] = split.Value;

            // Step 9: one log line per change, and the notices.
            Report(result, state, input, ran, suspendedBefore, observations, speedsNow);

            // Step 10: the record and the speeds join the desync check at the census where a divergence starts. The
            // method keeps the high 32 bits only.
            Multiplayer.game.sync.TryAddCommandRandomState(((ulong)(uint)VisitLinkRules.Digest(state, speedsNow)) << 32);

            // Step 11.
            Stats.LastInputHash = VisitLinkObservations.InputHash(input);
            Stats.LastVisitors = input.Visitors;
            Stats.Runs++;
        }
        catch (Exception e)
        {
            // Deviation 20: the census runs outside the try of TickTickable. The rules are deterministic, so every
            // client takes this path at the same Timer value.
            Stats.Faults++;
            MpLog.Error($"Visit link census failed at timer {timer}: {e}");
        }
        finally
        {
            Multiplayer.dontSync = dontSyncBefore;
        }
    }

    // The faction ids of the living, free, non-slave, humanlike colonists of any player faction spawned on the map, one
    // per pawn. The result is a count per faction, so the order of the pawn list does not matter.
    private static int[] ColonistFactionIds(Map map)
    {
        var ids = new List<int>();
        foreach (var pawn in map.mapPawns.AllPawnsSpawned)
            if (!pawn.Dead && ValidatePawnPatch.IsFreeNonSlaveColonistAnyFaction(pawn))
                ids.Add(pawn.Faction.loadID);
        return ids.ToArray();
    }

    // The relation kind between the host map's parent and the visitor faction. A faction that is not known here has no
    // relation to read.
    private static bool IsHostile(Dictionary<int, Faction> factions, int hostFactionId, int visitorFactionId) =>
        hostFactionId != visitorFactionId &&
        factions.TryGetValue(hostFactionId, out var host) && factions.TryGetValue(visitorFactionId, out var visitor) &&
        host.RelationWith(visitor, allowNull: true)?.kind == FactionRelationKind.Hostile;

    // Each listed map takes its speed alone. SpeedsAfterCensus lists every map whose speed changes, so no write
    // propagates.
    private static void WriteSpeed(Map map, byte speed) => map.AsyncTime().SetSpeedNoPropagation((TimeSpeed)speed);

    // A group that is the same set before and after the census, whose maps still had different desired speeds (a writer
    // outside the setter ran), took the start rule: one VL5 line per such group, with the group's map ids.
    private static void LogFixUps(IReadOnlyList<int[]> before, IReadOnlyList<int[]> after,
        SortedDictionary<int, byte> writes)
    {
        foreach (var group in after)
        {
            if (!before.Any(b => b.SequenceEqual(group))) continue;
            var written = group.Where(writes.ContainsKey).ToList();
            if (written.Count == 0) continue;
            Stats.FixUps++;
            MpLog.Log(VisitLinkLog.SpeedsDiffered(writes[written[0]], group));
        }
    }

    // Step 9, in the order of the changes. The map of a VL3 or VL4 line is the edge's host map. VL3 marks a new
    // suspension: an edge that started suspended, or a home that a held map joined, once per edge and census.
    private static void Report(CensusResult result, VisitLinkState state, CensusInput input,
        Dictionary<VisitKey, int> ran, HashSet<VisitKey> suspendedBefore, List<MapObservation> observations,
        SortedDictionary<int, byte> speedsNow)
    {
        var parents = observations.ToDictionary(o => o.MapId, o => o.ParentFactionId ?? -1);
        var suspendedNow = new HashSet<VisitKey>();

        foreach (var change in result.Changes)
        {
            var key = change.Key;
            var hostFaction = parents.TryGetValue(key.HostMapId, out var parent) ? parent : -1;
            var speed = speedsNow.TryGetValue(key.HostMapId, out var s) ? s : -1;
            state.Edges.TryGetValue(key, out var edge);

            switch (change.Kind)
            {
                case VisitChangeKind.Started:
                    Stats.Started++;
                    var homes = edge?.HomeMapIds ??
                                (input.HomeMaps.TryGetValue(key.VisitorFactionId, out var h) ? h : Array.Empty<int>());
                    MpLog.Log(VisitLinkLog.Started(key.HostMapId, key.VisitorFactionId, homes, speed));
                    VisitLinkNotices.Offer(new VisitNotice(VisitNoticeKind.Started, key.HostMapId, hostFaction,
                        key.VisitorFactionId, "", speed));
                    break;
                case VisitChangeKind.Ended:
                    Stats.Ended++;
                    Stats.LastEndReason = change.Reason;
                    MpLog.Log(VisitLinkLog.Ended(key.HostMapId, key.VisitorFactionId, change.Reason,
                        ran.TryGetValue(key, out var ranTicks) ? ranTicks : 0));
                    VisitLinkNotices.Offer(new VisitNotice(VisitNoticeKind.Ended, key.HostMapId, hostFaction,
                        key.VisitorFactionId, change.Reason, speed));
                    break;
                case VisitChangeKind.Resumed:
                    Stats.Resumed++;
                    MpLog.Log(VisitLinkLog.Resumed(key.HostMapId));
                    break;
            }

            if ((change.Kind is VisitChangeKind.Started or VisitChangeKind.JoinedHome) && edge is { Suspended: true } &&
                !suspendedBefore.Contains(key) && suspendedNow.Add(key))
            {
                Stats.Suspended++;
                MpLog.Log(VisitLinkLog.Suspended(key.HostMapId));
            }
        }
    }

    // A speed command's VL3 lines (Task 22): one for each edge that the record lists as suspended after the command and
    // did not before, with the edge's host map as in Report. Both lists come from VisitLinkRules.SuspendedKeys, so a
    // reassert of a held map logs nothing.
    internal static void LogNewSuspensions(IReadOnlyList<VisitKey> before, IReadOnlyList<VisitKey> after)
    {
        foreach (var key in after)
        {
            if (before.Contains(key)) continue;
            Stats.Suspended++;
            MpLog.Log(VisitLinkLog.Suspended(key.HostMapId));
        }
    }
}

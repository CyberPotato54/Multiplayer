using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

public sealed record CensusInput(int Timer, bool Enabled, IReadOnlyCollection<int> LiveMapIds,
    IReadOnlyCollection<int> LiveFactionIds, IReadOnlyDictionary<VisitKey, int> Visitors,
    IReadOnlyDictionary<int, int[]> HomeMaps, ICollection<VisitKey> HostilePairs,
    IReadOnlyDictionary<int, byte> Speeds, int MaxRunningTicks = VisitLinkRules.MaxRunningTicks);

public enum VisitChangeKind { Started, Ended, Dismissed, Declined, Resumed, JoinedHome }

public readonly record struct VisitChange(VisitChangeKind Kind, VisitKey Key, string Reason, int MapId = -1);

public sealed record CensusResult(IReadOnlyList<VisitChange> Changes);

/// <summary>
/// The visit link's rules without a game type: what the census does to the record, the groups the record gives, the
/// start rule for speeds, the speed request and who may end a link. Every output list is in key order.
/// </summary>
public static class VisitLinkRules
{
    public const int CensusInterval = 60, LingerTicks = 300, MaxRunningTicks = 72000, WarnTicks = 7200;

    /// <summary>The Lowest of an entry that holds only a vote's mark: no MapTimeSpeed of that Timer value.</summary>
    public const byte NoRequest = byte.MaxValue;

    public const string ReasonVisitorsLeft = "visitors left";
    public const string ReasonTimeLimit = "time limit";
    public const string ReasonEndedByHost = "ended by host";
    public const string ReasonEndedByVisitor = "ended by visitor";
    public const string ReasonWar = "colonies at war";
    public const string ReasonMapGone = "map gone";
    public const string ReasonSwitchedOff = "switched off";

    /// <summary>The 11 steps of addendum 3.5, in this order and in sorted key order.</summary>
    public static CensusResult Census(VisitLinkState state, CensusInput input)
    {
        var changes = new List<VisitChange>();
        state.Revision++;
        var liveMaps = new SortedSet<int>(input.LiveMapIds);
        var liveFactions = new SortedSet<int>(input.LiveFactionIds);

        // Step 1: drop what names a map or faction that is gone.
        foreach (var key in state.Edges.Keys.ToList())
        {
            var edge = state.Edges[key];
            var homes = edge.HomeMapIds.Where(liveMaps.Contains).ToArray();
            var gone = !liveMaps.Contains(key.HostMapId) || !liveFactions.Contains(key.VisitorFactionId) ||
                       (edge.HomeMapIds.Length > 0 && homes.Length == 0);
            if (gone)
            {
                state.Edges.Remove(key);
                changes.Add(new VisitChange(VisitChangeKind.Ended, key, ReasonMapGone));
            }
            else
                edge.HomeMapIds = homes;
        }

        foreach (var key in state.Dismissed.Keys.ToList())
            if (!liveMaps.Contains(key.HostMapId) || !liveFactions.Contains(key.VisitorFactionId))
                state.Dismissed.Remove(key);
        state.Declined.RemoveWhere(k => !liveMaps.Contains(k.HostMapId) || !liveFactions.Contains(k.VisitorFactionId));
        state.HeldMaps.RemoveWhere(m => !liveMaps.Contains(m));
        foreach (var k in state.Requests.Keys.ToList())
            if (!liveMaps.Contains(k))
                state.Requests.Remove(k);

        var visited = new SortedSet<VisitKey>();
        foreach (var pair in input.Visitors)
            if (pair.Value > 0 && liveMaps.Contains(pair.Key.HostMapId) &&
                liveFactions.Contains(pair.Key.VisitorFactionId))
                visited.Add(pair.Key);

        if (!input.Enabled)
        {
            // Step 2: every edge ends. Nothing is left for steps 3 to 9.
            foreach (var key in state.Edges.Keys.ToList())
            {
                state.Edges.Remove(key);
                changes.Add(new VisitChange(VisitChangeKind.Ended, key, ReasonSwitchedOff));
            }
        }
        else
        {
            // Step 3: carry out an End.
            foreach (var key in state.Edges.Keys.ToList())
            {
                var edge = state.Edges[key];
                if (edge.EndedBy == 0) continue;
                state.Edges.Remove(key);
                if (edge.EndedBy == 2)
                {
                    state.Declined.Add(key);
                    changes.Add(new VisitChange(VisitChangeKind.Ended, key, ReasonEndedByHost));
                    changes.Add(new VisitChange(VisitChangeKind.Declined, key, ReasonEndedByHost));
                }
                else
                {
                    state.Dismissed[key] = 0;
                    changes.Add(new VisitChange(VisitChangeKind.Ended, key, ReasonEndedByVisitor));
                    changes.Add(new VisitChange(VisitChangeKind.Dismissed, key, ReasonEndedByVisitor));
                }
            }

            // Step 4: visitors present.
            foreach (var key in visited)
            {
                var homes = HomesOf(input, key.VisitorFactionId, liveMaps);
                if (state.Edges.TryGetValue(key, out var edge))
                {
                    var joined = false;
                    foreach (var home in homes)
                        if (Array.IndexOf(edge.HomeMapIds, home) < 0)
                        {
                            joined = true;
                            changes.Add(new VisitChange(VisitChangeKind.JoinedHome, key, "", home));
                        }

                    edge.HomeMapIds = homes;
                    if (joined && IsHeldEdge(state, key, edge)) edge.Suspended = true;
                    edge.EmptyTicks = 0;
                }

                if (state.Dismissed.ContainsKey(key))
                    state.Dismissed[key] = 0;

                if (edge == null && !state.Dismissed.ContainsKey(key) && !state.Declined.Contains(key) &&
                    homes.Length > 0 && !input.HostilePairs.Contains(key))
                {
                    var created = new VisitEdge { HomeMapIds = homes, StartedAtTimer = input.Timer };
                    created.Suspended = IsHeldEdge(state, key, created);
                    state.Edges[key] = created;
                    changes.Add(new VisitChange(VisitChangeKind.Started, key, ""));
                }
            }

            // Step 5: a pair that turned hostile.
            foreach (var key in state.Edges.Keys.ToList())
            {
                if (!input.HostilePairs.Contains(key)) continue;
                state.Edges.Remove(key);
                state.Dismissed[key] = 0;
                changes.Add(new VisitChange(VisitChangeKind.Ended, key, ReasonWar));
                changes.Add(new VisitChange(VisitChangeKind.Dismissed, key, ReasonWar));
            }

            // Step 6: the linger of an edge without visitors.
            foreach (var key in state.Edges.Keys.ToList())
            {
                if (visited.Contains(key)) continue;
                var edge = state.Edges[key];
                edge.EmptyTicks += CensusInterval;
                if (edge.EmptyTicks < LingerTicks) continue;
                state.Edges.Remove(key);
                changes.Add(new VisitChange(VisitChangeKind.Ended, key, ReasonVisitorsLeft));
            }

            // Step 7: the linger of a dismissal without visitors.
            foreach (var key in state.Dismissed.Keys.ToList())
            {
                if (visited.Contains(key)) continue;
                var count = state.Dismissed[key] + CensusInterval;
                if (count >= LingerTicks) state.Dismissed.Remove(key);
                else state.Dismissed[key] = count;
            }

            // Step 8: a suspended edge resumes when neither end is held.
            foreach (var pair in state.Edges)
            {
                var edge = pair.Value;
                if (!edge.Suspended || state.HeldMaps.Contains(pair.Key.HostMapId) ||
                    edge.HomeMapIds.Any(state.HeldMaps.Contains))
                    continue;
                edge.Suspended = false;
                changes.Add(new VisitChange(VisitChangeKind.Resumed, pair.Key, ""));
            }

            // Step 9: running time, and the limit. A suspended edge adds nothing. A map without a speed counts as running.
            foreach (var key in state.Edges.Keys.ToList())
            {
                var edge = state.Edges[key];
                if (edge.Suspended) continue;
                var group = GroupOf(state, key.HostMapId);
                if (group.All(m => input.Speeds.TryGetValue(m, out var s) && s == 0)) continue;
                edge.RunningTicks += CensusInterval;
                if (edge.RunningTicks < input.MaxRunningTicks) continue;
                state.Edges.Remove(key);
                state.Dismissed[key] = 0;
                changes.Add(new VisitChange(VisitChangeKind.Ended, key, ReasonTimeLimit));
                changes.Add(new VisitChange(VisitChangeKind.Dismissed, key, ReasonTimeLimit));
            }
        }

        // Steps 10 and 11.
        state.Requests.Clear();
        return new CensusResult(changes);
    }

    private static bool IsHeldEdge(VisitLinkState state, VisitKey key, VisitEdge edge) =>
        state.HeldMaps.Contains(key.HostMapId) || edge.HomeMapIds.Any(state.HeldMaps.Contains);

    private static int[] HomesOf(CensusInput input, int factionId, SortedSet<int> liveMaps) =>
        input.HomeMaps.TryGetValue(factionId, out var homes)
            ? homes.Where(liveMaps.Contains).Distinct().OrderBy(m => m).ToArray()
            : Array.Empty<int>();

    /// <summary>The connected component over active edges, sorted; the map alone when it is in none.</summary>
    public static int[] GroupOf(VisitLinkState state, int mapId)
    {
        var members = new SortedSet<int> { mapId };
        var grew = true;
        while (grew)
        {
            grew = false;
            foreach (var pair in state.Edges)
            {
                if (pair.Value.Suspended) continue;
                var ends = EdgeMaps(pair.Key, pair.Value);
                if (!ends.Any(members.Contains)) continue;
                foreach (var m in ends)
                    if (members.Add(m)) grew = true;
            }
        }

        return members.ToArray();
    }

    /// <summary>The components of size 2 or more, by lowest id.</summary>
    public static IReadOnlyList<int[]> Groups(VisitLinkState state)
    {
        var seen = new HashSet<int>();
        var result = new List<int[]>();
        var all = new SortedSet<int>();
        foreach (var pair in state.Edges)
            if (!pair.Value.Suspended)
                foreach (var m in EdgeMaps(pair.Key, pair.Value))
                    all.Add(m);
        foreach (var m in all)
        {
            if (seen.Contains(m)) continue;
            var group = GroupOf(state, m);
            foreach (var g in group) seen.Add(g);
            if (group.Length >= 2) result.Add(group);
        }

        return result;
    }

    private static IEnumerable<int> EdgeMaps(VisitKey key, VisitEdge edge) =>
        edge.HomeMapIds.Append(key.HostMapId);

    /// <summary>Any 0 gives 0, else the lowest. No parts gives 0.</summary>
    public static byte StartSpeed(IEnumerable<byte> partSpeeds)
    {
        byte lowest = byte.MaxValue;
        var any = false;
        foreach (var s in partSpeeds)
        {
            any = true;
            if (s < lowest) lowest = s;
        }

        return any ? lowest : (byte)0;
    }

    /// <summary>
    /// The rate of a map in a group (addendum 3.4): the lowest of its own rate and the others' own rates, each other
    /// clamped to 0 or more. With no others it is the own rate as it is, so a map in no group keeps today's rate, and
    /// an unknown speed's -1 stays -1. A list read by index, so a caller's reused buffer allocates no enumerator.
    /// </summary>
    public static float GroupRate(float own, IReadOnlyList<float> othersOwn)
    {
        var rate = own;
        for (var i = 0; i < othersOwn.Count; i++)
            rate = Math.Min(rate, Math.Max(0f, othersOwn[i]));
        return rate;
    }

    /// <summary>The start rule, the joined home and the fix-up. The result holds only maps whose speed changes.</summary>
    public static SortedDictionary<int, byte> SpeedsAfterCensus(IReadOnlyList<int[]> before, IReadOnlyList<int[]> after,
        IReadOnlyDictionary<int, byte> speeds, ICollection<int> joinedHomeMaps)
    {
        var result = new SortedDictionary<int, byte>();
        byte Speed(int id) => speeds.TryGetValue(id, out var s) ? s : (byte)0;
        var inBefore = new HashSet<int>(before.Where(b => b.Length >= 2).SelectMany(b => b));

        foreach (var group in after)
        {
            if (group.Length < 2) continue;
            var parts = new List<int[]>();
            foreach (var b in before)
                if (b.Length >= 2 && b.Any(group.Contains))
                    parts.Add(b);
            foreach (var m in group)
                if (!inBefore.Contains(m) && !joinedHomeMaps.Contains(m))
                    parts.Add(new[] { m });

            if (parts.Count > 1)
            {
                var speed = StartSpeed(parts.Select(p => StartSpeed(p.Select(Speed))));
                foreach (var m in group)
                    if (Speed(m) != speed) result[m] = speed;
            }
            else if (parts.Count == 1)
            {
                var part = parts[0];
                var extra = group.Where(m => Array.IndexOf(part, m) < 0).ToArray();
                if (extra.Length > 0)
                {
                    var speed = StartSpeed(part.Where(group.Contains).Select(Speed));
                    foreach (var m in extra)
                        if (Speed(m) != speed) result[m] = speed;
                }
                else if (part.Length == group.Length)
                {
                    // The fix-up: no membership change, yet the speeds differ.
                    var speed = StartSpeed(group.Select(Speed));
                    foreach (var m in group)
                        if (Speed(m) != speed) result[m] = speed;
                }
                // Otherwise the group is a split of the part: nothing changes.
            }
        }

        return result;
    }

    /// <summary>The speed for a MapTimeSpeed of this Timer value: the lowest of the requests of one value.</summary>
    public static byte Request(VisitLinkState state, int groupKey, int timer, byte speed)
    {
        var result = state.Requests.TryGetValue(groupKey, out var entry) && entry.Timer == timer
            ? Math.Min(speed, entry.Lowest)
            : speed;
        state.Requests[groupKey] = new SpeedRequest { Timer = timer, Lowest = (byte)result };
        return (byte)result;
    }

    /// <summary>The server paused a map for being offline: mark it and suspend the edges that end on it.</summary>
    public static void NoteServerPause(VisitLinkState state, int mapId)
    {
        state.Revision++;
        state.HeldMaps.Add(mapId);
        foreach (var pair in state.Edges)
            if (pair.Key.HostMapId == mapId || Array.IndexOf(pair.Value.HomeMapIds, mapId) >= 0)
                pair.Value.Suspended = true;
    }

    /// <summary>
    /// The keys of the suspended edges, in key order. A speed command's handler reads them before and after the rule
    /// and logs each new one (Task 22), so a reassert of a held map logs nothing.
    /// </summary>
    public static IReadOnlyList<VisitKey> SuspendedKeys(VisitLinkState state)
    {
        var keys = new List<VisitKey>();
        foreach (var pair in state.Edges)
            if (pair.Value.Suspended)
                keys.Add(pair.Key);
        return keys;
    }

    /// <summary>A player started the map: the mark goes, the edge stays suspended until the next census.</summary>
    public static void NoteResume(VisitLinkState state, int mapId)
    {
        if (state.HeldMaps.Remove(mapId)) state.Revision++;
    }

    /// <summary>The host's End or the visitor's: the higher value wins. False when no edge or by is 0.</summary>
    public static bool RequestEnd(VisitLinkState state, VisitKey key, byte by)
    {
        if (by == 0 || !state.Edges.TryGetValue(key, out var edge)) return false;
        if (by > edge.EndedBy) edge.EndedBy = by;
        return true;
    }

    /// <summary>The host's Keep: the running time starts over. False when no edge.</summary>
    public static bool Keep(VisitLinkState state, VisitKey key)
    {
        if (!state.Edges.TryGetValue(key, out var edge)) return false;
        edge.RunningTicks = 0;
        return true;
    }

    /// <summary>Removes the host's decline. False when the pair was not declined.</summary>
    public static bool LinkAgain(VisitLinkState state, VisitKey key) => state.Declined.Remove(key);

    /// <summary>
    /// Stores (timer, min(speed, the map's own entry of this Timer value)); the pause flag and the vote mark stick per
    /// Timer value. The server's pause clears the mark: a map paused by the server in this Timer value carries none, so
    /// its entry is the same in every order.
    /// </summary>
    public static void RecordRequest(VisitLinkState state, int mapId, int timer, byte speed, bool serverPause = false)
    {
        if (state.Requests.TryGetValue(mapId, out var entry) && entry.Timer == timer)
        {
            var held = entry.ServerPause || serverPause;
            state.Requests[mapId] = new SpeedRequest
            {
                Timer = timer, Lowest = Math.Min(speed, entry.Lowest), ServerPause = held,
                Voted = entry.Voted && !held, VoteUnion = held ? (byte)0 : entry.VoteUnion,
            };
        }
        else
            state.Requests[mapId] = new SpeedRequest { Timer = timer, Lowest = speed, ServerPause = serverPause };
    }

    /// <summary>True when the server's hold pause is the map's request of this Timer value.</summary>
    public static bool HasServerPause(VisitLinkState state, int mapId, int timer) =>
        state.Requests.TryGetValue(mapId, out var entry) && entry.Timer == timer && entry.ServerPause;

    /// <summary>
    /// The minimum of the group's MapTimeSpeed requests of this Timer value; null when no map of the group has one. An
    /// entry that holds only a vote's mark is no request.
    /// </summary>
    public static byte? GroupRequest(VisitLinkState state, IReadOnlyList<int> group, int timer)
    {
        byte? lowest = null;
        foreach (var m in group)
            if (state.Requests.TryGetValue(m, out var e) && e.Timer == timer && e.Lowest != NoRequest &&
                (lowest == null || e.Lowest < lowest))
                lowest = e.Lowest;
        return lowest;
    }

    // Ruling A132: a vote records no Lowest. Each map of its group gets the Voted mark for this Timer value with the
    // union the vote wrote (the last vote's union replaces an earlier one); a map with no entry of this Timer value
    // gets one that holds no request. A map the server paused in this Timer value is skipped: it is alone in its
    // group, its request of 0 decides every write, and its entry carries no mark.
    private static void MarkVoted(VisitLinkState state, IReadOnlyList<int> group, int timer, byte union)
    {
        foreach (var m in group)
        {
            if (state.Requests.TryGetValue(m, out var e) && e.Timer == timer)
            {
                if (e.ServerPause) continue;
                e.Voted = true;
                e.VoteUnion = union;
            }
            else
                e = new SpeedRequest { Timer = timer, Lowest = NoRequest, Voted = true, VoteUnion = union };

            state.Requests[m] = e;
        }
    }

    // The smallest union stored by a vote of this Timer value on a map of the group; null when no vote marked it.
    private static byte? GroupVoteUnion(VisitLinkState state, IReadOnlyList<int> group, int timer)
    {
        byte? lowest = null;
        foreach (var m in group)
            if (state.Requests.TryGetValue(m, out var e) && e.Timer == timer && e.Voted &&
                (lowest == null || e.VoteUnion < lowest))
                lowest = e.VoteUnion;
        return lowest;
    }

    private static SortedDictionary<int, byte> WriteAll(IEnumerable<int> maps, byte speed)
    {
        var result = new SortedDictionary<int, byte>();
        foreach (var m in maps) result[m] = speed;
        return result;
    }

    /// <summary>
    /// A MapTimeSpeed executed at Timer value timer. The result lists every map the handler must write.
    /// </summary>
    public static SortedDictionary<int, byte> ApplyMapSpeed(VisitLinkState state, int mapId, int timer, byte speed,
        bool fromServer)
    {
        if (fromServer && speed == 0)
        {
            // Round 5 (option b): the map's own MapTimeSpeed request of this Timer value wrote its whole group, so each
            // other map of the group records it before the suspension cuts the group. A command for one of them that
            // runs after the pause then takes it, as one that ran before did. No speed changes here.
            if (state.Requests.TryGetValue(mapId, out var own) && own.Timer == timer && own.Lowest != NoRequest)
                foreach (var m in GroupOf(state, mapId))
                    if (m != mapId)
                        RecordRequest(state, m, timer, own.Lowest);

            NoteServerPause(state, mapId);
            RecordRequest(state, mapId, timer, 0, serverPause: true);
            return WriteAll([mapId], 0);
        }

        if (!fromServer && speed != 0 && !HasServerPause(state, mapId, timer))
            NoteResume(state, mapId);

        var group = GroupOf(state, mapId);
        RecordRequest(state, mapId, timer, speed);
        var request = GroupRequest(state, group, timer) ?? speed;

        // Ruling A132: after a vote of this Timer value the group also takes the union that vote wrote, so the two
        // commute, and a reset on the world line between them (it writes no map) cannot change the result.
        return WriteAll(group, GroupVoteUnion(state, group, timer) is { } union ? Math.Min(request, union) : request);
    }

    /// <summary>
    /// Ruling A150: a write through the DesiredTimeSpeed setter of map mapId while a map command executes at Timer
    /// value timer; group is the map's current group. The only such writer is the letter pause, which writes 0. When
    /// the map lies in an edge of the record, a suspended edge included, the write is recorded as the map's request of
    /// the Timer value, and the result is the speed the setter writes to every map of the group, as ApplyMapSpeed takes
    /// it: the lowest request of the group, and after a vote of this Timer value no more than the union that vote
    /// wrote. So the write gives one result in every order with a MapTimeSpeed and a vote of the same Timer value.
    /// A map that a hold pause of this Timer value cut off from its group still lies in its edge (the Task 21 round 3
    /// review): only the census changes the edges, so whether the write is recorded does not depend on the order of
    /// the hold pause and the command. A map in no edge records nothing and gets its value back. No mark, suspension
    /// or Revision changes.
    /// </summary>
    public static byte ApplySetterWrite(VisitLinkState state, IReadOnlyList<int> group, int mapId, int timer,
        byte speed)
    {
        if (!InAnEdge(state, mapId)) return speed;
        RecordRequest(state, mapId, timer, speed);
        var request = Math.Min(speed, GroupRequest(state, group, timer) ?? speed);
        return GroupVoteUnion(state, group, timer) is { } union ? Math.Min(request, union) : request;
    }

    // An edge of the record ends on the map, as its host or as a home, suspended or not.
    private static bool InAnEdge(VisitLinkState state, int mapId)
    {
        foreach (var pair in state.Edges)
            if (pair.Key.HostMapId == mapId || Array.IndexOf(pair.Value.HomeMapIds, mapId) >= 0)
                return true;
        return false;
    }

    /// <summary>A TimeSpeedVote for tickable id mapId; votesAfter holds every player's votes, resets applied.</summary>
    public static SortedDictionary<int, byte> ApplyVote(VisitLinkState state, int mapId, int timer, byte vote,
        bool fromServer, IReadOnlyList<KeyValuePair<int, byte>> votesAfter)
    {
        if (!fromServer && vote is >= 1 and <= 4 && !HasServerPause(state, mapId, timer))
            NoteResume(state, mapId);

        // Ruling A132: a vote of any kind records no Lowest, marks its group with the union it writes and takes the
        // requests of its Timer value.
        var group = GroupOf(state, mapId);
        var union = LowestVote(votesAfter, group);
        MarkVoted(state, group, timer, union);
        return WriteAll(group, Math.Min(union, GroupRequest(state, group, timer) ?? NoRequest));
    }

    /// <summary>
    /// Under LowestWins when the census split or ended a group: each map that was in a group before and whose group
    /// after is a different set takes the lowest vote over its own group after.
    /// </summary>
    public static SortedDictionary<int, byte> SplitSpeedsFromVotes(IReadOnlyList<int[]> before,
        IReadOnlyList<int[]> after, IReadOnlyList<KeyValuePair<int, byte>> votes)
    {
        var result = new SortedDictionary<int, byte>();
        foreach (var b in before)
        {
            if (b.Length < 2) continue;
            foreach (var m in b)
            {
                var now = after.FirstOrDefault(a => a.Length >= 2 && a.Contains(m)) ?? [m];
                if (now.OrderBy(x => x).SequenceEqual(b.OrderBy(x => x))) continue;
                result[m] = LowestVote(votes, now);
            }
        }

        return result;
    }

    /// <summary>
    /// The record as one canonical text with no whitespace. Sections are joined by ';', an empty one is '-'.
    /// </summary>
    public static string Describe(VisitLinkState state)
    {
        static string Join(IEnumerable<string> parts)
        {
            var s = string.Join("|", parts);
            return s.Length == 0 ? "-" : s;
        }

        var edges = Join(state.Edges.Select(p =>
        {
            var e = p.Value;
            var homes = e.HomeMapIds.Length == 0 ? "-" : string.Join(".", e.HomeMapIds);
            return $"{p.Key.HostMapId}/{p.Key.VisitorFactionId}/{homes}/{e.RunningTicks}/{e.EmptyTicks}/" +
                   $"{e.StartedAtTimer}/{(e.Suspended ? 1 : 0)}/{e.EndedBy}";
        }));
        var held = Join(state.HeldMaps.Select(m => m.ToString()));
        var dismissed = Join(state.Dismissed.Select(p => $"{p.Key.HostMapId}/{p.Key.VisitorFactionId}/{p.Value}"));
        var declined = Join(state.Declined.Select(k => $"{k.HostMapId}/{k.VisitorFactionId}"));
        var reqs = Join(state.Requests.Select(p =>
            $"{p.Key}/{p.Value.Timer}/{(p.Value.Lowest == NoRequest ? "-" : p.Value.Lowest.ToString())}" +
            (p.Value.ServerPause ? "/p" : "") + (p.Value.Voted ? $"/v{p.Value.VoteUnion}" : "")));
        if (edges == "-" && held == "-" && dismissed == "-" && declined == "-" && reqs == "-") return "-";
        return $"e={edges};h={held};d={dismissed};c={declined};q={reqs}";
    }

    /// <summary>2 for the host side, 1 for the visitor side, 0 for anyone else. The host side wins a tie.</summary>
    public static byte CanEnd(int hostFactionId, int visitorFactionId, int actingFactionId) =>
        actingFactionId == hostFactionId ? (byte)2 : actingFactionId == visitorFactionId ? (byte)1 : (byte)0;

    public static bool CanKeep(int hostFactionId, int actingFactionId) => actingFactionId == hostFactionId;

    /// <summary>The lowest vote stored under any of the ids; no vote gives Paused, as GetLowestTimeVote does.</summary>
    public static byte LowestVote(IReadOnlyList<KeyValuePair<int, byte>> votesByTickable, IReadOnlyCollection<int> ids)
    {
        byte lowest = byte.MaxValue;
        var any = false;
        foreach (var vote in votesByTickable)
        {
            if (!ids.Contains(vote.Key)) continue;
            any = true;
            if (vote.Value < lowest) lowest = vote.Value;
        }

        return any ? lowest : (byte)0;
    }

    private const uint OffsetBasis = 2166136261;
    private const uint Prime = 16777619;

    /// <summary>FNV-1a over the sorted content of the record and the speeds, as <see cref="HandlerListHash"/>.</summary>
    public static int Digest(VisitLinkState state, IReadOnlyDictionary<int, byte> speeds)
    {
        var h = OffsetBasis;

        void B(byte v) => h = unchecked((h ^ v) * Prime);

        void I(int v)
        {
            B((byte)(v & 0xFF));
            B((byte)((v >> 8) & 0xFF));
            B((byte)((v >> 16) & 0xFF));
            B((byte)((v >> 24) & 0xFF));
        }

        void K(VisitKey k)
        {
            I(k.HostMapId);
            I(k.VisitorFactionId);
        }

        foreach (var pair in state.Edges)
        {
            K(pair.Key);
            var e = pair.Value;
            I(e.HomeMapIds.Length);
            foreach (var m in e.HomeMapIds) I(m);
            I(e.RunningTicks);
            I(e.EmptyTicks);
            I(e.StartedAtTimer);
            B(e.Suspended ? (byte)1 : (byte)0);
            B(e.EndedBy);
        }

        B(0x1F);
        foreach (var pair in state.Dismissed)
        {
            K(pair.Key);
            I(pair.Value);
        }

        B(0x1E);
        foreach (var k in state.Declined) K(k);
        B(0x1D);
        foreach (var m in state.HeldMaps) I(m);
        B(0x1C);
        foreach (var pair in state.Requests)
        {
            I(pair.Key);
            I(pair.Value.Timer);
            B(pair.Value.Lowest);
            if (pair.Value.ServerPause) B(0x50);
            if (pair.Value.Voted)
            {
                B(0x56);
                B(pair.Value.VoteUnion);
            }
        }

        B(0x1B);
        foreach (var pair in speeds.OrderBy(p => p.Key))
        {
            I(pair.Key);
            B(pair.Value);
        }

        return unchecked((int)h);
    }
}

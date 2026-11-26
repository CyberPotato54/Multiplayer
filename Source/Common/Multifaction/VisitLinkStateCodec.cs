using System;
using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The visit link record as flat int lists in key order, with no references (the world loads before its maps).
/// </summary>
public sealed record VisitLinkSaved(int[] Edges, int[] Dismissed, int[] Declined, int[] Held, int[] Requests);

/// <summary>Writes the record to five int lists and reads it back. Each list's layout is part of the save.</summary>
public static class VisitLinkStateCodec
{
    // Edges: per edge host, faction, running, empty, startedAt, suspended (0 or 1), endedBy, homeCount, homes...
    // Dismissed: host, faction, count. Declined: host, faction. Held: map id.
    // Requests: key, timer, lowest (255, NoRequest, for a vote's mark alone), serverPause (0 or 1), voted (0 or 1),
    // voteUnion (0 to 4; 0 when not voted) (ruling A132).
    private const int EdgeFields = 8, DismissedFields = 3, DeclinedFields = 2, RequestFields = 6;

    public static VisitLinkSaved Write(VisitLinkState state)
    {
        var edges = new List<int>();
        foreach (var pair in state.Edges)
        {
            var e = pair.Value;
            edges.Add(pair.Key.HostMapId);
            edges.Add(pair.Key.VisitorFactionId);
            edges.Add(e.RunningTicks);
            edges.Add(e.EmptyTicks);
            edges.Add(e.StartedAtTimer);
            edges.Add(e.Suspended ? 1 : 0);
            edges.Add(e.EndedBy);
            edges.Add(e.HomeMapIds.Length);
            edges.AddRange(e.HomeMapIds);
        }

        var dismissed = new List<int>();
        foreach (var pair in state.Dismissed)
        {
            dismissed.Add(pair.Key.HostMapId);
            dismissed.Add(pair.Key.VisitorFactionId);
            dismissed.Add(pair.Value);
        }

        var declined = new List<int>();
        foreach (var key in state.Declined)
        {
            declined.Add(key.HostMapId);
            declined.Add(key.VisitorFactionId);
        }

        var requests = new List<int>();
        foreach (var pair in state.Requests)
        {
            var r = pair.Value;
            requests.Add(pair.Key);
            requests.Add(r.Timer);
            requests.Add(r.Lowest);
            requests.Add(r.ServerPause ? 1 : 0);
            requests.Add(r.Voted ? 1 : 0);
            requests.Add(r.Voted ? r.VoteUnion : 0);
        }

        return new VisitLinkSaved(edges.ToArray(), dismissed.ToArray(), declined.ToArray(),
            new List<int>(state.HeldMaps).ToArray(), requests.ToArray());
    }

    /// <summary>
    /// Replaces the record with the saved one. Null arrays are empty. A truncated record or a negative count ends its
    /// list and drops the rest of it. Revision rises by one, so every index rebuilds on its next use.
    /// </summary>
    public static void Read(VisitLinkState into, VisitLinkSaved saved)
    {
        into.Edges.Clear();
        into.Dismissed.Clear();
        into.Declined.Clear();
        into.HeldMaps.Clear();
        into.Requests.Clear();

        var edges = saved.Edges ?? Array.Empty<int>();
        for (var i = 0; edges.Length - i >= EdgeFields;)
        {
            var count = edges[i + 7];
            if (count < 0 || count > edges.Length - i - EdgeFields) break;
            var homes = new int[count];
            Array.Copy(edges, i + EdgeFields, homes, 0, count);
            into.Edges[new VisitKey(edges[i], edges[i + 1])] = new VisitEdge
            {
                RunningTicks = edges[i + 2], EmptyTicks = edges[i + 3], StartedAtTimer = edges[i + 4],
                Suspended = edges[i + 5] != 0, EndedBy = (byte)edges[i + 6], HomeMapIds = homes,
            };
            i += EdgeFields + count;
        }

        var dismissed = saved.Dismissed ?? Array.Empty<int>();
        for (var i = 0; dismissed.Length - i >= DismissedFields; i += DismissedFields)
            into.Dismissed[new VisitKey(dismissed[i], dismissed[i + 1])] = dismissed[i + 2];

        var declined = saved.Declined ?? Array.Empty<int>();
        for (var i = 0; declined.Length - i >= DeclinedFields; i += DeclinedFields)
            into.Declined.Add(new VisitKey(declined[i], declined[i + 1]));

        foreach (var m in saved.Held ?? Array.Empty<int>())
            into.HeldMaps.Add(m);

        var requests = saved.Requests ?? Array.Empty<int>();
        for (var i = 0; requests.Length - i >= RequestFields; i += RequestFields)
        {
            var voted = requests[i + 4] != 0;
            into.Requests[requests[i]] = new SpeedRequest
            {
                Timer = requests[i + 1], Lowest = (byte)requests[i + 2], ServerPause = requests[i + 3] != 0,
                Voted = voted, VoteUnion = voted ? (byte)requests[i + 5] : (byte)0,
            };
        }

        into.Revision++;
    }
}

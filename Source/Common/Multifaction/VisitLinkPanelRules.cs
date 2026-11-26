using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// What the strip reads. ViewedMapId is -1 while the world view is shown. ViewerMapIds are the viewer's own maps; the
/// rules and the drawing do not read them. Visitors is the last census input's count (Stats.LastVisitors);
/// VisitorsKnown is false until the first census since the load or join (deviation 27).
/// </summary>
public sealed record StripInput(VisitLinkState State, int ViewerFactionId, int ViewedMapId,
    IReadOnlyList<int> ViewerMapIds, Func<int, int?> ParentFactionOf, Func<int, string> FactionName,
    IReadOnlyDictionary<VisitKey, int> Visitors, int MaxRunningTicks, int WarnTicks, bool VisitorsKnown);

public sealed record EdgeRow(VisitKey Key, string HostName, string VisitorName, int Visitors, int MinutesLeft,
    bool Warn, bool Suspended, bool CanEnd, bool CanKeep);

public sealed record DeclinedRow(VisitKey Key, string VisitorName, bool CanLinkAgain);

public sealed record StripModel(bool Visible, string Title, string Detail, bool Warn, IReadOnlyList<EdgeRow> Edges,
    IReadOnlyList<DeclinedRow> Declined, string? SuspendedLine, string CardLine = "");

/// <summary>The strip's rows and buttons (addendum 3.7, Task 23). Pure: it reads the record and the input only.</summary>
public static class VisitLinkPanelRules
{
    private static readonly StripModel Hidden = new(false, "", "", false, Array.Empty<EdgeRow>(),
        Array.Empty<DeclinedRow>(), null);

    public static StripModel Build(StripInput input)
    {
        var state = input.State;
        var viewer = input.ViewerFactionId;
        int HostOf(VisitKey key) => input.ParentFactionOf(key.HostMapId) ?? -1;

        // An edge is in view when the viewed map is in its group, or the viewer's faction is an end of it.
        var group = input.ViewedMapId < 0 ? Array.Empty<int>() : VisitLinkRules.GroupOf(state, input.ViewedMapId);
        var inView = new List<KeyValuePair<VisitKey, VisitEdge>>();
        foreach (var pair in state.Edges)
        {
            var host = HostOf(pair.Key);
            var isEnd = host == viewer || pair.Key.VisitorFactionId == viewer;
            if (isEnd || (!pair.Value.Suspended && group.Length > 1 && group.Contains(pair.Key.HostMapId)))
                inView.Add(pair);
        }

        var edges = new List<EdgeRow>();
        var colonies = new List<int>();
        string? suspendedLine = null;
        foreach (var (key, edge) in inView)
        {
            var host = HostOf(key);
            var hostName = host < 0 ? "" : input.FactionName(host);
            var visitorName = input.FactionName(key.VisitorFactionId);
            var visitors = input.VisitorsKnown ? input.Visitors.GetValueOrDefault(key) : -1;
            edges.Add(new EdgeRow(key, hostName, visitorName, visitors,
                VisitLinkTexts.MinutesLeft(edge.RunningTicks, input.MaxRunningTicks),
                VisitLinkTexts.Warn(edge.RunningTicks, input.MaxRunningTicks, input.WarnTicks), edge.Suspended,
                VisitLinkRules.CanEnd(host, key.VisitorFactionId, viewer) != 0, VisitLinkRules.CanKeep(host, viewer)));
            foreach (var colony in new[] { host, key.VisitorFactionId })
                if (colony >= 0 && colony != viewer && !colonies.Contains(colony))
                    colonies.Add(colony);
            if (edge.Suspended && suspendedLine == null)
                suspendedLine = VisitLinkTexts.SuspendedLine(state.HeldMaps.Contains(key.HostMapId), hostName,
                    visitorName);
        }

        // A declined pair with visitors on the host map, for the host's members only. It needs the counts.
        var declined = new List<DeclinedRow>();
        if (input.VisitorsKnown)
            foreach (var key in state.Declined)
            {
                var host = HostOf(key);
                if (host != viewer || input.Visitors.GetValueOrDefault(key) <= 0) continue;
                declined.Add(new DeclinedRow(key, input.FactionName(key.VisitorFactionId),
                    VisitLinkRules.CanKeep(host, viewer)));
            }

        if (edges.Count == 0 && declined.Count == 0) return Hidden;

        if (edges.Count == 0)
            return new StripModel(true, "Link ended", VisitLinkTexts.LinkAgainLine(declined[0].VisitorName), false,
                edges, declined, null, VisitLinkTexts.FirstSentence(VisitLinkTexts.LinkAgainLine(declined[0].VisitorName)));

        var first = edges[0];
        return new StripModel(true, VisitLinkTexts.Title(colonies.Select(input.FactionName).ToList()),
            VisitLinkTexts.Detail(first.VisitorName, first.Visitors, first.MinutesLeft), edges.Any(e => e.Warn), edges,
            declined, suspendedLine, suspendedLine != null
                ? VisitLinkTexts.FirstSentence(suspendedLine)
                : VisitLinkTexts.CardDetail(first.VisitorName, first.Visitors, first.MinutesLeft));
    }
}

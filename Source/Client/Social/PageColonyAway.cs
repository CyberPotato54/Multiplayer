#nullable enable
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client.Social;
using Multiplayer.Common.Presence;
using Multiplayer.Common.Social;
using UnityEngine;

namespace Multiplayer.Client;

/// <summary>
/// The last visit of every colony, read from the social stream's summary page (page kind 3) in the page cache. It is the
/// Who is on window's source of "last seen 1 hour ago" and the second source of the While you were away window's cards.
/// It reads the cache and asks for the page only while playing, once for each session after the join digest has been
/// served and again when the Who is on window asks. No chat line is read and nothing is sent but the page request.
/// </summary>
public sealed class PageColonyAway : IColonyAway
{
    private const float SettleSeconds = 8f;

    // The parse of the page that arrived last, kept so that a draw does not parse the rows again.
    private static CachedPage? parsedFrom;
    private static AwayPage? parsed;

    private static object? requestedSession;
    private static float requestedAt;

    // When the request was first wanted in this session: the wait is bounded from here even if the cache refuses to send.
    private static object? wantedSession;
    private static float wantedAt;

    public string? AwayText(int factionId)
    {
        var page = Current(out var elapsed);
        return ColonyAwayRows.AwayText(page, factionId, elapsed);
    }

    /// <summary>The page now, parsed once for each arrival, and the real seconds since it arrived.</summary>
    private static AwayPage? Current(out double elapsed)
    {
        elapsed = 0;
        var cached = PageCache.Get(PageKind.Summary);
        if (cached == null) return null;

        if (!ReferenceEquals(parsedFrom, cached))
        {
            parsedFrom = cached;
            parsed = ColonyAwayRows.Parse(cached.Rows);
        }

        elapsed = cached.Age(Time.realtimeSinceStartup);
        return parsed;
    }

    /// <summary>Forgets the request of the last join. Called when a join finishes.</summary>
    public static void Reset()
    {
        requestedSession = null;
        wantedSession = null;
    }

    /// <summary>
    /// Asks for the page once for this session. The caller waits until the join digest has been served, because the server
    /// fills the viewer's "since" while it serves the digest and an earlier request would read an empty summary.
    /// </summary>
    public static void RequestOnce()
    {
        if (ReferenceEquals(requestedSession, Multiplayer.session)) return;
        if (!ReferenceEquals(wantedSession, Multiplayer.session))
        {
            wantedSession = Multiplayer.session;
            wantedAt = Time.realtimeSinceStartup;
        }

        // A request the cache refuses (its 5 second limit) is not marked as made: the next tick tries again.
        if (!PageCache.TryRequest(PageKind.Summary)) return;
        requestedSession = Multiplayer.session;
        requestedAt = Time.realtimeSinceStartup;
    }

    /// <summary>True when the page has arrived after the request, the wait is over, or there is no server to ask.</summary>
    public static bool Settled()
    {
        var session = Multiplayer.session;
        if (session == null || !session.ConnectedToStandaloneServer) return true;
        var now = Time.realtimeSinceStartup;
        if (!ReferenceEquals(requestedSession, session))
            return ReferenceEquals(wantedSession, session) && now - wantedAt >= SettleSeconds;

        if (now - requestedAt >= SettleSeconds) return true;
        var cached = PageCache.Get(PageKind.Summary);
        return cached != null && cached.ReceivedAt >= requestedAt - 0.01f;
    }

    /// <summary>The second source of the While you were away window: the page's lines, added to the data.</summary>
    public static void AddTo(AwayData data)
    {
        var page = Current(out var elapsed);
        if (page == null) return;

        // The server's own [Back] lines already say what changed in the world; the page's world lines fill in when none came.
        // They are shown in the server block but do not count as news that opens the window.
        if (!ColonyAwayRows.HasBackLine(data.ServerLines))
            data.ExtraServerLines.AddRange(ColonyAwayRows.WorldLines(page.World));

        var ownId = Multiplayer.RealPlayerFaction?.loadID ?? -1;
        foreach (var row in page.Colonies.Values)
        {
            if (row.FactionId == ownId) continue;

            var lines = ColonyAwayRows.CardLines(row, elapsed);
            if (lines.Count == 0) continue;

            var card = data.Cards.FirstOrDefault(c => c.FactionId == row.FactionId);
            if (card == null)
            {
                data.Cards.Add(new AwayCard(row.Label, lines, false, row.FactionId));
                continue;
            }

            // The page has lines for a card that said nothing changed: they replace the No change line. Whether the card counts
            // as news stays what the snapshots said.
            var merged = new List<string>(card.Lines.Where(l => l != AwayTexts.NoChange));
            merged.AddRange(lines);
            data.Cards[data.Cards.IndexOf(card)] = card with { Lines = merged };
        }
    }
}

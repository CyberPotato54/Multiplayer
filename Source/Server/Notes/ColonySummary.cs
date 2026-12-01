using Multiplayer.Common;
using Multiplayer.Common.Social;

namespace Multiplayer.Server.Notes;

/// <summary>A colony with members, as the summary reads it: its id, its label and its members (account key and name).</summary>
public sealed record ColonyInput(int FactionId, string Label, IReadOnlyList<(string Key, string Name)> Members);

/// <summary>
/// What happened to the world since a time, the same for every colony card: how many rollbacks (the entries, with their
/// text), whether the mod list changed and the build the server moved to, if it did. <see cref="JournalDigest"/> words the
/// welcome lines from this record, and the page of the summary carries it.
/// </summary>
public sealed record WorldSummary(string? NewBuild, IReadOnlyList<JournalEntry> RolledBack, bool ModsChanged)
{
    public static readonly WorldSummary None = new(null, [], false);
}

/// <summary>One colony's card: who is in it, whether they are online, when they were last here and what changed for it.</summary>
public sealed record ColonySummary(int FactionId, string Label, IReadOnlyList<string> Members, bool OnlineNow,
    DateTime? LastSeenUtc, int JoinsSince, int DistressSince, string LastDistressKind, int BoardLines);

public sealed record SummaryResult(IReadOnlyList<ColonySummary> Colonies, WorldSummary World);

/// <summary>
/// The per-colony summary that the "while you were away" cards read, from the journal behind /seen, the mail accounts and
/// the board. Pure: no clock, no file. One pass over the entries into a dictionary by lower-cased name, then one pass over
/// the colonies and their members.
/// </summary>
public static class ColonySummaries
{
    public const int MaxColonies = 64, MaxMembers = 16, MaxAwayDays = 30;

    /// <summary>The world part: what <see cref="JournalDigest"/> counts, as a record.</summary>
    public static WorldSummary World(IReadOnlyList<JournalEntry> entries, DateTime since)
    {
        string? newBuild = null;
        string? previous = null;
        foreach (var e in entries.Where(e => e.Kind == "started").OrderBy(e => e.Utc))
        {
            if (e.Utc > since && previous != null && e.Text.Length > 0 && e.Text != previous) newBuild = e.Text;
            if (e.Text.Length > 0) previous = e.Text;
        }

        var rolled = entries.Where(e => e.Kind == "rollback" && e.Utc > since).ToList();
        var mods = entries.Any(e => e.Kind == "mods" && e.Utc > since);
        return new WorldSummary(newBuild, rolled, mods);
    }

    /// <summary>The time a viewer's own summary reads from: the previous visit, at most 30 days back.</summary>
    public static DateTime ClampSince(DateTime previousVisit, DateTime now) =>
        previousVisit < now.AddDays(-MaxAwayDays) ? now.AddDays(-MaxAwayDays) : previousVisit;

    /// <param name="nameKey">How a name is compared (lower case). A test counts its calls.</param>
    public static SummaryResult Build(IReadOnlyCollection<MailAccount> accounts, IReadOnlyList<JournalEntry> entries,
        IReadOnlyList<ColonyInput> colonies, IReadOnlyList<BoardLine> board, ISet<string> onlineKeys, DateTime? since,
        DateTime now, Func<string, string>? nameKey = null)
    {
        // A first visit has no "since", and gets an empty summary.
        if (since is not { } from) return new SummaryResult([], WorldSummary.None);
        from = ClampSince(from, now);
        nameKey ??= n => n.ToLowerInvariant();

        // One pass over the journal: joins and distress calls by lower-cased name.
        var joins = new Dictionary<string, int>(StringComparer.Ordinal);
        var distress = new Dictionary<string, (int Count, string Kind, DateTime At)>(StringComparer.Ordinal);
        foreach (var e in entries)
        {
            if (e.Utc <= from || e.Name.Length == 0) continue;
            var key = nameKey(e.Name);
            if (e.Kind == "joined") joins[key] = joins.GetValueOrDefault(key) + 1;
            else if (e.Kind == "distress")
            {
                var old = distress.GetValueOrDefault(key);
                distress[key] = (old.Count + 1, old.At <= e.Utc ? e.Text : old.Kind, old.At <= e.Utc ? e.Utc : old.At);
            }
        }

        var lastSeen = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var a in accounts) lastSeen[a.Key] = a.LastSeenUtc;
        var boardByKey = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in board)
            if (!line.IsFilled && !BoardRules.Expired(line, now))
                boardByKey[line.Key] = boardByKey.GetValueOrDefault(line.Key) + 1;

        var cards = new List<ColonySummary>();
        foreach (var colony in colonies.Take(MaxColonies))
        {
            var members = colony.Members.Take(MaxMembers).ToList();
            var joined = 0;
            var online = false;
            DateTime? seen = null;
            var boardLines = 0;
            foreach (var (key, name) in members)
            {
                joined += joins.GetValueOrDefault(nameKey(name));
                online |= onlineKeys.Contains(key);
                if (lastSeen.TryGetValue(key, out var at) && (seen == null || at > seen)) seen = at;
                boardLines += boardByKey.GetValueOrDefault(key);
            }

            var calls = distress.GetValueOrDefault(nameKey(colony.Label.Length > 40 ? colony.Label.Substring(0, 40) : colony.Label));
            cards.Add(new ColonySummary(colony.FactionId, colony.Label, members.Select(m => m.Name).ToList(), online,
                online ? null : seen, joined, calls.Count, calls.Kind ?? "", boardLines));
        }

        return new SummaryResult(cards, World(entries, from));
    }
}

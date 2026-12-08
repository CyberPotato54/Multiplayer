using System.Globalization;
using System.Text.RegularExpressions;

namespace Multiplayer.Harness;

/// <summary>What a run must find in the server log about the world's faction list (R-FID1). Refusals: how many moves into a
/// faction the server must have refused (the forged ids). Growth: how many player colonies more the last list line holds
/// than the last one before the first refusal (the honest colony made after it).</summary>
public sealed record FactionListExpect(int Refusals, int Growth);

/// <summary>The violations of the faction list check, in the order found, and the numbers it counted, for the events of
/// the run (Lists: list lines read, Refused: refused-move lines read).</summary>
public sealed record FactionListResult(IReadOnlyList<string> Violations, int Lists, int Refused);

/// <summary>
/// The server's lines about the faction list (Source/Common/Standalone/FactionTexts.cs, v0.1.3): `Join point faction list:
/// {n} factions, {p} player colonies, next id {c}.` once per join point upload that carried the list; `Refused: {mover}
/// tried to move {target} into faction {id}, ...` for each move the faction id rule refused (both the rule of the list and
/// the far-above-the-known one); `Ignored the faction list of the join point upload: ...` when the tail could not be used.
/// The rig keeps the lines in order (Wanted) and the check reads them once at the end of the run.
/// </summary>
public static class FactionListCheck
{
    public const string ListPrefix = "Join point faction list: ", IgnoredPrefix = "Ignored the faction list of the join point upload",
        RefusedPrefix = "Refused: ", RefusedMarker = " tried to move ";

    private static readonly Regex ListLine = new(@"^Join point faction list: (?<f>\d+) factions, (?<p>\d+) player colonies, next id (?<c>-?\d+)\.",
        RegexOptions.CultureInvariant);

    private static readonly Regex RefusedLine = new(@"^Refused: .* tried to move .* into faction (?<id>-?\d+)[, .]",
        RegexOptions.CultureInvariant);

    /// <summary>The role signal that opens B's forged moves: the server's list exists (or it will not come: see GateOpen).</summary>
    public const string GateSignal = "faction-list";

    /// <summary>The timers after the rig sent the last console join point of the plan that it waits for a list line before it
    /// opens the gate anyway. A server that sends no list is the control the row must fail on (the check says so), and its forged
    /// moves must still be made.</summary>
    public const int GateGraceTimers = 600;

    /// <summary>
    /// Whether B may forge: the server logged a list line (taken or ignored), or the clock passed the clock at which the rig sent
    /// the last console join point of the plan (joinPointsSentAt, null until it did) by GateGraceTimers with none. The forged
    /// moves are judged by the list, so they must come after the first join point of the run completed. The grace counts from
    /// the send, not from the plan's tick: the console join points run only after both roles play, so on a run whose B joined
    /// late the clock is already far past the plan's ticks when they go out (rig round 7, rig B: the gate opened in the same
    /// loop pass as the sends, 4 s before the server's first list line).
    /// </summary>
    public static bool GateOpen(IReadOnlyList<string> lines, int? clock, int? joinPointsSentAt)
    {
        if (lines.Any(l => l.StartsWith(ListPrefix, StringComparison.Ordinal) ||
                           l.StartsWith(IgnoredPrefix, StringComparison.Ordinal)))
            return true;
        return clock is { } now && joinPointsSentAt is { } sent && now >= sent + GateGraceTimers;
    }

    /// <summary>Whether the rig keeps the server log line for the check.</summary>
    public static bool Wanted(string text) =>
        text.StartsWith(ListPrefix, StringComparison.Ordinal) || text.StartsWith(IgnoredPrefix, StringComparison.Ordinal) ||
        text.StartsWith(RefusedPrefix, StringComparison.Ordinal) && text.Contains(RefusedMarker, StringComparison.Ordinal);

    private sealed record ListEntry(int Index, int Players, int NextId);

    /// <summary>How many forged moves the plan did not make because the world had no id of the kind (the `forge-*` precondition events
    /// of B that did not hold, a leg that ends inconclusive): the check expects that many refusals fewer.</summary>
    public static int SkippedLegs(IReadOnlyList<Multiplayer.Harness.Shared.HarnessEvent> events) =>
        events.Count(e => e.Name == Preconditions.EventName && e.Get("ok") != "true" &&
                          e.Get("name") is { } name && name.StartsWith("forge-", StringComparison.Ordinal));

    public static FactionListResult Check(IReadOnlyList<string> lines, FactionListExpect expect, int skipped = 0)
    {
        var wanted = expect.Refusals - skipped;
        var v = new List<string>();
        var lists = new List<ListEntry>();
        var refused = new List<(int Index, int Id)>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (ListLine.Match(line) is { Success: true } list)
                lists.Add(new ListEntry(i, Int(list.Groups["p"].Value), Int(list.Groups["c"].Value)));
            else if (RefusedLine.Match(line) is { Success: true } move)
                refused.Add((i, Int(move.Groups["id"].Value)));
            else if (line.StartsWith(IgnoredPrefix, StringComparison.Ordinal))
                v.Add("a join point upload's faction list was ignored: " + line);
        }

        if (lists.Count == 0)
            v.Add($"the server logged no \"{ListPrefix.TrimEnd()}\" line: no join point upload carried the list " +
                  "(a client without the list, or a server that does not read it)");
        if (refused.Count != wanted)
            v.Add($"expected {wanted} refused moves into a faction, found {refused.Count}");
        else if (refused.Select(r => r.Id).Distinct().Count() != refused.Count)
            v.Add("the refused moves name the same faction id twice: " + string.Join(", ", refused.Select(r => r.Id)));
        if (lists.Count == 0 || refused.Count == 0)
            return new FactionListResult(v, lists.Count, refused.Count);

        var firstRefusal = refused.Min(r => r.Index);
        var lastRefusal = refused.Max(r => r.Index);
        var before = lists.LastOrDefault(l => l.Index < firstRefusal);
        var after = lists.LastOrDefault(l => l.Index > lastRefusal);
        if (before == null)
            v.Add("no faction list line precedes the first refused move: the server judged by the old rule, not the list");
        if (after == null)
            v.Add("no faction list line follows the last refused move: no join point after the honest colony listed it");
        if (before != null && after != null)
        {
            if (after.Players != before.Players + expect.Growth)
                v.Add($"the player colonies of the list went from {before.Players} to {after.Players}, expected " +
                      $"{before.Players + expect.Growth} (the colony the plan made is not listed as a player faction, or no join point listed it)");
            if (after.NextId <= before.NextId)
                v.Add($"the next id of the list did not rise: {before.NextId} before, {after.NextId} after the colony");
        }

        return new FactionListResult(v, lists.Count, refused.Count);
    }

    private static int Int(string text) => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
}

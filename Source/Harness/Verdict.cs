using Multiplayer.Common;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// A join, rejoin, connect or restart the run made. ServerTick: the timer of the playing event that made it (join,
/// rejoin, connect), or the tick in the loaded line (restart, Player "server").
public sealed record RunEvent(int Epoch, int ServerTick, string Kind, string Player);

public enum RigEnd { ReachedEnd, Finding, Paused, Slow, Stopped, StartFailed, Hang, Window, Plan, Version, Crash,
    OwnersGame }

public sealed record InstanceFacts(string Role, LaunchMode Mode, IReadOnlyList<HarnessEvent> Events);

/// What the digest comparison found (G55). OnA and OnB: the role's plan carried a digest header. SampleA and SampleB:
/// the plans' sample intervals.
public sealed record DigestFacts(bool OnA, bool OnB, int SampleA, int SampleB, DigestSummary Summary);

/// One scheduled checkpoint tick (G62). Missing: "a" or "b" when that side holds no save-<Tick>.sha. Differs: the
/// element paths whose hashes differ, ignore list applied.
public sealed record CheckpointItem(int Tick, bool Equal, string? Missing, IReadOnlyList<string> Differs);

/// What the checkpoints found (G62). Trusted: a passing replay-h2 run of this mod build exists.
public sealed record CheckpointFacts(bool Trusted, IReadOnlyList<CheckpointItem> Items);

/// Everything the verdict reads. Epochs: server processes that loaded (1, or 2 after a restart). Players: the
/// usernames of the instances. ServerErrors: first lines of the server's stderr, data folder as `<data>`.
/// ServerLines: the G22 "differs", "Desync reported", "Join point started" and "Join point completed" lines in order;
/// the verdict reads the first three kinds and the second-colony seed rule reads the completed lines. Digest: null
/// when the run wrote no digests. Checkpoints: null without --checkpoints. Played: the stretches in which each player
/// played, in server ticks; null means every player counts as having played throughout (rule 2 skips no pair). Hold:
/// the hold check's result (a violation is a `fail` with reason `hold`, a missing held hash is inconclusive); Feel: the
/// feel figures, whose misses are `feel:` findings that leave the result as it is. Both are null on a run that holds no
/// colony. Soak: the hourly table of a soak or another run of hours (SoakHours.Wanted), null on every other run.
/// Link: the visit link checks (VisitLinkCheck; a violation is a `fail` with reason `link`, one finding per violation),
/// null on a run whose plan holds no link-read step. Heal: the drift healing oracle's result (HealCheck); a heal that
/// passed its checks makes the verdict skip the first `differs` line, the diverged flag and the first digest difference
/// of the fault, which the row expects; a violation is a `heal:` finding (a `heal-off:` one for the off switch) and the verdict a `fail`.
public sealed record RunFacts(string Scenario, StandaloneDesyncCheck Mode, int StartTick, RigEnd End, string? EndDetail,
    int Epochs, IReadOnlyList<string> Players, IReadOnlyList<SyncStatsPoll> Polls, IReadOnlyList<RunEvent> Events,
    IReadOnlyList<InstanceFacts> Instances, IReadOnlyList<string> ServerErrors, IReadOnlyList<string> ServerLines,
    DigestFacts? Digest = null, CheckpointFacts? Checkpoints = null, IReadOnlyList<PlaySpan>? Played = null,
    ResourceBlock? Resources = null, IReadOnlyList<WorldSizeLine>? WorldSizes = null, HoldResult? Hold = null,
    FeelReport? Feel = null, SoakTable? Soak = null, LinkResult? Link = null, HealResult? Heal = null,
    FactionListResult? ServerLog = null, ViewerAgreeResult? ViewerAgree = null, JoinOrderResult? JoinOrder = null,
    ViewRestoreResult? ViewRestore = null, IReadOnlyList<string>? LateActions = null);

/// The coverage rule (spec 3.2): the monitor compared enough windows of every player to say a pass means something.
public static class Coverage
{
    public const int MinTolerance = 4, RestartGrace = 600, StaleReference = 300; // G32

    /// G64: the most ticks the last beat of a hosted run's client may lie behind its last valid tick.
    public const int HostedValidLag = 300;

    /// The coverage rule of the hosted scenario (G64): for each role other than a, its last beat shows
    /// timer - valid <= HostedValidLag. The run has no server, so no syncstats poll exists.
    public static IReadOnlyList<string> CheckHosted(RunFacts f)
    {
        var messages = new List<string>();
        foreach (var instance in f.Instances)
        {
            if (instance.Role == "a") continue;
            var beat = instance.Events.LastOrDefault(e => e.Name == "beat");
            if (beat == null)
            {
                messages.Add($"{instance.Role} wrote no beat");
                continue;
            }

            var timer = beat.GetInt("timer") ?? 0;
            var valid = beat.GetInt("valid") ?? -1;
            if (timer - valid > HostedValidLag)
                messages.Add($"{instance.Role}'s last beat shows valid {valid} at timer {timer}");
        }

        return messages;
    }

    /// The last poll of each epoch, by epoch.
    public static Dictionary<int, SyncStatsPoll> LastPollPerEpoch(IReadOnlyList<SyncStatsPoll> polls)
    {
        var last = new Dictionary<int, SyncStatsPoll>();
        foreach (var p in polls)
            last[p.Epoch] = p;
        return last;
    }

    /// Rule 2 counts an (event, player) pair only when the player played at least RestartGrace timer ticks after the
    /// event in the same epoch. Without play spans every pair counts.
    private static bool PlayedAfter(RunFacts facts, RunEvent ev, string player) =>
        facts.Played == null || facts.Played.Any(s =>
            s.Player == player && s.Epoch == ev.Epoch && s.To - Math.Max(s.From, ev.ServerTick) >= RestartGrace);

    /// A segment of the player that compared at least one window and ends at or after the event.
    private static bool ComparedAfter(SyncStatsPoll poll, RunEvent ev, string name) =>
        poll.Segments.Any(s => s.Player == name && s.Compared >= 1 && s.Last >= ev.ServerTick);

    /// The rule 2 pairs that were left out, one line each: the player did not play long enough after the event; or it
    /// is the reference of the epoch's last poll (the monitor compares the others to it) and compared no window after
    /// the event; or it was the reference of the segments, or played alone, for all but under RestartGrace ticks of
    /// its time after it (NothingToCompare). A pair that compared a window after the event is not listed, because
    /// nothing was left out, and neither is any pair of an event less than RestartGrace ticks before the epoch's last
    /// poll or in an epoch without a poll: rule 2 does not apply to them. The rest go to verdict.json as
    /// coverageSkipped, so an exemption leaves a trace.
    public static IReadOnlyList<string> Skipped(RunFacts facts)
    {
        var messages = new List<string>();
        var last = LastPollPerEpoch(facts.Polls);
        foreach (var ev in facts.Events)
        {
            if (!last.TryGetValue(ev.Epoch, out var poll) || poll.ServerTick - ev.ServerTick < RestartGrace)
                continue;
            foreach (var name in facts.Players)
            {
                var where = $"{name} after {ev.Kind} at tick {ev.ServerTick} (epoch {ev.Epoch})";
                if (!PlayedAfter(facts, ev, name))
                    messages.Add($"{where}: played less than {RestartGrace} ticks after it");
                else if (!ComparedAfter(poll, ev, name))
                {
                    if (name == poll.Monitor.Reference)
                        messages.Add($"{where}: the reference of the epoch's last poll");
                    else if (NothingToCompare(facts, poll, ev, name))
                        messages.Add($"{where}: the reference or alone for all but under {RestartGrace} ticks of " +
                                     "its time after it");
                }
            }
        }

        return messages;
    }

    /// A player that was the reference for all its time with another player, or played alone, has no segment of its
    /// own: the monitor compares the others to it. Its time after the event, minus the stretches it was the reference
    /// of a segment, and (with play spans) minus the stretches nobody else played, is the time a comparison could have
    /// covered; under RestartGrace of it the player has nothing to compare. Without play spans the player's time runs
    /// from the event to the poll and the alone stretches are unknown.
    private static bool NothingToCompare(RunFacts facts, SyncStatsPoll poll, RunEvent ev, string name)
    {
        var time = facts.Played == null
            ? new List<(int From, int To)> { (ev.ServerTick, poll.ServerTick) }
            : facts.Played.Where(s => s.Player == name && s.Epoch == ev.Epoch)
                .Select(s => (From: Math.Max(s.From, ev.ServerTick), To: s.To)).Where(s => s.To > s.From).ToList();
        var asReference = poll.Segments.Where(s => s.Reference == name).Select(s => (s.First, s.Last)).ToList();
        var open = Subtract(time, asReference);
        if (facts.Played != null)
        {
            var others = facts.Played.Where(s => s.Player != name && s.Epoch == ev.Epoch)
                .Select(s => (s.From, s.To)).ToList();
            // What remains of the open time, restricted to the stretches another player was playing.
            open = Subtract(open, Subtract(open, others));
        }

        return open.Sum(s => s.To - s.From) < RestartGrace;
    }

    private static List<(int From, int To)> Subtract(List<(int From, int To)> from, List<(int From, int To)> cut)
    {
        var result = from;
        foreach (var (cutFrom, cutTo) in cut)
        {
            var next = new List<(int From, int To)>();
            foreach (var (a, b) in result)
            {
                if (cutTo <= a || cutFrom >= b)
                {
                    next.Add((a, b));
                    continue;
                }

                if (cutFrom > a) next.Add((a, cutFrom));
                if (cutTo < b) next.Add((cutTo, b));
            }

            result = next;
        }

        return result;
    }

    public static IReadOnlyList<string> Check(RunFacts facts)
    {
        var messages = new List<string>();
        var last = LastPollPerEpoch(facts.Polls);

        // Rule 0.
        for (var e = 1; e <= facts.Epochs; e++)
            if (!last.ContainsKey(e))
                messages.Add($"no syncstats poll in epoch {e}");
        if (!last.ContainsKey(facts.Epochs))
            messages.Add("no final syncstats poll");

        // Rule 1.
        for (var e = 1; e <= facts.Epochs; e++)
        {
            if (!last.TryGetValue(e, out var poll))
                continue;
            foreach (var s in poll.Segments)
                if (s.Expected >= 1 && s.Expected - s.Compared > Math.Max(MinTolerance, s.Expected / 10))
                    messages.Add($"segment {s.Player} vs {s.Reference} from tick {s.First} (epoch {e}): " +
                                 $"expected {s.Expected}, compared {s.Compared}");
        }

        // Rule 2.
        foreach (var ev in facts.Events)
        {
            if (!last.TryGetValue(ev.Epoch, out var poll) || poll.ServerTick - ev.ServerTick < RestartGrace)
                continue;
            foreach (var name in facts.Players)
            {
                if (name == poll.Monitor.Reference || !PlayedAfter(facts, ev, name))
                    continue;
                if (!ComparedAfter(poll, ev, name) && !NothingToCompare(facts, poll, ev, name))
                    messages.Add($"no comparison of {name} after {ev.Kind} at tick {ev.ServerTick} (epoch {ev.Epoch})");
            }
        }

        // Rule 3.
        if (last.TryGetValue(facts.Epochs, out var final))
        {
            var reference = final.Monitor.LastReferenceTick;
            if (reference < 0 || final.ServerTick - reference > StaleReference)
                messages.Add($"the last reference opinion (tick {reference}) is {final.ServerTick - reference} " +
                             $"ticks older than the clock ({final.ServerTick})");
        }

        return messages;
    }
}

public sealed record ErrorCounts(int Known, int Unknown);

public sealed record ErrorRuleResult(IReadOnlyList<string> Reasons, IReadOnlyDictionary<string, ErrorCounts> ByRole,
    ErrorCounts Server, IReadOnlyList<string> OneSided, IReadOnlyList<string> SimErrorLines, bool LogLimit);

/// The error rule (spec 3.2): every error is on the reviewed list, and both instances saw the same ones.
public static class ErrorRule
{
    public static ErrorRuleResult Check(IReadOnlyList<InstanceFacts> instances, IReadOnlyList<string> serverErrors,
        KnownErrors known, string? scenario = null)
    {
        // Per instance: error key -> first text seen, in order.
        var perInstance = new List<List<(string Key, string Text)>>();
        var byRole = new Dictionary<string, ErrorCounts>();
        var simLines = new List<string>();
        var unknownAny = false;
        var logLimit = false;

        foreach (var inst in instances)
        {
            var errors = new List<(string Key, string Text)>();
            var seen = new HashSet<string>();
            int knownCount = 0, unknownCount = 0;
            var source = inst.Mode == LaunchMode.Batch ? ErrorScope.Batch : ErrorScope.Windowed;
            foreach (var e in inst.Events)
            {
                if (e.Name == "loglimit")
                    logLimit = true;
                if (e.Name != "error")
                    continue;
                var text = e.Get(EventLine.TextKey) ?? "";
                var key = e.Get("key") ?? ErrorKey.Hex(Fnv64.Of(text));
                if (!seen.Add(key))
                    continue;
                errors.Add((key, text));
                if (KnownErrors.IsSimulationText(text))
                    simLines.Add($"{inst.Role}: {text}");
                if (known.Match(text, source) != null || RowKnownErrors.Covers(scenario, text))
                    knownCount++;
                else
                {
                    unknownCount++;
                    unknownAny = true;
                }
            }
            perInstance.Add(errors);
            byRole[inst.Role] = new ErrorCounts(knownCount, unknownCount);
        }

        int serverKnown = 0, serverUnknown = 0;
        foreach (var text in serverErrors)
        {
            if (known.Match(text, ErrorScope.Server) != null)
                serverKnown++;
            else
            {
                serverUnknown++;
                unknownAny = true;
            }
        }

        var oneSided = new List<string>();
        var simOneSided = false;
        for (var i = 0; i < instances.Count && instances.Count >= 2; i++)
        {
            foreach (var (key, text) in perInstance[i])
            {
                var missingSomewhere = false;
                for (var j = 0; j < instances.Count; j++)
                {
                    if (j == i || perInstance[j].Any(x => x.Key == key))
                        continue;
                    // A mode-scoped entry is expected on one mode only, so a mixed run exempts it.
                    if (instances[i].Mode != instances[j].Mode && MatchesModeScopedEntry(known, text))
                        continue;
                    missingSomewhere = true;
                }
                if (!missingSomewhere)
                    continue;
                // A reviewed entry with the one-sided modifier may appear on one instance only (ruling A69). A
                // simulation text never matches an entry, so it is never exempt.
                var source = instances[i].Mode == LaunchMode.Batch ? ErrorScope.Batch : ErrorScope.Windowed;
                if (known.Match(text, source) is { OneSidedAllowed: true })
                    continue;
                // A row-known error is that row's own failed check; one side without it fails that side's check too.
                if (RowKnownErrors.Covers(scenario, text))
                    continue;
                oneSided.Add($"{instances[i].Role}: {text}");
                if (KnownErrors.IsSimulationText(text))
                    simOneSided = true;
            }
        }

        var reasons = new List<string>();
        if (simOneSided) reasons.Add("sim-error-one-sided");
        if (unknownAny) reasons.Add("error-unknown");
        if (oneSided.Count > 0) reasons.Add("error-one-sided");

        return new ErrorRuleResult(reasons, byRole, new ErrorCounts(serverKnown, serverUnknown), oneSided, simLines,
            logLimit);
    }

    private static bool MatchesModeScopedEntry(KnownErrors known, string text)
    {
        if (KnownErrors.IsSimulationText(text))
            return false;
        var newline = text.IndexOfAny(['\r', '\n']);
        var firstLine = newline < 0 ? text : text[..newline];
        return known.Entries.Any(e => e.Scope is ErrorScope.Batch or ErrorScope.Windowed && e.Pattern.IsMatch(firstLine));
    }
}

public sealed record VerdictResult(string Result, string Reason, int ExitCode, string? Detail,
    IReadOnlyList<string> Findings, IReadOnlyList<string> CoverageMessages, ErrorRuleResult Errors, int EndTick);

/// The check events of one role (economy plan Task 10): how many there were and the texts of the failed ones.
public sealed record CheckSummary(int Count, IReadOnlyList<string> Failed);

public static class Verdict
{
    private const string DiffersMarker = " differs from reference ";
    private const string DifferNamePrefix = "Standalone desync check: ";
    private const string ReportedPrefix = "Desync reported by ";
    private const string JoinPointPrefix = "Join point started at tick ";

    /// One text per `latestart` event the driver wrote (LateStartGuard): the role, the step, its timer and the timer the role
    /// began playing at.
    public static IReadOnlyList<string> LateStartTexts(IReadOnlyList<InstanceFacts> instances)
    {
        var texts = new List<string>();
        foreach (var inst in instances)
            foreach (var e in inst.Events)
                if (e.Name == LateStartGuard.EventName)
                {
                    var due = e.GetInt("due");
                    var timer = e.GetInt("timer");
                    texts.Add($"{inst.Role}: step {e.Get("n")} (timer >= {due}) was due before {inst.Role} began playing at timer {timer}" +
                              (due is { } d && timer is { } t ? $", {t - d} timers late" : "") + $" (slack {e.Get("slack")}); its plan ran in a burst and was not judged");
                }

        return texts;
    }

    /// Per role, in the order of the instances: the number of `check` events and the text of each failed one. A check
    /// holds only when its ok field is exactly true, so a malformed check line reads as a failure.
    public static IReadOnlyDictionary<string, CheckSummary> Checks(RunFacts facts)
    {
        var result = new Dictionary<string, CheckSummary>();
        foreach (var inst in facts.Instances)
        {
            var count = 0;
            var failed = new List<string>();
            foreach (var e in inst.Events)
            {
                if (e.Name != "check") continue;
                count++;
                if (e.Get("ok") != "true")
                    failed.Add(e.Get(EventLine.TextKey) ?? e.Get("verb") ?? "a check failed");
            }

            result[inst.Role] = result.TryGetValue(inst.Role, out var old)
                ? new CheckSummary(old.Count + count, old.Failed.Concat(failed).ToList())
                : new CheckSummary(count, failed);
        }

        return result;
    }

    /// The read events (design-sync 2.7 and 14a) that differ between a and b: for each (what, tick) both roles read,
    /// the first read of each role, compared by its text. A read only one role made is not compared.
    public static IReadOnlyList<string> ReadDifferences(RunFacts facts)
    {
        Dictionary<(string What, int Tick), string> FirstReads(string role)
        {
            var reads = new Dictionary<(string, int), string>();
            foreach (var inst in facts.Instances.Where(i => i.Role == role))
                foreach (var e in inst.Events)
                    if (e.Name == ReadTargets.ReadEvent && e.Get("what") is { } what && e.GetInt("tick") is { } tick &&
                        !reads.ContainsKey((what, tick)))
                        reads[(what, tick)] = e.Get(EventLine.TextKey) ?? "";
            return reads;
        }

        var a = FirstReads("a");
        var b = FirstReads("b");
        return a.Where(r => b.TryGetValue(r.Key, out var other) && other != r.Value)
            .OrderBy(r => r.Key.Tick).ThenBy(r => r.Key.What, StringComparer.Ordinal)
            .Select(r => $"read {r.Key.What} at {r.Key.Tick}: a {r.Value}, b {b[r.Key]}")
            .ToList();
    }

    // The detail of a run that ended error or inconclusive while checks failed: its own detail (else its reason) and
    // the count, so a check that failed because the run paused or hung never reads as a product failure.
    private static string? WithFailedChecks(string? detail, string reason, int failed) =>
        failed == 0 ? detail : $"{detail ?? reason}; {failed} checks failed";

    public static VerdictResult Decide(RunFacts facts, KnownErrors known)
    {
        var checks = Checks(facts);
        var failedChecks = checks.Values.Sum(c => c.Failed.Count);
        var errors = ErrorRule.Check(facts.Instances, facts.ServerErrors, known, facts.Scenario);
        var coverage = facts.Scenario == HostedRun.Name ? Coverage.CheckHosted(facts) : Coverage.Check(facts);
        var endTick = facts.Polls.Count == 0 ? -1 : facts.Polls[^1].ServerTick;

        // 1. Findings.
        var findings = new List<string>();
        // A precondition that did not come about (Preconditions): the checks that rest on it prove nothing.
        var unmet = Preconditions.Unmet(facts.Instances);
        findings.AddRange(unmet.Select(u => $"precondition: {u.Role} {u.Text}"));
        var unmetDetail = unmet.Count == 0 ? null
            : $"{unmet[0].Role}: precondition {unmet[0].Text}" + (unmet.Count > 1 ? $" (and {unmet.Count - 1} more)" : "");
        // A role that began playing long after its plan's first timed step was due (LateStartGuard): it ran its plan in one
        // burst after the other role's actions, so its preconditions and checks read the wrong state. Judged below the desync
        // rules, so a desync still wins, and above the checks, so a false `fail check` ends inconclusive.
        // A console action the rig sent far past its tick (LateStartGuard.ActionIsLate) says the same of the whole row.
        var lateTexts = LateStartTexts(facts.Instances).Concat(facts.LateActions ?? []).ToList();
        findings.AddRange(lateTexts.Select(t => "late-start: " + t));
        var monitor = false;
        var client = false;
        // A heal that passed its checks: the differences it names are the fault the row applied, not findings.
        var accepted = facts.Heal is { AcceptedDiffers: > 0 } ? facts.Heal : null;
        var acceptedLeft = accepted?.AcceptedDiffers ?? 0;
        foreach (var poll in facts.Polls)
            foreach (var p in poll.Players)
                if (p.Diverged && !(accepted != null && p.At == accepted.AcceptedAt))
                {
                    var text = $"{p.Player} diverged at tick {p.At}";
                    if (!findings.Contains(text))
                        findings.Add(text);
                    monitor = true;
                }

        string? lastJoinPoint = null;
        foreach (var line in facts.ServerLines)
        {
            if (line.StartsWith(JoinPointPrefix, StringComparison.Ordinal))
                lastJoinPoint = line;
            else if (line.StartsWith(DifferNamePrefix, StringComparison.Ordinal) && line.Contains(DiffersMarker))
            {
                if (acceptedLeft > 0)
                {
                    acceptedLeft--;
                    continue;
                }

                findings.Add(line);
                if (lastJoinPoint != null)
                    findings.Add("after: " + lastJoinPoint);
                monitor = true;
            }
        }

        foreach (var inst in facts.Instances)
            foreach (var e in inst.Events)
                if (e.Name == "desynced")
                {
                    findings.Add($"{inst.Role} desynced at tick {e.Get("tick")}, zip {e.Get("zip")}");
                    client = true;
                }

        foreach (var line in facts.ServerLines)
            if (line.StartsWith(ReportedPrefix, StringComparison.Ordinal))
            {
                findings.Add(line);
                client = true;
            }

        var digest = false;
        if (facts.Digest?.Summary.FirstDiff is { } diff && accepted == null)
        {
            findings.Add("digest: " + DigestComparer.Describe(diff));
            digest = true;
        }

        // The feel figures are report-only: a miss is a finding and never changes the result.
        if (facts.Feel != null)
            findings.AddRange(facts.Feel.Findings);
        if (facts.Hold != null)
            findings.AddRange(facts.Hold.Violations.Concat(facts.Hold.Missing).Select(v => "hold: " + v));
        // A violation of a heal row is the row's own check failing: a `fail`, not a desync, unless a client desync file
        // says the game itself broke, and only for a run that reached its end (or ended at the finding of the off row).
        var healFails = false;
        if (facts.Heal is { } healResult)
        {
            var prefix = healResult.Kind == HealKind.Off ? "heal-off: " : "heal: ";
            findings.AddRange(healResult.Violations.Select(x => prefix + x));
            healFails = healResult.Violations.Count > 0 && !client && facts.End is RigEnd.ReachedEnd or RigEnd.Finding;
        }

        if (facts.Link != null)
        {
            findings.AddRange(facts.Link.Violations.Select(v => $"link: {v.Check} {v.Name}: {v.Detail}"));
            findings.AddRange(facts.Link.Mixed.Select(m => "link: " + m + " is a mixed window and was not judged"));
        }

        // The server's lines about the world's faction list (R-FID1): a violation is a check of the scenario that failed.
        if (facts.ServerLog != null)
            findings.AddRange(facts.ServerLog.Violations.Select(x => "log: " + x));

        var checkpointDiffers = false;
        var checkpointMissing = false;
        if (facts.Checkpoints is { } checkpoints)
            foreach (var item in checkpoints.Items)
            {
                if (item.Missing != null)
                {
                    findings.Add($"checkpoint {item.Tick}: missing on {item.Missing}");
                    checkpointMissing = true;
                }
                else if (item.Differs.Count > 0)
                {
                    findings.Add($"checkpoint {item.Tick}: {string.Join(", ", item.Differs)}");
                    checkpointDiffers = true;
                }
            }

        var readDiffs = ReadDifferences(facts);
        findings.AddRange(readDiffs);
        var reads = readDiffs.Count > 0;

        var checkpoint = checkpointDiffers && facts.Checkpoints!.Trusted;
        if (!healFails && (monitor || client || digest || checkpoint || reads))
        {
            var tokens = new List<string>();
            if (monitor) tokens.Add("monitor");
            if (client) tokens.Add("client");
            if (digest) tokens.Add("digest");
            if (checkpoint) tokens.Add("checkpoint");
            if (reads) tokens.Add("reads");
            // fault-heal-twice reads as desync at the second fault, which is the row's expected result when the cap held.
            var capDetail = facts.Heal is { Kind: HealKind.Twice, Healed: true } ? "cap held at second fault" : null;
            return new VerdictResult("desync", string.Join(",", tokens), 1, capDetail, findings, coverage, errors, endTick);
        }

        // 1b. A heal row's own check failed (HealCheck): the violation texts are the detail.
        if (healFails)
        {
            var heal = facts.Heal!;
            return new VerdictResult("fail", heal.Kind == HealKind.Off ? "heal-off" : "heal", ExitCodes.Fail,
                heal.Violations[0] + (heal.Violations.Count > 1 ? $" (and {heal.Violations.Count - 1} more)" : ""),
                findings, coverage, errors, endTick);
        }

        // 2. The rig could not run the scenario.
        var errorToken = facts.End switch
        {
            RigEnd.StartFailed => "start",
            RigEnd.Hang => "hang",
            RigEnd.Window => "window",
            RigEnd.Plan => "plan",
            RigEnd.Version => "version",
            RigEnd.Crash => "crash",
            _ => null
        };
        // A plan step that failed after a late start (LateStartGuard) failed on state the late role read after the other
        // role's actions: the late start is the cause, so it outranks the plan error. Other errors (a hang, a crash) stay.
        var endDetail = facts.EndDetail;
        if (errorToken == "plan" && lateTexts.Count > 0)
        {
            errorToken = null;
            endDetail = lateTexts[0] + (lateTexts.Count > 1 ? $" (and {lateTexts.Count - 1} more)" : "") +
                        (facts.EndDetail == null ? "" : "; plan error after it: " + facts.EndDetail);
        }

        if (errorToken != null)
            return new VerdictResult("error", errorToken, 3,
                WithFailedChecks(facts.EndDetail, errorToken, failedChecks), findings, coverage, errors, endTick);

        // The owner's game appeared and the run stopped its instances at once (A63): nothing else to say about it.
        if (facts.End == RigEnd.OwnersGame)
            return new VerdictResult("inconclusive", "owners-game", 2,
                WithFailedChecks(facts.EndDetail, "owners-game", failedChecks), findings, coverage, errors, endTick);

        // 3. Inconclusive.
        var inconclusive = new List<string>();
        if (lateTexts.Count > 0) inconclusive.Add("late-start");
        inconclusive.AddRange(errors.Reasons);
        if (errors.LogLimit) inconclusive.Add("loglimit");
        if (coverage.Count > 0) inconclusive.Add("coverage");
        if (facts.Digest is { OnA: true, OnB: true, Summary.Level0Ticks: 0 }) inconclusive.Add("digest-missing");
        if (checkpointDiffers) inconclusive.Add("checkpoint-untrusted");
        if (checkpointMissing) inconclusive.Add("checkpoint-missing");
        if (facts.Hold is { Missing.Count: > 0 }) inconclusive.Add("hold-missing");
        if (unmet.Any(u => !u.Leg)) inconclusive.Add("precondition");
        if (facts.JoinOrder is { Problem: not null }) inconclusive.Add("joinpoint-order");
        switch (facts.End)
        {
            case RigEnd.Paused: inconclusive.Add("paused"); break;
            case RigEnd.Slow: inconclusive.Add("slow"); break;
            case RigEnd.Stopped: inconclusive.Add("stopped"); break;
        }
        if (inconclusive.Count > 0)
        {
            var reason = string.Join(",", inconclusive);
            return new VerdictResult("inconclusive", reason, 2,
                WithFailedChecks(endDetail ?? (lateTexts.Count > 0 ? lateTexts[0] + (lateTexts.Count > 1 ? $" (and {lateTexts.Count - 1} more)" : "")
                        : reason == "precondition" ? unmetDetail : reason == "joinpoint-order" ? facts.JoinOrder!.Problem : null),
                    reason, failedChecks),
                findings, coverage, errors, endTick);
        }

        // 4a. The two roles' raw viewer readings differ (R-VTR1, R-VTR2 check (a)): a difference in simulated state between the PCs.
        // A desync verdict is only the digest's, so this is a fail of its own, and it names how many differences moved a tick rate.
        if (facts.ViewerAgree is { Violations.Count: > 0 } agree)
            return new VerdictResult("fail", "viewers-agree", ExitCodes.Fail,
                agree.Violations[0] + (agree.Violations.Count > 1 ? $" (and {agree.Violations.Count - 1} more)" : "") +
                $"; {agree.RateDiffers} of them a 0 against a number above 0" +
                (failedChecks > 0 ? $"; {failedChecks} exact count checks failed too" : ""),
                findings, coverage, errors, endTick);

        // 4b0. A presence row's view was not restored after a return of B (ViewRestoreCheck): the restore ran too late, never, or restored
        // another thing. A batch B never draws, so it never restores: the rig refuses that run, and this rule fails it if it happens.
        if (facts.ViewRestore is { Violations.Count: > 0 } restore)
            return new VerdictResult("fail", "view", ExitCodes.Fail,
                restore.Violations[0] + (restore.Violations.Count > 1 ? $" (and {restore.Violations.Count - 1} more)" : ""),
                findings, coverage, errors, endTick);

        // 4. A check of the scenario failed: the product did something the scenario says it must not.
        foreach (var inst in facts.Instances)
            if (checks[inst.Role].Failed.Count > 0)
                return new VerdictResult("fail", "check", ExitCodes.Fail, $"{inst.Role}: {checks[inst.Role].Failed[0]}",
                    findings, coverage, errors, endTick);

        // 4b. A colony that was away advanced, did not stop, or changed across a join point.
        if (facts.Hold is { Violations.Count: > 0 } hold)
            return new VerdictResult("fail", "hold", ExitCodes.Fail,
                hold.Violations[0] + (hold.Violations.Count > 1 ? $" (and {hold.Violations.Count - 1} more)" : ""),
                findings, coverage, errors, endTick);

        // 4c. The visit link's readings differ between the clients or miss what the scenario expects.
        if (facts.Link is { Violations.Count: > 0 } link)
        {
            var first = link.Violations[0];
            return new VerdictResult("fail", "link", ExitCodes.Fail,
                $"{first.Check} {first.Name}: {first.Detail}" +
                (link.Violations.Count > 1 ? $" (and {link.Violations.Count - 1} more)" : ""),
                findings, coverage, errors, endTick);
        }

        // 4d. The server's log lacks what the scenario expects of it (the faction list rows).
        if (facts.ServerLog is { Violations.Count: > 0 } serverLog)
            return new VerdictResult("fail", "log", ExitCodes.Fail,
                serverLog.Violations[0] + (serverLog.Violations.Count > 1 ? $" (and {serverLog.Violations.Count - 1} more)" : ""),
                findings, coverage, errors, endTick);

        // 4e. A precondition of a leg did not come about and no other leg failed: the row proves nothing about that leg, and no
        // other leg failed, so the run is inconclusive instead of a pass.
        if (unmet.Count > 0)
            return new VerdictResult("inconclusive", "precondition", 2, unmetDetail, findings, coverage, errors, endTick);

        // 4f. A presence row's plan did not reach every return of B (ViewRestoreCheck): what it did reach was judged above (a failed restore
        // is a fail), and the rest proves nothing, so the run is inconclusive instead of a pass.
        if (facts.ViewRestore is { Unreached: { } unreached })
            return new VerdictResult("inconclusive", "view-unreached", 2, unreached, findings, coverage, errors, endTick);

        // 5. Pass.
        var passDetail = facts.Heal is { Kind: HealKind.Once, Healed: true, HealTick: { } healTick }
            ? $"healed at join point {healTick}"
            : null;
        return new VerdictResult("pass", "", 0, passDetail, findings, coverage, errors, endTick);
    }
}

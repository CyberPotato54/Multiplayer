using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// The drift healing rows: which heal row a scenario is, and what the rig expects of the server's log, the chat, the
/// instances' events and the digests.
public enum HealKind { None, Once, Twice, Off }

/// What the heal oracle found. Violations: one text per failed check, each already prefixed (`heal: `, `heal-off: `
/// is added by the verdict). Healed: no violation. HealTick: the join point tick J the player was reloaded from.
/// AcceptedDiffers: how many of the run's `differs` lines (the first ones) the verdict does not count as findings, and
/// AcceptedAt: the window tick of that difference (the verdict skips the diverged flag of that tick too). Both are 0
/// when the check found a violation, so a wrong product reads as the plain desync it is.
public sealed record HealResult(HealKind Kind, bool Healed, IReadOnlyList<string> Violations, long? HealTick,
    int AcceptedDiffers = 0, int AcceptedAt = -1);

/// Everything the oracle reads. Lines: the server log lines of the run that the rig gathers for the heal rows
/// (HealCheck.IsHealLine), in order. Events of both roles in order. Digest texts are the two digest.log bodies (null
/// when the run wrote none). StatusJson: the text of the server's status.json after the run, null when absent.
/// FaultTick: the timer of the plan's fault, SecondFaultTick the second fault of fault-heal-twice.
public sealed record HealFacts(IReadOnlyList<string> Lines, string NameA, string NameB,
    IReadOnlyList<HarnessEvent> EventsA, IReadOnlyList<HarnessEvent> EventsB, string? DigestA, string? DigestB,
    IReadOnlyList<SyncStatsPoll> Polls, string? StatusJson, int FaultTick = 3000, int SecondFaultTick = 11000);

/// Every product text the heal rows read, in one place, as merged into int/v0.1.2 (merge 7c5354a0). Each member names the
/// product file it comes from; when the product changes one, this block is the only place to change. The phrase
/// "differs from reference" belongs to the sync monitor's own line only (MonitorDiffersPattern): the healer's lines say
/// "drifted from", so a pattern that counts monitor lines never matches a heal line.
public static class HealTexts
{
    /// The reason the monitor names for the fault-count fault (docs/harness.md, rows fault-count).
    public const string FaultReason = "Wrong random state for the world";

    /// Source/Common/StandaloneSyncMonitor.cs: the lines of the monitor.
    public const string DiffersPrefix = "Standalone desync check: ";
    public const string MatchesMarker = " matches reference ";
    public const string MonitorDiffersMarker = " differs from reference ";

    /// The monitor's differs line (StandaloneSyncMonitor.cs, "differs from reference {ref} in the window starting at tick").
    public const string MonitorDiffersPattern =
        @"^Standalone desync check: (?<n>\S+) differs from reference (?<r>\S+) in the window starting at tick (?<t>\d+): (?<why>.*)\.$";

    /// The monitor's matches line (StandaloneSyncMonitor.cs, logged once per player until Forget clears it).
    public const string MatchesPattern =
        @"^Standalone desync check: (?<n>\S+) matches reference (?<r>\S+) at tick (?<t>\d+)";

    /// Source/Common/Standalone/DriftHealTexts.cs: the healer's log lines all start with this.
    public const string HealPrefix = "Desync heal: ";

    /// Source/Common/WorldData.cs: the join point lines (ServerLog.Log on a standalone server).
    public const string JoinPointStartedPrefix = "Join point started at tick ";
    public const string JoinPointCompletedPrefix = "Join point completed at tick ";

    /// Source/Common/Timing/ServerTimingText.cs (JoinPoint), written by WorldData.EndJoinPointCreation when
    /// LogsTimings holds, that is when Server.timings is set; Source/Server/Modules/OpsModule.cs sets it in AfterLoad of
    /// every server host, so a harness server always writes the line.
    public const string TimingJoinPointPrefix = "Timing: join point at tick ";
    public const string TimingJoinPointPattern =
        @"^Timing: join point at tick (?<t>\d+) \((?<cause>[^,]+), issuer (?<i>[^)]+)\)";

    /// Source/Common/Standalone/LagTexts.cs (L410) with DriftHealTexts.ReasonHeld, written by CommandGate.Admit for a held
    /// player's Sync, Designator and DebugTools commands. Allowed in a heal row, never required.
    public const string DroppedCommandPrefix = "Command policy: dropped ";

    /// Source/Common/Standalone/DriftHealTexts.cs (AbortedOwn), logged by DriftHealer.cs:203 when the join point of a drifted
    /// issuer is aborted: a violation in a heal row.
    public const string JoinPointAbortedPrefix = "Join point aborted:";

    /// Source/Common/Timing/ServerTimingText.cs (WorldForJoiner), written by ServerLoadingState.SendWorldData (line 95-100)
    /// every time a player is sent the world: at its join and at each rejoin, never at a catch-up. The rows count these
    /// lines to tell a reload of B from a catch-up, and to show that A is never reloaded.
    public const string WorldForPrefix = "Timing: world for ";

    /// Source/Common/Timing/JoinPointCauses.cs (Desync).
    public const string DesyncCause = "desync";

    /// DriftHealTexts.Reload: the chat line just before the reload.
    public static string Reload(string tick) =>
        $"Your game drifted from the server's at tick {tick}. The server reloads it now from the world it has " +
        "stored. Keep the game open.";

    /// DriftHealTexts: every chat line of the reload and the cap starts with this.
    public const string ChatPrefix = "Your game drifted";

    /// DriftHealTexts.Limit with one reload: the chat line of the cap.
    public static string Limit(string tick) =>
        $"Your game drifted from the server's at tick {tick}. The server has reloaded it 1 time in the last hour, so " +
        "it leaves it as it is now. Leave to the main menu and join again to reload it yourself.";

    /// DriftHealTexts.GaveUp: the chat line of a heal that was dropped (no rejoin within 60 seconds, no join point).
    public const string GaveUp =
        "Your game differs from the server's and the server could not reload it. " +
        "Leave to the main menu and join again to reload it yourself.";

    /// DriftHealTexts.Left with the cap's reason (DriftHealer.Step: "it was reloaded {used} time(s) in the last hour").
    public static string Left(string name) =>
        $"{HealPrefix}{name} is left as it is: it was reloaded 1 time in the last hour.";

    /// DriftHealTexts.Checking (DriftHealer.OnDiverged) and DriftHealTexts.Asked (DriftHealer.TrySendReload).
    public static string Checking(string name, string reference, string tick) =>
        $"{HealPrefix}{name} drifted from {reference} at tick {tick}. Checking in 10 seconds.";

    public static string Asked(string name, string tick) =>
        $"{HealPrefix}asked {name} to reload from the join point at tick {tick}.";

    /// Source/Server/Ops/StatusFileWriter.cs (WriteBoolean "heal", WriteNumber "healed" in the object "desync"), from
    /// ServerStatus.StatusDesync(Heal, Healed): heal is the switch, healed the count of reloads asked.
    public const string StatusDesync = "desync", StatusHeal = "heal", StatusHealed = "healed";

    /// Every text and pattern above that is matched as text, by name; the test of the phrase "differs from reference"
    /// reads it.
    public static IReadOnlyDictionary<string, string> Texts => new Dictionary<string, string>
    {
        ["MonitorDiffersPattern"] = MonitorDiffersPattern, ["MatchesPattern"] = MatchesPattern,
        ["HealPrefix"] = HealPrefix, ["JoinPointStartedPrefix"] = JoinPointStartedPrefix,
        ["JoinPointCompletedPrefix"] = JoinPointCompletedPrefix, ["TimingJoinPointPattern"] = TimingJoinPointPattern,
        ["DroppedCommandPrefix"] = DroppedCommandPrefix, ["Reload"] = Reload("1"), ["ChatPrefix"] = ChatPrefix,
        ["Limit"] = Limit("1"), ["GaveUp"] = GaveUp, ["Left"] = Left("B"), ["Checking"] = Checking("B", "A", "1"),
        ["Asked"] = Asked("B", "1"), ["JoinPointAbortedPrefix"] = JoinPointAbortedPrefix, ["WorldForPrefix"] = WorldForPrefix
    };
}

public static class HealCheck
{
    /// How far the window tick of the fault may lie from the timer the plan applied it at (2,971 to 3,030 for 3,000).
    public const int WindowBefore = 29, WindowAfter = 30;

    /// The timers B applied the two faults at. A heal row's faults count from B's first playing frame, so the plan holds
    /// offsets and B writes the timer it fired at with each fault event; those timers win. Without them the plan's numbers
    /// stand (an absolute fault). A second fault that never fired keeps its distance from the first.
    public static (int First, int Second) FaultTimersOf(IReadOnlyList<HarnessEvent> bEvents, IReadOnlyList<int> planNumbers)
    {
        var fired = new List<int>();
        foreach (var e in bEvents)
            if (e.Name == "fault" && e.Get("verb") == "fault-count" && e.GetInt("timer") is { } t)
                fired.Add(t);
        fired.Sort();

        var planFirst = planNumbers.Count > 0 ? planNumbers[0] : 3000;
        var planSecond = planNumbers.Count > 1 ? planNumbers[1] : Scenarios.SecondFaultTimer;
        if (fired.Count == 0) return (planFirst, planSecond);
        if (fired.Count > 1) return (fired[0], fired[1]);
        return (fired[0], fired[0] + (planSecond - planFirst));
    }

    /// The ticks the digests must agree on after the reload.
    public const int MinComparedTicks = 3000;

    private static readonly Regex Differs = new(HealTexts.MonitorDiffersPattern, RegexOptions.CultureInvariant);

    private static readonly Regex Matches = new(HealTexts.MatchesPattern, RegexOptions.CultureInvariant);

    private static readonly Regex TimingJoinPoint = new(HealTexts.TimingJoinPointPattern, RegexOptions.CultureInvariant);

    /// The `fault-heal` scenarios refuse every mode but Log: the healer acts only while the desync check is in Log mode.
    public static string? ModeRefusal(string scenario, Multiplayer.Common.StandaloneDesyncCheck mode) =>
        scenario is "fault-heal" or "fault-heal-twice" && mode != Multiplayer.Common.StandaloneDesyncCheck.Log
            ? $"{scenario} needs --mode Log: the healer acts only while standaloneDesyncCheck is Log"
            : null;

    /// A `Timing: world for {name} built in ...` line of that player.
    public static bool IsWorldFor(string line, string name) =>
        line.StartsWith(HealTexts.WorldForPrefix + name + " built in ", StringComparison.Ordinal);

    /// Whether the rig keeps a server log line for the heal oracle.
    public static bool IsHealLine(string text) =>
        text.StartsWith(HealTexts.HealPrefix, StringComparison.Ordinal) ||
        text.StartsWith(HealTexts.DroppedCommandPrefix, StringComparison.Ordinal) ||
        text.StartsWith(HealTexts.JoinPointStartedPrefix, StringComparison.Ordinal) ||
        text.StartsWith(HealTexts.JoinPointCompletedPrefix, StringComparison.Ordinal) ||
        text.StartsWith(HealTexts.TimingJoinPointPrefix, StringComparison.Ordinal) ||
        text.StartsWith(HealTexts.WorldForPrefix, StringComparison.Ordinal) ||
        text.StartsWith(HealTexts.JoinPointAbortedPrefix, StringComparison.Ordinal) ||
        text.StartsWith(HealTexts.DiffersPrefix, StringComparison.Ordinal) &&
        (text.Contains(HealTexts.MonitorDiffersMarker, StringComparison.Ordinal) ||
         text.Contains(HealTexts.MatchesMarker, StringComparison.Ordinal));

    // ---- R-HEAL1 ----

    public static HealResult Judge(HealFacts f)
    {
        var v = new List<string>();
        var core = Core(f, v, twice: false);
        if (core.Differs.Count == 0)
            return Result(HealKind.Once, v, null, 0, -1);

        // The stats book clears the diverged flag of a player at its first clean window after its reload (SyncStatsBook, v0.1.3),
        // and keeps the tick of the last divergence as `at`. Two things are needed in the last poll: a segment of B that opened
        // after the join point and compared at least one window (the evidence that B was compared again), and B's flag cleared
        // (the evidence that the book saw the clean window). A 0.1.2 server never clears the flag, so this check reads RED on it
        // by design: that server is the control of the check. R-HEAL3 (JudgeTwice) does not read the flag: its second fault
        // leaves B diverged.
        if (f.Polls.Count == 0) v.Add("no syncstats poll");
        else
        {
            var last = f.Polls[^1];
            if (!last.Segments.Any(s => s.Player == f.NameB && s.First >= core.J && s.Compared >= 1))
                v.Add($"the last syncstats poll holds no segment of {f.NameB} that compared a window after the join point at {core.J}");
            var line = last.Players.FirstOrDefault(p => p.Player == f.NameB);
            if (line == null)
                v.Add($"the last syncstats poll holds no player line for {f.NameB}");
            else if (line.Diverged)
                v.Add($"the last syncstats poll still shows {f.NameB} diverged after the heal");
        }

        JudgeStatus(f.StatusJson, expectHealed: 1, v);
        Digests(f, v, core, untilTick: null);
        return Result(HealKind.Once, v, core.J, core.Differs.Count > 0 ? 1 : 0, core.T);
    }

    // ---- R-HEAL3 ----

    /// The cap: the first fault heals as in R-HEAL1; the second fault is left as it is (one cap line, one cap chat line, no
    /// second reload). The run goes on to its end, so the digests are compared from the reload to the second fault only.
    public static HealResult JudgeTwice(HealFacts f)
    {
        var v = new List<string>();
        var core = Core(f, v, twice: true);
        if (core.Differs.Count == 0)
            return Result(HealKind.Twice, v, null, 0, -1);

        var second = core.AllDiffers.Count >= 2 ? core.AllDiffers[1] : null;
        if (second == null)
            v.Add($"no second differs line for {f.NameB}");
        else
        {
            if (second.Tick < f.SecondFaultTick - WindowBefore || second.Tick > f.SecondFaultTick + WindowAfter)
                v.Add($"the second differs line names tick {second.Tick}, outside {f.SecondFaultTick - WindowBefore} to " +
                      $"{f.SecondFaultTick + WindowAfter}");
            var after = f.Lines.Skip(second.Index + 1).ToList();
            var cap = HealTexts.Left(f.NameB);
            var capCount = after.Count(l => l == cap);
            if (capCount != 1)
                v.Add($"expected exactly one cap line after the second fault, found {capCount}: {cap}");
            if (after.Any(l => l.StartsWith(HealTexts.HealPrefix + "asked ", StringComparison.Ordinal)))
                v.Add($"the server asked {f.NameB} to reload a second time");
            if (after.Any(l => l.StartsWith(HealTexts.JoinPointStartedPrefix, StringComparison.Ordinal)))
                v.Add("a join point started after the second fault");
            var checking2 = HealTexts.Checking(f.NameB, f.NameA, second.Tick.ToString(CultureInfo.InvariantCulture));
            if (after.Count(l => l == checking2) != 1)
                v.Add($"expected exactly one heal line after the second fault: {checking2}");
            var otherAfter = after.Where(l => l.StartsWith(HealTexts.HealPrefix, StringComparison.Ordinal) && l != checking2 && l != cap
                                              && !l.StartsWith(HealTexts.HealPrefix + "asked ", StringComparison.Ordinal)).ToList();
            if (otherAfter.Count > 0) v.Add("an unexpected heal line after the second fault: " + otherAfter[0]);

            var limitChat = HealTexts.Limit(second.Tick.ToString(CultureInfo.InvariantCulture));
            var limitCount = ChatLines(f.EventsB).Count(c => c.Text == limitChat);
            if (limitCount != 1)
                v.Add($"expected exactly one cap chat line to {f.NameB}, found {limitCount}: {limitChat}");
        }

        JudgeStatus(f.StatusJson, expectHealed: 1, v);
        Digests(f, v, core, untilTick: f.SecondFaultTick);
        return Result(HealKind.Twice, v, core.J, 1, core.T);
    }

    // ---- R-HEAL2 ----

    /// The off switch: with heal = false the server logs no heal line, B plays once and the status says heal is off.
    public static HealResult JudgeOff(HealFacts f)
    {
        var v = new List<string>();
        foreach (var line in f.Lines.Where(l => l.StartsWith(HealTexts.HealPrefix, StringComparison.Ordinal)))
            v.Add("the server logged a heal line: " + line);
        // B's world is sent once, when it joins; a reload would send it again (a catch-up writes no such line).
        var world = f.Lines.Count(l => IsWorldFor(l, f.NameB));
        if (world > 1)
            v.Add($"the server sent {f.NameB} its world {world} times, expected 1");
        var flag = StatusFlag(f.StatusJson, HealTexts.StatusHeal);
        if (flag == true)
            v.Add($"status.json {HealTexts.StatusDesync}.{HealTexts.StatusHeal} is true");
        else if (flag == null)
            v.Add($"status.json has no {HealTexts.StatusDesync}.{HealTexts.StatusHeal} (the merged server always writes it)");
        return Result(HealKind.Off, v, null, 0, -1);
    }

    // ---- The shared part ----

    private sealed record DiffersLine(int Index, string Name, string Reference, int Tick, string Why);

    private sealed record CoreFacts(IReadOnlyList<DiffersLine> Differs, IReadOnlyList<DiffersLine> AllDiffers, long J, int T,
        int? FromTimer);

    private static CoreFacts Core(HealFacts f, List<string> v, bool twice)
    {
        var lines = f.Lines;
        var all = new List<DiffersLine>();
        for (var i = 0; i < lines.Count; i++)
        {
            var m = Differs.Match(lines[i]);
            if (m.Success)
                all.Add(new DiffersLine(i, m.Groups["n"].Value, m.Groups["r"].Value,
                    int.Parse(m.Groups["t"].Value, CultureInfo.InvariantCulture), m.Groups["why"].Value));
        }

        var ofA = all.Where(d => d.Name == f.NameA).ToList();
        var ofB = all.Where(d => d.Name == f.NameB).ToList();
        var others = all.Where(d => d.Name != f.NameA && d.Name != f.NameB).ToList();
        if (ofA.Count > 0) v.Add($"the server logged a differs line for {f.NameA}, the reference");
        if (others.Count > 0) v.Add($"the server logged a differs line for {others[0].Name}");
        if (ofB.Count == 0)
        {
            v.Add($"no differs line for {f.NameB}");
            return new CoreFacts([], ofB, 0, 0, null);
        }

        var wantB = twice ? 2 : 1;
        if (ofB.Count != wantB)
            v.Add($"expected exactly {wantB} differs line{(wantB == 1 ? "" : "s")} for {f.NameB}, found {ofB.Count}");

        var first = ofB[0];
        var t = first.Tick;
        var tText = t.ToString(CultureInfo.InvariantCulture);
        if (t < f.FaultTick - WindowBefore || t > f.FaultTick + WindowAfter)
            v.Add($"the differs line names tick {t}, outside {f.FaultTick - WindowBefore} to {f.FaultTick + WindowAfter}");
        if (first.Reference != f.NameA)
            v.Add($"the differs line names the reference {first.Reference}, expected {f.NameA}");
        if (first.Why != HealTexts.FaultReason)
            v.Add($"the differs line names the reason '{first.Why}', expected '{HealTexts.FaultReason}'");

        // The part of the log that belongs to the first fault: up to the second differs line of B (or the end).
        var end = twice && ofB.Count >= 2 ? ofB[1].Index : lines.Count;
        var segment = lines.Skip(first.Index + 1).Take(end - first.Index - 1).ToList();

        var checkingText = HealTexts.Checking(f.NameB, f.NameA, tText);
        var checking = Index(segment, l => l == checkingText);
        if (checking.Count != 1) v.Add($"expected exactly one heal line '{checkingText}', found {checking.Count}");

        var started = Index(segment, l => l.StartsWith(HealTexts.JoinPointStartedPrefix, StringComparison.Ordinal));
        if (started.Count != 1)
            v.Add($"expected exactly one 'Join point started' line after the differs line, found {started.Count}");
        else if (!segment[started[0]].EndsWith(" by " + f.NameA + ".", StringComparison.Ordinal))
            v.Add($"the join point was not started by {f.NameA}: {segment[started[0]]}");

        var completed = Index(segment, l => l.StartsWith(HealTexts.JoinPointCompletedPrefix, StringComparison.Ordinal));
        long j = 0;
        if (completed.Count != 1)
            v.Add($"expected exactly one 'Join point completed' line after the differs line, found {completed.Count}");
        else
            long.TryParse(segment[completed[0]][HealTexts.JoinPointCompletedPrefix.Length..].TrimEnd('.'),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out j);
        var jText = j.ToString(CultureInfo.InvariantCulture);

        var timing = segment.Select(l => TimingJoinPoint.Match(l)).Where(m => m.Success)
            .Where(m => m.Groups["cause"].Value == HealTexts.DesyncCause).ToList();
        if (timing.Count == 0)
            v.Add($"no join point with the cause '{HealTexts.DesyncCause}' after the differs line");
        else if (completed.Count == 1 && timing.All(m => m.Groups["t"].Value != jText))
            v.Add($"the join point of cause '{HealTexts.DesyncCause}' is not the one completed at tick {j}");

        var asked = Index(segment, l => l.StartsWith(HealTexts.HealPrefix + "asked ", StringComparison.Ordinal));
        var askedText = HealTexts.Asked(f.NameB, jText);
        if (asked.Count != 1 || completed.Count == 1 && segment[asked[0]] != askedText)
            v.Add($"expected exactly one heal line '{askedText}', found {asked.Count}");

        var left = segment.Where(l => l.StartsWith(HealTexts.HealPrefix, StringComparison.Ordinal) &&
                                      l.Contains(" is left as it is", StringComparison.Ordinal)).ToList();
        if (left.Count > 0) v.Add("the server left the player as it is: " + left[0]);
        var otherHeal = segment.Where(l => l.StartsWith(HealTexts.HealPrefix, StringComparison.Ordinal) &&
                                           l != checkingText && l != askedText && !left.Contains(l)).ToList();
        if (otherHeal.Count > 0) v.Add("an unexpected heal line: " + otherHeal[0]);

        var abortedLines = segment.Where(l => l.StartsWith(HealTexts.JoinPointAbortedPrefix, StringComparison.Ordinal)).ToList();
        if (abortedLines.Count > 0) v.Add("a join point was aborted: " + abortedLines[0]);

        var afterAsked = asked.Count == 1 ? segment.Skip(asked[0] + 1).ToList() : [];
        var matchLines = afterAsked.Select(l => Matches.Match(l)).Where(m => m.Success && m.Groups["n"].Value == f.NameB).ToList();
        if (asked.Count == 1 && matchLines.Count != 1)
            v.Add($"expected exactly one 'matches reference' line for {f.NameB} after the reload, found {matchLines.Count}");
        // The line carries the tick of the window it compared. The windows of a join point's own tick are held back and
        // compared with that tick (StandaloneSyncMonitor.CompareJoinPointWindows, IsJoinPointTick), and B reloads at J, so the
        // first window of B after the reload can carry J itself. A line from before the reload would carry an earlier tick; it
        // is also excluded by its place after the asked line.
        else if (matchLines.Count == 1 && completed.Count == 1 &&
                 long.Parse(matchLines[0].Groups["t"].Value, CultureInfo.InvariantCulture) < j)
            v.Add($"the 'matches reference' line names tick {matchLines[0].Groups["t"].Value}, earlier than the join point at {j}");

        // The reload itself: the server sends B its world once more, and sends A none (a catch-up writes no such line).
        if (asked.Count == 1)
        {
            var afterAskedAll = lines.Skip(first.Index + 1 + asked[0] + 1).ToList();
            var worldB = afterAskedAll.Count(l => IsWorldFor(l, f.NameB));
            var worldA = afterAskedAll.Count(l => IsWorldFor(l, f.NameA));
            if (worldB != 1) v.Add($"the server sent {f.NameB} its world {worldB} times after the reload request, expected 1");
            if (worldA != 0) v.Add($"the server sent {f.NameA}, the reference, its world {worldA} times after the reload request");
        }

        // The order of the lines.
        if (checking.Count == 1 && started.Count == 1 && completed.Count == 1 && asked.Count == 1 &&
            !(checking[0] < started[0] && started[0] < completed[0] && completed[0] < asked[0]))
            v.Add("the heal lines are not in order: checking, join point started, completed, asked");

        // Chat.
        var chatText = HealTexts.Reload(tText);
        var chatB = ChatLines(f.EventsB);
        var driftB = chatB.Where(c => c.Text.StartsWith(HealTexts.ChatPrefix, StringComparison.Ordinal)).ToList();
        var reloadChat = driftB.Where(c => c.Text == chatText).ToList();
        if (reloadChat.Count != 1)
            v.Add($"expected exactly one chat line to {f.NameB} '{chatText}', found {reloadChat.Count}");
        var playingIdx = f.EventsB.Select((e, i) => (e, i)).Where(x => x.e.Name == "playing").Select(x => x.i).ToList();
        // B rises to playing again after the chat line (a catch-up may add more rises, so they are not counted).
        int? fromTimer = null;
        if (reloadChat.Count == 1)
        {
            var after = playingIdx.Where(i => i > reloadChat[0].Index).ToList();
            if (after.Count == 0)
                v.Add($"{f.NameB} has no playing event after the chat line");
            else
                fromTimer = f.EventsB[after[0]].GetInt("timer") ?? (int)j;
        }
        else if (playingIdx.Count >= 2)
            fromTimer = f.EventsB[playingIdx[^1]].GetInt("timer") ?? (int)j; // no chat to anchor on: the chat check reports it
        if (ChatLines(f.EventsA).Any(c => c.Text.StartsWith(HealTexts.ChatPrefix, StringComparison.Ordinal)))
            v.Add($"{f.NameA}, the reference, was told its game drifted");
        if (chatB.Any(c => c.Text == HealTexts.GaveUp))
            v.Add($"the server told {f.NameB} it could not reload it: {HealTexts.GaveUp}");

        if (f.EventsB.Count(e => e.Name == "boot") > 1) v.Add($"{f.NameB} restarted its process");
        if (f.EventsA.Count(e => e.Name == "boot") > 1) v.Add($"{f.NameA} restarted its process");

        return new CoreFacts([first], ofB, j, t, fromTimer);
    }

    private static List<int> Index(List<string> lines, Func<string, bool> pick) =>
        lines.Select((l, i) => (l, i)).Where(x => pick(x.l)).Select(x => x.i).ToList();

    private sealed record ChatLine(int Index, string Text);

    private static List<ChatLine> ChatLines(IReadOnlyList<HarnessEvent> events)
    {
        var result = new List<ChatLine>();
        for (var i = 0; i < events.Count; i++)
            if (events[i].Name == "chat" && events[i].Get(EventLine.TextKey) is { } text)
                result.Add(new ChatLine(i, text));
        return result;
    }

    // ---- Digests ----

    private static List<string> LevelZero(string text) =>
        text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();

    private static int? TimerOf(string line) =>
        DigestLine.TryParse(line, out var r) ? r.Timer : null;

    private static void Digests(HealFacts f, List<string> v, CoreFacts core, int? untilTick)
    {
        if (f.DigestA == null || f.DigestB == null)
        {
            v.Add("the run wrote no digests");
            return;
        }

        var a = LevelZero(f.DigestA);
        var b = LevelZero(f.DigestB);

        // A is not rolled back: its level 0 timers strictly increase.
        int? last = null;
        foreach (var line in a)
        {
            if (!DigestLine.TryParse(line, out var rec) || rec.Sampled) continue;
            if (last != null && rec.Timer <= last)
            {
                v.Add($"{f.NameA}'s digest goes back from tick {last} to {rec.Timer}: the reference was rolled back");
                break;
            }

            last = rec.Timer;
        }

        // B after the reload: the lines from the first one whose timer does not rise (the reload put B back).
        var reloadAt = -1;
        int? lastB = null;
        for (var i = 0; i < b.Count; i++)
        {
            if (!DigestLine.TryParse(b[i], out var rec) || rec.Sampled) continue;
            if (lastB != null && rec.Timer <= lastB)
            {
                reloadAt = i;
                break;
            }

            lastB = rec.Timer;
        }

        var full = new DigestComparer();
        foreach (var line in a) full.Add("a", line);
        foreach (var line in b) full.Add("b", line);
        if (full.FirstDiff is { } first && first.Tick < f.FaultTick - WindowBefore)
            v.Add($"the digests differ at tick {first.Tick}, before the fault at {f.FaultTick}");

        // The tick the comparison starts after: the timer of the first playing event of B after the reload chat line.
        if (core.FromTimer is not { } from)
        {
            // The reload check has reported what is missing (no chat line, or no playing event after it).
            return;
        }

        var after = new DigestComparer();
        foreach (var line in a)
            if (TimerOf(line) is { } t && t > from && (untilTick == null || t < untilTick)) after.Add("a", line);
        for (var i = reloadAt < 0 ? 0 : reloadAt; i < b.Count; i++)
            if (TimerOf(b[i]) is { } t && t > from && (untilTick == null || t < untilTick)) after.Add("b", b[i]);
        var summary = after.Summary();
        if (summary.FirstDiff is { } diff)
            v.Add("the digests differ after the reload: " + DigestComparer.Describe(diff));
        else if (summary.Level0Ticks < MinComparedTicks)
            v.Add($"only {summary.Level0Ticks} ticks were compared after the reload, expected {MinComparedTicks}");
    }

    // ---- status.json ----

    private static bool? StatusFlag(string? json, string name)
    {
        if (json == null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(HealTexts.StatusDesync, out var d) &&
                   d.TryGetProperty(name, out var p) && p.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? p.GetBoolean()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void JudgeStatus(string? json, int expectHealed, List<string> v)
    {
        if (json == null)
        {
            v.Add("status.json was not written");
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty(HealTexts.StatusDesync, out var d))
            {
                v.Add($"status.json has no {HealTexts.StatusDesync} object");
                return;
            }

            if (!d.TryGetProperty(HealTexts.StatusHealed, out var healed) || healed.ValueKind != JsonValueKind.Number ||
                healed.GetInt32() != expectHealed)
                v.Add($"status.json {HealTexts.StatusDesync}.{HealTexts.StatusHealed} is not {expectHealed}");
            if (!d.TryGetProperty(HealTexts.StatusHeal, out var heal) || heal.ValueKind != JsonValueKind.True)
                v.Add($"status.json {HealTexts.StatusDesync}.{HealTexts.StatusHeal} is not true");
        }
        catch (JsonException)
        {
            v.Add("status.json is not valid JSON");
        }
    }

    private static HealResult Result(HealKind kind, List<string> v, long? j, int accepted, int at) =>
        new(kind, v.Count == 0, v, j, v.Count == 0 ? accepted : 0, v.Count == 0 ? at : -1);
}

using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// <summary>A `precondition` event whose read did not hold: the role, its name, whether it is a leg precondition (the other legs of
/// the row still decide) and the event's text, which names the read and what it read.</summary>
public sealed record UnmetPrecondition(string Role, string Name, bool Leg, string Text);

/// <summary>The `precondition` events (verb `precondition`): a condition of the run that a row's checks rest on, such as a caravan
/// that still has path left to walk. A precondition that did not come about means the checks that depend on it prove nothing, so
/// the run ends inconclusive, never pass and never fail (Verdict.Decide).</summary>
public static class Preconditions
{
    public const string EventName = "precondition";

    public static IReadOnlyList<UnmetPrecondition> Unmet(IReadOnlyList<InstanceFacts> instances)
    {
        var list = new List<UnmetPrecondition>();
        foreach (var inst in instances)
            foreach (var e in inst.Events)
                if (e.Name == EventName && e.Get("ok") != "true")
                    list.Add(new UnmetPrecondition(inst.Role, e.Get("name") ?? "?", e.Get("scope") == DlcChecks.LegScope,
                        e.Get(EventLine.TextKey) ?? e.Get("name") ?? "a precondition did not hold"));
        return list;
    }
}

/// <summary>What the rig found about the order of a plan's console join point and B's rejoin: null Problem when the join point had
/// completed before B's rejoin step.</summary>
public sealed record JoinOrderResult(string? Problem);

/// <summary>
/// A row that judges what a replay of the command log also gets right (R-VTR1, R-VTR2: the viewer counts are not saved) is only a
/// test when B reloads from a join point that was taken after its counts were set. B's rejoin before that join point completes is
/// served the previous world, which is the seed plus the whole command log, so B replays every count and reads the true numbers:
/// the suspected defect would never be exercised and a pass would say the planners were wrong. The rig keeps a token log:
/// `sent` (the plan's console join point went out), `started`, `completed` and `aborted` (the server's join point lines) and
/// `rejoin` (B's rejoin step event); this reads it.
/// </summary>
public static class JoinOrderCheck
{
    public const string Sent = "sent", Started = "started", Completed = "completed", Aborted = "aborted", Rejoin = "rejoin";

    /// <summary>The role signal the rig raises once the join point the plan sent has completed (Done). A plan that must not rejoin
    /// before it puts its `rejoin` step on this event (dlc-qctx3): a timer gap cannot, because the console join point goes out
    /// whenever the rig's loop sees the clock (rig round 7: 145 timers late) and takes 15 to 27 s to build.</summary>
    public const string DoneSignal = "joinpoint-done";

    /// <summary>The role signal the rig raises when a server restart is over and every role that plays is playing again. A plan that reads
    /// after a restart takes its reads a settle after it (R-VTR3): a fixed timer was already due on a slow rig, when the restart came late.</summary>
    public const string ReturnedSignal = "returned";

    /// <summary>True when the log holds the plan's sent join point followed by the server's started and completed lines, with
    /// none aborted since the send. The same reading as Problem, without a rejoin to judge.</summary>
    public static bool Done(IReadOnlyList<string> log)
    {
        var sent = log.ToList().LastIndexOf(Sent);
        if (sent < 0) return false;
        var since = log.Skip(sent + 1).Where(t => t is Started or Completed or Aborted).ToList();
        if (since.Contains(Aborted)) return false;
        var started = since.IndexOf(Started);
        return started >= 0 && since.IndexOf(Completed, started + 1) >= 0;
    }

    /// <summary>The problem, or null: no rejoin yet (nothing to judge) or a join point that was sent by the plan and completed
    /// before the first rejoin, with none in flight or aborted since.</summary>
    public static string? Problem(IReadOnlyList<string> log)
    {
        var rejoin = log.ToList().IndexOf(Rejoin);
        if (rejoin < 0)
            return null;
        var sent = log.Take(rejoin).ToList().LastIndexOf(Sent);
        if (sent < 0)
            return "the console join point of the plan was never sent before B's rejoin step: B was served the join point of its own join or the older world";
        var since = log.Skip(sent + 1).Take(rejoin - sent - 1).Where(t => t is Started or Completed or Aborted).ToList();
        if (since.Contains(Aborted))
            return "the join point of the plan was aborted before B's rejoin step (a join point is aborted when its issuer rejoins): B was served the older world";
        var started = since.IndexOf(Started);
        if (started < 0)
            return "no join point started after the plan sent its console command (the command was refused, for example because a join point " +
                   "was already in progress; the log before the step: " + string.Join(" ", since.DefaultIfEmpty("no join point line")) +
                   "): B was served the join point of an earlier cause or the older world";
        if (since.IndexOf(Completed, started + 1) < 0)
            return "the join point the plan sent had not completed when B's rejoin step ran (the log before the step: " +
                   string.Join(" ", since.DefaultIfEmpty("no join point line")) + "): B was served the older world, replayed every count and reads the true numbers";
        return null;
    }
}

/// <summary>The cross-role check of the viewer rows: how many raw readings were compared, the differences found (each names the map,
/// the reading and both numbers) and how many of them are a 0 against a number above 0, the only difference that changes the tick rate
/// of a map (VTR is 1 when the count is above 0, else 15).</summary>
public sealed record ViewerAgreeResult(IReadOnlyList<string> Violations, int Compared, int RateDiffers);

/// <summary>
/// (a) of R-VTR1 and R-VTR2: A's and B's raw `viewers` readings are equal to each other, reading by reading. Both plans take the
/// same raw readings in the same order at the same timers (`expect-read viewers m *`, whose check text holds the number), so the
/// k-th raw reading of one role stands against the k-th of the other. A difference is a difference in simulated state between the
/// two PCs, which is the suspected defect; it is not by itself a desync (only a differing tick rate, a 0 against a number above 0,
/// can move a random stream, and only the digest compare of R-VTR2 shows that).
/// </summary>
public static class ViewerAgreeCheck
{
    private static readonly System.Text.RegularExpressions.Regex RawReading =
        new(@"^viewers (?<map>\d+): expected \*, read (?<read>\S+)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static IReadOnlyList<(int Map, string Read)> Readings(IReadOnlyList<HarnessEvent> events)
    {
        var list = new List<(int, string)>();
        foreach (var e in events)
            if (e.Name == "check" && e.Get("verb") == "expect-read" &&
                e.Get(EventLine.TextKey) is { } text && RawReading.Match(text) is { Success: true } m)
                list.Add((int.Parse(m.Groups["map"].Value), m.Groups["read"].Value));
        return list;
    }

    public static ViewerAgreeResult Check(IReadOnlyList<HarnessEvent> a, IReadOnlyList<HarnessEvent> b)
    {
        var ra = Readings(a);
        var rb = Readings(b);
        var violations = new List<string>();
        var rate = 0;
        var compared = 0;
        for (var k = 0; k < Math.Min(ra.Count, rb.Count); k++)
        {
            if (ra[k].Map != rb[k].Map)
            {
                violations.Add($"reading {k + 1}: a read map {ra[k].Map}, b read map {rb[k].Map} (the plans take the same readings in the same order)");
                continue;
            }

            compared++;
            if (ra[k].Read == rb[k].Read)
                continue;
            violations.Add($"viewers {ra[k].Map}, reading {k + 1}: a reads {ra[k].Read}, b reads {rb[k].Read}");
            if (ra[k].Read == "0" != (rb[k].Read == "0"))
                rate++;
        }

        if (ra.Count != rb.Count)
            violations.Add($"a holds {ra.Count} raw viewer readings, b holds {rb.Count}: a role stopped before its last reading");
        return new ViewerAgreeResult(violations, compared, rate);
    }
}

/// <summary>The result of the view restore rule (R-PRES2, R-PRES3): how many returns B made, in how many the first `view` event said
/// restored=map, the violations, and, when B made fewer returns than the row expects, a text saying the plan did not reach them (the
/// run proves nothing about the missing returns: the verdict is inconclusive, never a failure of the product).</summary>
public sealed record ViewRestoreResult(IReadOnlyList<string> Violations, int Returns, int Restored, string? Unreached = null);

/// <summary>
/// The verdict rule of the presence rows: after each of B's returns there is a `view` event with `restored=map`; a missing event or
/// another value fails the row. A return is B's `rejoin` or `connect` step (ok) or a process start after the first one (`boot`). The
/// event is written by the harness's watcher when ViewRecallClient restores (`Restores` grows), and the restore runs only when the
/// client draws (ViewRecallClient.Tick, on a Repaint), which a batch client never does: without the rule a batch B passes on a product
/// whose presence memory is deleted, because nothing else in the row reads the restore.
/// </summary>
public static class ViewRestoreCheck
{
    private static bool IsReturn(HarnessEvent e, ref bool booted)
    {
        if (e.Name == "boot")
        {
            var later = booted;
            booted = true;
            return later;
        }

        return e.Name == "step" && e.Get("ok") == "true" && e.Get("verb") is "rejoin" or "connect";
    }

    /// <summary>
    /// `late` is presence-late (memory off, B returns as a spectator): the first `view` event of a return must read none/NotMine and the
    /// last must read map (the retry after join-faction ran). A first event that already reads map means join-faction beat the
    /// restore and the retry was not exercised: inconclusive, never a pass.
    /// </summary>
    public static ViewRestoreResult Check(IReadOnlyList<HarnessEvent> b, int expectedReturns, bool late = false)
    {
        var booted = false;
        var returns = new List<int>();
        for (var i = 0; i < b.Count; i++)
            if (IsReturn(b[i], ref booted))
                returns.Add(i);
        var violations = new List<string>();
        var restored = 0;
        string? unreached = returns.Count < expectedReturns
            ? $"B made {returns.Count} returns, the row expects {expectedReturns}: the plan did not reach them"
            : null;
        for (var k = 0; k < returns.Count; k++)
        {
            var end = k + 1 < returns.Count ? returns[k + 1] : b.Count;
            var what = b[returns[k]].Name == "boot" ? "process start" : b[returns[k]].Get("verb");
            HarnessEvent? view = null;
            HarnessEvent? last = null;
            for (var i = returns[k] + 1; i < end; i++)
                if (b[i].Name == "view")
                {
                    view ??= b[i];
                    last = b[i];
                    if (!late) break;
                }

            if (late && view != null)
            {
                if (view.Get("restored") == "map")
                {
                    unreached ??= $"the first view event after B's return {k + 1} ({what}) already reads restored=map: join-faction beat the " +
                                  "join-time restore, so the retry was not exercised and an old product would pass";
                    continue;
                }

                if (view.Get("restored") != "none" || view.Get("reason") != "NotMine")
                    violations.Add($"the first view event after B's return {k + 1} ({what}) reads restored={view.Get("restored")}" +
                                   (string.IsNullOrEmpty(view.Get("reason")) ? "" : $" reason={view.Get("reason")}") + ", expected restored=none reason=NotMine (B returns as a spectator)");
                else if (last!.Get("restored") != "map")
                    violations.Add($"after B's return {k + 1} ({what}) the view stayed restored=none reason=NotMine: the retry of the restore after join-faction never ran");
                else
                    restored++;
                continue;
            }

            if (view == null)
                violations.Add($"no view event after B's return {k + 1} ({what}): the restore of the view did not run (a batch client never draws, " +
                               "so ViewRecallClient.Tick never runs and nothing is restored or remembered)");
            else if (view.Get("restored") != "map")
                violations.Add($"the view event after B's return {k + 1} ({what}) reads restored={view.Get("restored")}" +
                               (string.IsNullOrEmpty(view.Get("reason")) ? "" : $" reason={view.Get("reason")}") + ", expected restored=map");
            else
                restored++;
        }

        return new ViewRestoreResult(violations, returns.Count, restored, unreached);
    }
}

/// <summary>The presence rows (R-PRES2 `presence-rejoin`, R-PRES3 `presence-restart`): what they need of the launch modes and of B.</summary>
public static class PresenceRows
{
    /// <summary>The timer, from the seed's start, of B's steps that give it a view worth restoring: the camera away from the default
    /// and one selected colonist. B plays and its map is loaded by then; the first return is at a third of the run.</summary>
    public const int ViewAt = 3000;

    /// <summary>How many returns of B the row makes: the rejoin and the process start of presence-rejoin, the reconnect of presence-restart.</summary>
    /// <summary>presence-late: memory off, B returns as a spectator and the retry of the restore brings the view back.</summary>
    public static bool IsLate(string scenario) => scenario == "presence-late";

    public static int Returns(string scenario) => scenario switch { "presence-rejoin" => 2, "presence-restart" or "presence-late" => 1, _ => 0 };

    /// <summary>A text when B is not windowed, else null. The view memory restores and samples only when the client draws, and a batch
    /// client never does, so the row would pass without its evidence. `--mixed` is A windowed and B batch: it does not help.</summary>
    public static string? ModeRefusal(string scenario, LaunchMode a, LaunchMode b) =>
        Returns(scenario) > 0 && b != LaunchMode.Windowed
            ? $"{scenario} needs a windowed B: the view is remembered and restored only when the client draws " +
              "(ViewRecallClient.Tick runs on a Repaint) and a batch client never draws, so a batch B has nothing to restore and the row " +
              "would pass on a product with the presence memory deleted: run it with --windowed (both instances windowed; --mixed makes only A windowed)"
            : null;
}

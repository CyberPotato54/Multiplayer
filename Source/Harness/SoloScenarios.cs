using System.Globalization;
using Multiplayer.Harness.Shared;
using static Multiplayer.Harness.Scenarios;

namespace Multiplayer.Harness;

/// A gap of a solo-cycles run that lasts Minutes instead of the usual seconds; `--idle-gap M@g`.
public sealed record IdleGap(int Minutes, int Gap);

/// The options of the solo sessions plan (section 3 of the plan). Cycles, Stretch, GapSeconds, RestartEvery, KillEvery
/// and IdleGaps belong to solo-cycles; Factions, Hold and Autosave to every solo and pair scenario and to pods-usable
/// under --solo; SpeedB to pods-usable under --solo; Trade to the economy rows of Task 11b. A null Autosave is the
/// scenario's own default (day, or off on pair-churn); a null SpeedB is the run's --speed.
public sealed record SoloOptions(int Cycles = 2, int Stretch = 6000, int GapSeconds = 30, int RestartEvery = 2,
    int KillEvery = 0, IReadOnlyList<IdleGap>? IdleGaps = null, string Factions = "Remember", bool Hold = true,
    string? Autosave = null, bool Trade = false, int? SpeedB = null)
{
    /// The opening before stretch 1 (section 3.3).
    public const int OpeningTicks = 1200;

    /// The final segment where both roles play.
    public const int FinalTicks = 7200;

    /// The fewest ticks of a stretch: stretch 3's rejoin and its speed 3,600 timers after the return.
    public const int MinStretch = 4200;

    /// The ticks of a solo-cycles run, N = 1,200 + 2 C S + 7,200.
    public int Ticks => OpeningTicks + 2 * Cycles * Stretch + FinalTicks;

    public int Gaps => 2 * Cycles;

    /// The end of stretch k (k from 1), in ticks of play.
    public int StretchEnd(int k) => OpeningTicks + k * Stretch;

    /// The speed of stretch k: 3, 1, 2 and again.
    public static int SpeedOf(int k) => ((k - 1) % 3) switch { 0 => 3, 1 => 1, _ => 2 };

    /// Whether the rig restarts the server in the gap after stretch k (a kill is a restart too).
    public bool RestartsServerAfter(int k) => RestartEvery > 0 && k % RestartEvery == 0 || KillsServerAfter(k);

    public bool KillsServerAfter(int k) => KillEvery > 0 && k % KillEvery == 0;

    /// The seconds the return after gap k waits: the idle gap's minutes, else GapSeconds.
    public int DelayAfter(int k) =>
        (IdleGaps ?? []).FirstOrDefault(g => g.Gap == k) is { } idle ? idle.Minutes * 60 : GapSeconds;

    /// `60@14,30@3`: minutes at gap, comma separated; null for a text that is not that.
    public static IReadOnlyList<IdleGap>? ParseIdleGaps(string text)
    {
        var gaps = new List<IdleGap>();
        foreach (var part in text.Split(','))
        {
            var at = part.Split('@');
            if (at.Length != 2
                || !int.TryParse(at[0], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
                || !int.TryParse(at[1], NumberStyles.None, CultureInfo.InvariantCulture, out var gap)
                || minutes < 1 || gap < 1)
                return null;
            gaps.Add(new IdleGap(minutes, gap));
        }

        return gaps;
    }

    /// A text when an option holds a value the scenarios cannot run, else null.
    public string? Refusal()
    {
        if (Cycles < 1) return "--cycles needs a positive number";
        if (Stretch < MinStretch) return $"--stretch needs at least {MinStretch}";
        if (GapSeconds < 1) return "--gap needs a positive number";
        if (RestartEvery < 0) return "--restart-every needs 0 or a positive number";
        if (KillEvery < 0) return "--kill-every needs 0 or a positive number";
        foreach (var gap in IdleGaps ?? [])
            if (gap.Gap > Gaps)
                return $"--idle-gap names gap {gap.Gap}, the run has gaps 1 to {Gaps}";
        if (Factions is not ("Remember" or "Owned")) return "--factions needs Remember or Owned";
        if (Autosave != null && AutosaveOf(Autosave) == null) return "--autosave needs day, off or a number of minutes";
        if (SpeedB is < 1 or > 3) return "--speed-b needs 1, 2 or 3";
        return null;
    }
}

/// solo-cycles (section 3.3): two colonies take turns on an async multifaction server, one role at a time, with a gap
/// between the stretches in which nobody is online.
public static class SoloScenarios
{
    public const string Name = "solo-cycles";

    /// The timers after `playing` at which a return sends its own-map speed (SS6), so the server has seen the colony
    /// attended; ReturnSpeedSteps holds the step.
    private const int ReturnSpeedAt = 600;

    /// The scripted play of a stretch, in timer ticks after the role's `playing` (section 3.3): a yard, the world view
    /// on and off, and in stretch 3 a rejoin and the own-map speed again 600 timers after it. The offsets count from
    /// `playing`, and the plan's `timer +=` counts from the step before, so each step carries the difference.
    private const int YardAt = 900, WorldViewOnAt = 1800, WorldViewOffAt = 2100, RejoinAt = 3000, RespeedAfterRejoin = 600;

    /// The planned minutes (section 5, Task 11): Guard(N), one per return, the gaps' seconds, one per restart or kill
    /// and the idle gaps' minutes.
    public static int PlannedMinutes(int ticks, SoloOptions solo)
    {
        var restarts = Enumerable.Range(1, solo.Gaps).Count(solo.RestartsServerAfter);
        var idle = (solo.IdleGaps ?? []).Sum(g => g.Minutes);
        return Guard.PlannedMinutes(ticks) + (2 * solo.Cycles + 1) +
               (int)Math.Ceiling(solo.Gaps * solo.GapSeconds / 60.0) + restarts + idle;
    }

    public static ScenarioPlan Build(ScenarioOptions o)
    {
        var s = o.Solo ?? new SoloOptions();
        if (s.Trade)
            throw new ArgumentException("--trade needs the economy rows of the solo plan (Task 11b)", nameof(o));
        if (Scenarios.Refusal(o.Scenario, o.Seed) is { } refusal)
            throw new ArgumentException(refusal, nameof(o));
        if (s.Refusal() is { } bad)
            throw new ArgumentException(bad, nameof(o));
        var r = RolesOf(o);
        var n = s.Ticks;

        var actions = new List<RigAction> { FactionAdd(o) };
        for (var g = 1; g <= s.Gaps; g++)
            if (s.RestartsServerAfter(g))
                actions.Add(new RestartServerInGap(g, s.KillsServerAfter(g)));

        // The processes in order. A: stretch 1, then each odd stretch from 3, then the final segment. B: the opening,
        // then each even stretch, then the final segment.
        var planA = MakePlan("a", o, Stretch(r, "a", 1, s));
        var planB = MakePlan("b", o, Opening(r, "b"));
        for (var k = 2; k <= s.Gaps; k++)
        {
            var role = k % 2 == 1 ? "a" : "b";
            var other = role == "a" ? "b" : "a";
            actions.Add(new RestartInstanceAfterQuit(role, MakePlan(role, o, Stretch(r, role, k, s)),
                s.DelayAfter(k - 1), AfterExitOf: other));
        }

        var checkpoints = new[] { n - 1800, n - 600 };
        actions.Add(new RestartInstanceAfterQuit("a", MakePlan("a", o, Final(r, "a", n, checkpoints)),
            s.DelayAfter(s.Gaps), AfterExitOf: "b"));
        actions.Add(new RestartInstanceAfterQuit("b", MakePlan("b", o, Final(r, "b", n, checkpoints)), 0,
            AfterPlayingOf: "a"));

        // The restarts of one role run in list order, and the list above adds them by stretch: A's and B's lists
        // interleave but each role's own order is its stretch order.
        return StartShift.Apply(o, new ScenarioPlan(o.Scenario, n, planA, planB,
            SoloSettings(o, s, "day"), actions, null, null, "WhenLast", r.OwnMaps, null, checkpoints));
    }

    // B's opening: it joins, plays 1,200 ticks and leaves with a quit save that ends Skipped (A plays). It leaves 1,200
    // timers after its own playing, because the rig starts B after A plays and B plays about 2,000 ticks after the
    // seed's start (A117), so a mark at 1,200 would already lie behind it.
    private static List<PlanStep> Opening(Roles r, string role)
    {
        var steps = StartSteps(r, role, 3);
        steps.Add(new PlanStep(new PlanCondition(ConditionKind.TimerAfter, SoloOptions.OpeningTicks), "quit-save", []));
        steps.Add(When(MenuCondition(), "quit"));
        return steps;
    }

    // A stretch k of role P: the return (stretch 1 of A is the start), the scripted play, the end.
    private static List<PlanStep> Stretch(Roles r, string role, int k, SoloOptions s)
    {
        var speed = SoloOptions.SpeedOf(k);
        var map = r.MapOf(role);
        var steps = new List<PlanStep>();
        var at = 0;
        if (k == 1)
            steps.AddRange(StartSteps(r, role, speed));
        else
        {
            steps.Add(When(Playing(), "join-faction", Num(r.FactionOf(role))));
            steps.AddRange(ReturnSpeedSteps(map, speed));
            at = ReturnSpeedAt;
        }

        void Play(int offset, PlanStep step)
        {
            steps.Add(step with { Condition = new PlanCondition(ConditionKind.TimerAfter, offset - at) });
            at = offset;
        }

        Play(YardAt, When(Playing(), "yard-build", Num(map), "Wall", "Steel", "nowait"));
        Play(WorldViewOnAt, When(Playing(), "world-view", "on"));
        Play(WorldViewOffAt, When(Playing(), "world-view", "off"));
        if (k == 3)
        {
            Play(RejoinAt, When(Playing(), "rejoin"));
            Play(RejoinAt + RespeedAfterRejoin, When(Playing(), "speed", Num(speed), Num(map)));
            steps.Add(When(Playing(), "resume-paused", Num(map), Num(speed)));
        }

        var end = Timer(s.StretchEnd(k), k % 2 == 1 ? "quit-save" : "quit");
        steps.Add(end);
        if (k % 2 == 1)
            steps.Add(When(MenuCondition(), "quit"));
        return steps;
    }

    // The final segment: both roles play to N, with the scenario checkpoints near the end.
    private static List<PlanStep> Final(Roles r, string role, int n, int[] checkpoints)
    {
        var steps = new List<PlanStep> { When(Playing(), "join-faction", Num(r.FactionOf(role))) };
        steps.AddRange(ReturnSpeedSteps(r.MapOf(role), 3));
        foreach (var t in checkpoints)
            steps.Add(When(new PlanCondition(ConditionKind.TickEquals, t), "savehash"));
        steps.Add(Timer(n, "mark", "end"));
        steps.Add(Event("end", "quit"));
        return steps;
    }
}

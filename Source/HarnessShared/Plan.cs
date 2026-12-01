namespace Multiplayer.Harness.Shared;

public enum ConditionKind { Menu, Playing, TimerAtLeast, TimerAfter, TickEquals, Event }

public sealed record PlanCondition(ConditionKind Kind, int Number = 0, string? Name = null)
{
    public override string ToString() => Kind switch
    {
        ConditionKind.Menu => "menu",
        ConditionKind.Playing => "playing",
        ConditionKind.TimerAtLeast => $"timer >= {Number}",
        ConditionKind.TimerAfter => $"timer += {Number}",
        ConditionKind.TickEquals => $"tick == {Number}",
        ConditionKind.Event => $"event {Name}",
        _ => Kind.ToString()
    };
}

public sealed record PlanStep(PlanCondition Condition, string Verb, IReadOnlyList<string> Args, int Line = 0);

public sealed record Plan(string Role, string EventsPath, IReadOnlyList<PlanStep> Steps, string? DigestPath = null,
    int Sample = 0);

public sealed class PlanException(int line, string reason) : Exception($"line {line}: {reason}")
{
    public int Line { get; } = line;
    public string Reason { get; } = reason;
}

/// <summary>The verbs and their argument counts, the stock verbs and `stall` included (G25, G48; plan 4, Task 16).</summary>
public static class PlanVerbs
{
    public static readonly IReadOnlyDictionary<string, (int Min, int Max)> ArgCounts =
        new Dictionary<string, (int Min, int Max)>
        {
            ["mark"] = (1, 1),
            ["quit"] = (0, 0),
            ["quit-save"] = (0, 0),
            ["quit-window"] = (0, 0),
            ["speed"] = (1, 2),
            ["connect"] = (1, 1),
            ["seed"] = (6, 7),
            ["join-faction"] = (1, 1),
            ["rejoin"] = (0, 0),
            ["joinpoint"] = (0, 0),
            ["fault-trace"] = (0, 0),
            ["fault-count"] = (0, 0),
            ["stock-read"] = (2, 2),
            ["stock-open"] = (1, 1),
            ["stall"] = (1, 1),
            ["fault-state"] = (0, 1),
            ["replay"] = (3, 4),
            ["select-tile"] = (2, 2),
            ["create-faction"] = (1, 12),
            ["savehash"] = (0, 1),
            ["reload"] = (0, 0),
            ["roundtrip"] = (0, 1),
            ["host"] = (3, 3),
            ["save-replay"] = (1, 1),
            ["devmode"] = (1, 1),
            ["chat"] = (1, 32),
            ["world-view"] = (1, 1),
            ["throttle"] = (2, 2),
            ["econ-seed-a"] = (7, 7),
            ["god-mode"] = (1, 1),
            ["build"] = (4, 4),
            ["yard-build"] = (3, 5),
            ["bind-spectators"] = (0, 0),
            ["unforbid"] = (2, 2),
            ["launch-pods"] = (4, 5),
            ["caravan-goto"] = (2, 2),
            ["wait-caravan"] = (3, 3),
            ["resume-paused"] = (2, 2),
            ["wait-thing"] = (3, 3),
            ["bind-colony"] = (1, 1),
            ["expect-allowed"] = (4, 4),
            ["visit"] = (3, 3),
            ["visit-leave"] = (2, 2),
            ["link-read"] = (1, 1),
            ["double"] = (5, 5),
            ["vote"] = (2, 2),
            ["end-link"] = (2, 2),
            ["keep-link"] = (2, 2),
            ["link-again"] = (2, 2),
            ["force-normal"] = (1, 1),
            ["hostile-clear"] = (1, 1),
            ["set-relation"] = (2, 2),
            ["remove-map"] = (1, 1),
            ["found-home"] = (1, 1),
            ["visit-limit"] = (1, 1),
            ["visit-pods"] = (3, 3),
            ["probe"] = (2, 2),
            ["scenario-read"] = (0, 0),
            ["ideo-read"] = (0, 0),
            ["static-read"] = (1, 1),
            ["cctor"] = (1, 2),
            ["build-free"] = (3, 3),
            ["stockpile"] = (2, 2),
            ["deconstruct"] = (2, 2),
            ["expect-stock"] = (3, 4),
            ["leavecheck"] = (0, 0),
            ["split-open"] = (1, 1),
            ["expect-archive"] = (4, 8),
            ["expect-news"] = (4, 5),
            ["world-condition"] = (2, 2),
            ["wait-condition"] = (2, 2),
            ["devaction"] = (1, 12),
            ["expect-quest"] = (3, 5),
            ["quest-clock"] = (3, 3),
            ["expect-no-error"] = (0, 1),
            ["expect-read"] = (3, 3),
            ["wait-read"] = (4, 4),
            ["view-map"] = (1, 2),
            ["bind-thing"] = (3, 4),
            ["animal-column"] = (3, 3),
            ["fish-zone"] = (2, 2),
            ["fish-tab"] = (2, 2),
            ["save-menu"] = (1, 1),
            ["order-job"] = (3, 3),
            ["gizmo-click"] = (2, 2),
            ["dialog-option"] = (2, 2),
            ["expect-gizmo"] = (3, 3),
            ["expect-option"] = (4, 4),
            ["psychic-ritual"] = (2, 2),
            ["forge-pilot"] = (2, 2),
            ["forge-activate"] = (2, 2),
            ["queue-incident"] = (4, 4),
            ["pit-collapse"] = (1, 1),
            ["harbinger-check"] = (0, 0),
            ["bind-caravan-pawn"] = (3, 3),
            ["transfer-count"] = (2, 2),
            ["split-accept"] = (0, 0),
            ["form-open"] = (1, 1),
            ["form-instant"] = (1, 1),
            ["caravan-enter"] = (2, 2),
            ["set-has-quest"] = (2, 2),
            ["bind-trader"] = (2, 2),
            ["trade-cancel"] = (0, 0),
            ["pawn-read"] = (1, 1),
            ["bind-newborn"] = (2, 2),
            ["quest-handoff"] = (2, 2),
            ["forge-quest-handoff"] = (2, 2),
            ["forge-quest-accept"] = (1, 1),
            ["quest-generate"] = (2, 2),
            ["expect-generated"] = (1, 1),
            ["allow-violent-quests"] = (0, 0),
            ["forge-launch-pods"] = (6, 6),
            ["forge-launch-other"] = (4, 4),
            ["claim"] = (1, 1),
            ["release"] = (1, 1),
            ["take-over"] = (1, 1),
            ["forge-claim"] = (2, 2),
            ["forge-order"] = (1, 1),
            ["order-pawn"] = (1, 1),
            ["presence-read"] = (1, 1),
            ["view-recall"] = (0, 0),
            ["wait-stock"] = (4, 4),
            ["fault-count-later"] = (1, 1),
        };

    /// <summary>Verbs that may run as a tick step (`when tick == N`, G47).</summary>
    public static readonly IReadOnlyList<string> TickVerbs = new[] { "mark", "quit", "fault-trace", "fault-count", "fault-state",
        "savehash", "reload", "roundtrip", "link-read", "scenario-read", "ideo-read", "static-read", "pawn-read" };

    /// <summary>Verbs that may run only as a tick step (G47). link-read is one: both instances read at the same Timer
    /// value, so the two readings can be compared.</summary>
    public static readonly IReadOnlyList<string> TickOnlyVerbs = new[] { "savehash", "reload", "roundtrip", "link-read" };
}

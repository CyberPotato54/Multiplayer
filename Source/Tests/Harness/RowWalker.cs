using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// Walks a role's plan through the plan's own cursor rule (PlanCursor.Holds), one step per frame as the runner does, against a
/// model of the game that the test supplies: a function that answers every read, and a hook that sees every step the cursor
/// runs. A plan that can never get past a step (an Event step whose signal comes from a later step) ends the walk with
/// Finished false. The `*>name` keep, the `$name` substitution and the `wait-read` and `cancel-read` watchers follow the
/// runner's rules; every other verb only passes through the hook.
/// </summary>
public static class RowWalker
{
    public sealed record Ran(int Timer, PlanStep Step, bool Ok, string Text);

    public sealed class Walked
    {
        public List<Ran> Steps { get; } = [];
        public Dictionary<string, string> Binds { get; } = [];
        public int Cursor { get; set; }
        public int Count { get; set; }
        public bool Finished => Cursor >= Count;
        public bool Passed => Finished && Steps.All(s => s.Ok);
        public IEnumerable<Ran> Failed => Steps.Where(s => !s.Ok);
        public bool Reached(string verb) => Steps.Any(s => s.Step.Verb == verb);
    }

    /// <summary>One answer of the model: the text a read of `key subject` returns at this timer.</summary>
    public delegate string Reader(int timer, string key, string subject);

    /// <summary>Walks the plan from `start - 100` to the last timer of a step plus 200. `onStep` runs after each step the
    /// cursor ran (for a model whose state a verb changes). A `wait-read` watcher checks its read every frame after it
    /// started and binds its signal to the timer when the read holds.</summary>
    public static Walked Walk(Plan plan, int start, Reader read, Action<int, PlanStep>? onStep = null, int extra = 200,
        IEnumerable<string>? rigSignals = null, int? firstTimer = null)
    {
        var w = new Walked { Count = plan.Steps.Count };
        var raised = new HashSet<string> { "end" }; // the orchestrator raises `end` itself
        foreach (var signal in rigSignals ?? []) raised.Add(signal); // and the signals the rig raises for the row
        var watchers = new List<(string Signal, string Key, string Subject, string Expected)>();
        var last = plan.Steps.Where(s => s.Condition.Kind == ConditionKind.TimerAtLeast).Max(s => s.Condition.Number) + extra;
        // A role that joins late first runs at a timer far past its plan's absolute timers (firstTimer).
        var begin = firstTimer ?? start - 100;
        last = Math.Max(last, begin + 300);
        for (var timer = begin; timer <= last && !w.Finished; timer++)
        {
            foreach (var watcher in watchers.ToList())
                if (DlcChecks.ReadHolds(watcher.Expected, read(timer, watcher.Key, watcher.Subject)))
                {
                    w.Binds[watcher.Signal] = timer.ToString();
                    raised.Add(watcher.Signal);
                    watchers.Remove(watcher);
                }

            var step = plan.Steps[w.Cursor];
            // The menu condition is the runner's own (PlanRunner): after a quit step the game stands at the menu, which the walk
            // takes as reached at once.
            if (step.Condition.Kind != ConditionKind.Menu && !PlanCursor.Holds(step.Condition, true, timer, start, raised.Contains))
                continue;
            var ok = true;
            var text = "";
            var args = step.Args.Select(a => PlanText.Substitute(a, w.Binds)).ToList();
            if (step.Verb == "wait-read")
                watchers.Add((args[3], args[0], args[1], args[2]));
            else if (step.Verb == "cancel-read")
                watchers.RemoveAll(x => x.Signal == args[0]);
            else if (step.Verb == "bind-thing")
                w.Binds[args[0]] = "9001"; // the runner binds the id of the thing it finds; any id serves the walk
            else if (step.Verb == "bind-settle-tile")
                w.Binds[args[0]] = "777"; // the runner binds the tile it picks; any tile serves the walk
            else if (step.Verb == "precondition")
            {
                // A precondition reads like expect-read and writes no check: an unmet one is a step that is not Ok here, so a test
                // tells it from a failed check by the verb (the verdict ends the run inconclusive for it).
                var seen = read(timer, args[0], args[1]);
                ok = DlcChecks.ReadHolds(args[2], seen);
                text = DlcChecks.PreconditionText(args[3], args[0], args[1], args[2], seen);
            }
            else if (step.Verb == "expect-read")
            {
                var seen = read(timer, args[0], args[1]);
                ok = DlcChecks.ReadHolds(args[2], seen);
                text = DlcChecks.ReadText(args[0], args[1], args[2], seen);
                if (DlcChecks.ReadBindName(args[2]) is { } keep)
                    w.Binds[keep] = seen;
            }

            w.Steps.Add(new Ran(timer, step, ok, text));
            onStep?.Invoke(timer, step);
            w.Cursor++;
        }

        return w;
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Multiplayer.Harness.Shared;
using UnityEngine;
using Verse;
using Plan = Multiplayer.Harness.Shared.Plan;

namespace Multiplayer.Harness.Driver
{
    /// <summary>Runs the plan on the Unity main thread: watches, edge events, then the current step (G25, G26).</summary>
    internal sealed class PlanRunner : MonoBehaviour
    {
        private const int BeatInterval = 600;

        private Plan plan;
        private string signalsPath;
        private ErrorWatch errorWatch;
        private WindowWatch windowWatch;
        private DesyncWatch desyncWatch;
        private readonly ChatWatch chatWatch = new ChatWatch();

        private int stepIndex;
        private bool halted;
        private Verb current;
        private float pollStart;
        private float lastRunStepAt = -1f;
        private readonly HoldAccount hold = new HoldAccount();

        // Baseline of the timer += condition: the timer when the previous step finished (or at plan start) once the
        // instance is playing. -1 means it is not taken yet; the first playing frame takes it.
        private int timerBaseline = -1;

        // The rig's phaseScale (see Init) and whether this process's first playing frame was checked for a late start.
        private double phaseScale = 1.0;
        private bool lateChecked;

        private bool hadClient;
        private bool wasPlaying;
        private int nextBeat;
        private readonly StopTracker stops = new StopTracker();
        private CatchUpTracker catchUps = new CatchUpTracker();
        private float nextSecond;
        private HashSet<string> signals = new HashSet<string>();

        // The plan variables (Part C): a verb that learns an id binds it, and a step reads it as $name.
        private readonly Dictionary<string, string> binds = new Dictionary<string, string>();

        // Signals a verb raised in this process, beside the ones the orchestrator appends to signals.txt.
        private readonly HashSet<string> localSignals = new HashSet<string>();

        private TickSchedule schedule;
        private readonly List<HashJob> hashJobs = new List<HashJob>();

        public EventWriter Events { get; private set; }

        /// <summary>The digest writer, or null without a digest header (G50).</summary>
        public DigestWriter Digest { get; private set; }

        /// <summary>N while the tick steps of N run, else -1 (G47). Inside their long event TickPatch.Timer is already
        /// N + 1.</summary>
        public int TickStepTimer { get; private set; } = -1;

        /// <summary>The map of the colony create-faction made, or -1 before it is ready (G48).</summary>
        public int ColonyMapId { get; set; } = -1;

        /// <summary>The tile select-tile chose, or -1 before it ran. The game's selected tile belongs to the world and
        /// a reload or a camera update resets it, so create-faction sets it again from this value.</summary>
        public int ChosenTile { get; set; } = -1;

        /// <summary>The folder of the plan file, where the harness files of this instance live.</summary>
        public string HarnessDir { get; private set; }

        /// <summary>Stores the value under the name and writes the bind event with the name and the value.</summary>
        public void Bind(string name, string value)
        {
            if (!PlanText.IsBindName(name))
                throw new ArgumentException("'" + name + "' is not a bind name");
            if (string.IsNullOrEmpty(value) || value.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) >= 0)
                throw new ArgumentException("bind " + name + ": the value '" + value + "' is empty or holds whitespace");
            binds[name] = value;
            Events.Write("bind", ("name", name), ("value", value));
        }

        /// <summary>Raises a local signal. ConditionHolds checks it beside the signals of the file.</summary>
        public void Signal(string name)
        {
            localSignals.Add(name);
        }

        // Every $name of the arguments is replaced by its bound value; an unbound name throws and fails the step.
        private string[] SubstitutedArgs(IReadOnlyList<string> args)
        {
            var result = new string[args.Count];
            for (var i = 0; i < result.Length; i++)
                result[i] = PlanText.Substitute(args[i], binds);
            return result;
        }

        public void AddHashJob(HashJob job)
        {
            hashJobs.Add(job);
        }

        // The main thread writes the events (the writer is not thread safe): a finished job becomes its savehash
        // line here, a failed one a hookerror line.
        private void WriteFinishedHashes()
        {
            var i = 0;
            while (i < hashJobs.Count)
            {
                var job = hashJobs[i];
                if (!job.Done)
                {
                    i++;
                    continue;
                }
                hashJobs.RemoveAt(i);
                if (job.Error != null)
                    Events.Write("hookerror", (EventLine.TextKey, "savehash " + job.Tick + ": " + FirstLine(job.Error)));
                else
                    Events.Write("savehash", ("tick", job.Tick.ToString()), ("file", job.FileName),
                        ("elements", job.Elements.ToString()));
            }
        }

        // Quit waits up to 15 s for the workers, less than the rig's 20 s grace before it kills the process, so a hash
        // that was taken is on disk and in the events. A job that is still running then gets a hookerror line, because
        // Quit kills the process and its tick would otherwise have no line at all. Replay runs have no such grace and
        // share the 15 s; a hash that takes longer fails safe as a plan error.
        private void WaitForHashes()
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            foreach (var job in hashJobs)
            {
                var left = deadline - DateTime.UtcNow;
                if (left > TimeSpan.Zero)
                    job.Worker.Join(left);
            }
            WriteFinishedHashes();
            foreach (var job in hashJobs)
                Events.Write("hookerror", (EventLine.TextKey, "savehash " + job.Tick + ": not finished after 15 s"));
        }

        /// <summary>phaseScale is the rig's harness.toml value (-mpphasescale, 1 without it): every verb's LimitSeconds is
        /// multiplied by it. restarted is true for a process that the rig started again after a quit: it is not judged for
        /// a late start, because its plan's timers are written for the run's first start.</summary>
        public void Init(Plan plan, string planPath, EventWriter events, double phaseScale = 1.0, bool restarted = false)
        {
            this.plan = plan;
            Events = events;
            this.phaseScale = phaseScale;
            lateChecked = restarted;
            Log.Message("[harness] phasescale=" + phaseScale.ToString("0.###", CultureInfo.InvariantCulture));
            if (phaseScale != 1.0)
                Events.Write("phasescale", ("value", phaseScale.ToString("0.###", CultureInfo.InvariantCulture)));
            HarnessDir = Path.GetDirectoryName(Path.GetFullPath(planPath)) ?? "";
            signalsPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(planPath)) ?? "", "signals.txt");
            errorWatch = ErrorWatch.Instance ?? ErrorWatch.Install(GenFilePaths.SaveDataFolderPath);
            windowWatch = new WindowWatch();
            desyncWatch = new DesyncWatch(DateTime.UtcNow);

            schedule = new TickSchedule(plan.Steps);
            if (plan.DigestPath != null)
                Digest = new DigestWriter(plan.DigestPath, plan.Sample);
            SkipTickSteps();
        }

        /// <summary>The plan has a digest header or a tick step, so the tick hook is needed (rule 6).</summary>
        public bool WantsTickHook => Digest != null || schedule.Any;

        // Tick steps leave the sequential cursor (G47): the cursor walks past them.
        private void SkipTickSteps()
        {
            while (stepIndex < plan.Steps.Count && plan.Steps[stepIndex].Condition.Kind == ConditionKind.TickEquals)
                stepIndex++;
        }

        /// <summary>Called by the tick hook after the digest line of that timer (G47).</summary>
        internal void OnTick(int timer)
        {
            if (halted)
                return;
            var call = schedule.OnTick(timer);
            foreach (var skipped in call.Skipped)
                Events.Write("skip", ("n", skipped.Index.ToString()), ("verb", skipped.Step.Verb),
                    ("tick", skipped.Step.Condition.Number.ToString()), ("timer", timer.ToString()));
            if (call.Due.Count == 0)
                return;
            // SeedLongEvents would draw from the simulation's random state while the game ticks.
            if (Mp.TickingOrExecuting())
                throw new InvalidOperationException("the tick hook ran while the game ticked");
            var due = call.Due;
            LongEventHandler.QueueLongEvent(() => RunTickSteps(timer, due), null, false, null);
        }

        private void RunTickSteps(int timer, IReadOnlyList<TickStep> due)
        {
            TickStepTimer = timer;
            try
            {
                foreach (var tickStep in due)
                {
                    if (halted)
                        break;
                    var step = tickStep.Step;
                    try
                    {
                        if (!VerbTable.Factories.TryGetValue(step.Verb, out var factory))
                            throw new InvalidOperationException("unknown verb " + step.Verb);
                        var verb = factory(this);
                        verb.Begin(SubstitutedArgs(step.Args));
                        if (!verb.Poll())
                            throw new InvalidOperationException("a tick step must finish in its tick");
                        Events.Write("step", ("n", tickStep.Index.ToString()), ("verb", step.Verb), ("ok", "true"));
                    }
                    catch (Exception e)
                    {
                        var text = FirstLine(e);
                        Events.Write("step", ("n", tickStep.Index.ToString()), ("verb", step.Verb), ("ok", "false"),
                            (EventLine.TextKey, text));
                        Events.Flush();
                        Log.Message("[harness] step " + tickStep.Index + " " + step.Verb + " failed: " + text + "\n" + e);
                        halted = true;
                    }
                }
            }
            finally
            {
                TickStepTimer = -1;
            }
        }

        /// <summary>errors, done, flush, then the process kills itself.</summary>
        public void Quit()
        {
            // The stop closes first, so the hash wait is not counted as a stop the game never had.
            WriteStop(stops.Close(Time.realtimeSinceStartupAsDouble));
            Digest?.Flush();
            WaitForHashes();
            errorWatch.Drain(Events);
            Events.Write("errors", errorWatch.Summary());
            Events.Write("done");
            Events.Flush();
            Process.GetCurrentProcess().Kill();
        }

        public static bool AtMenu() =>
            Current.ProgramState == ProgramState.Entry && Find.UIRoot != null && !LongEventHandler.AnyEventNowOrWaiting;

        private void OnDestroy()
        {
            Events?.Flush();
            Digest?.Flush();
        }

        private void Update()
        {
            if (plan == null)
                return;
            var now = Time.realtimeSinceStartup;

            errorWatch.Drain(Events);
            WriteFinishedHashes();
            EdgeEvents();
            desyncWatch.Update(Events, now);
            chatWatch.Update(Events);
            LeaveEvents.OnFrame(this);

            if (now >= nextSecond)
            {
                nextSecond = now + 1f;
                if (!wasPlaying)
                    windowWatch.Update(Events, now);
                if (!halted && stepIndex < plan.Steps.Count &&
                    plan.Steps[stepIndex].Condition.Kind == ConditionKind.Event)
                    ReadSignals();
                Events.Flush();
                Digest?.Flush();
            }

            if (halted || stepIndex >= plan.Steps.Count)
                return;
            RunStep(now);
        }

        private void EdgeEvents()
        {
            var hasClient = Mp.HasClient();
            if (hasClient && !hadClient)
                Events.Write("connecting");
            hadClient = hasClient;

            var playing = Mp.Playing();
            if (playing && !wasPlaying)
            {
                var timer = Mp.Timer();
                Events.Write("playing", ("timer", timer.ToString()));
                nextBeat = (timer / BeatInterval + 1) * BeatInterval;
                if (!lateChecked)
                {
                    // Rig B: the joining role can play thousands of timers after its plan's first timed step. Those
                    // steps then run at once, in a burst after the other role's actions. The verdict ends the run
                    // inconclusive late-start.
                    lateChecked = true;
                    if (LateStartGuard.Check(plan.Steps, timer) is { } late)
                        Events.Write(LateStartGuard.EventName, ("n", late.Step.ToString()), ("due", late.Due.ToString()),
                            ("timer", late.Timer.ToString()), ("slack", LateStartGuard.Slack.ToString()));
                }
            }
            if (!playing && wasPlaying)
            {
                // Playing fell: the auto catch-up's simulation or a leave. The open stand ends here and the next
                // playing frame starts a new one.
                WriteStop(stops.Close(Time.realtimeSinceStartupAsDouble));
                stops.Reset();
            }
            wasPlaying = playing;

            var real = Time.realtimeSinceStartupAsDouble;
            if (playing)
                WriteStop(stops.Observe(real, Mp.Timer(), Mp.InLongEvent()));
            // Frames in a long event are left out: during a join's async load the timer still reads 0 against the
            // server's tickUntil. The catch-up simulation runs only with no long event current. A leave drops the open
            // catch-up.
            if (!Mp.ClientPlaying())
                catchUps = new CatchUpTracker();
            else if (!Mp.InLongEvent())
            {
                var record = catchUps.Observe(real, Mp.Timer(), Mp.TickUntil() - Mp.Timer());
                if (record != null)
                    Events.Write("catchup", ("maxbehind", record.MaxBehind.ToString()),
                        ("seconds", record.Seconds.ToString("F2", CultureInfo.InvariantCulture)),
                        ("timer", record.Timer.ToString()));
            }

            if (playing && Mp.Timer() >= nextBeat)
            {
                var timer = Mp.Timer();
                Events.Write("beat", ("timer", timer.ToString()), ("behind", (Mp.TickUntil() - timer).ToString()),
                    ("valid", Mp.LastValidTick().ToString()));
                Events.Write(MapsLine.EventName, MapsLine.Fields(timer, Mp.MapReadings()));
                nextBeat = (timer / BeatInterval + 1) * BeatInterval;
            }
        }

        private void WriteStop(StopRecord record)
        {
            if (record == null)
                return;
            Events.Write("stop", ("timer", record.Timer.ToString()),
                ("seconds", record.Seconds.ToString("F2", CultureInfo.InvariantCulture)),
                ("longevent", record.LongEvent ? "1" : "0"));
        }

        private void ReadSignals()
        {
            try
            {
                if (!File.Exists(signalsPath))
                    return;
                var found = new HashSet<string>();
                using (var stream = new FileStream(signalsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        line = line.Trim();
                        if (line.Length > 0)
                            found.Add(line);
                    }
                }
                signals = found;
            }
            catch (IOException)
            {
                // The orchestrator is appending. The next second reads it again.
            }
        }

        private void RunStep(float now)
        {
            var step = plan.Steps[stepIndex];
            var delta = lastRunStepAt < 0 ? 0f : now - lastRunStepAt;
            lastRunStepAt = now;
            // A step does not begin, and a begun verb is not polled, while the client cannot act (a join point's or an
            // autosave's long event, a reload): the mod's synced writes would run on this PC only (CanActRule).
            var canAct = Mp.CanAct();

            if (current == null)
            {
                var gated = CanActRule.GatesBegin(step.Verb);
                if (!ConditionHolds(step.Condition, gated ? canAct : true))
                {
                    // A step that is due but held for the client: its wait is bounded, and a step that is not due waits free.
                    var due = gated && !canAct && ConditionHolds(step.Condition, true);
                    if (hold.NoteBegin(gated, canAct, due, delta, phaseScale))
                        FailHeld(step);
                    return;
                }
                if (!VerbTable.Factories.TryGetValue(step.Verb, out var factory))
                {
                    FailStep(step, "unknown verb " + step.Verb);
                    return;
                }
                try
                {
                    var verb = factory(this);
                    current = verb;
                    pollStart = now;
                    LeaveEvents.BeforeVerb(this, step.Verb);
                    verb.Begin(SubstitutedArgs(step.Args));
                }
                catch (Exception e)
                {
                    FailStep(step, FirstLine(e), e);
                    return;
                }
            }
            else
            {
                // The wait for a long event does not count against the verb's limit; it has its own bound.
                var held = hold.NotePoll(CanActRule.GatesPoll(step.Verb), canAct, delta, phaseScale, pollStart);
                if (held.Held)
                {
                    pollStart = held.PollStart;
                    if (held.Expired)
                        FailHeld(step);
                    return;
                }
            }

            try
            {
                if (current.Poll())
                {
                    Events.Write("step", ("n", (stepIndex + 1).ToString()), ("verb", step.Verb), ("ok", "true"));
                    FinishStep();
                }
                else
                {
                    var limit = PhaseScale.Limit(current.LimitSeconds, phaseScale);
                    if (now - pollStart > limit)
                        FailStep(step, "timeout after " + limit.ToString(CultureInfo.InvariantCulture) + " s");
                }
            }
            catch (Exception e)
            {
                FailStep(step, FirstLine(e), e);
            }
        }

        private void FailHeld(PlanStep step) =>
            FailStep(step, "waited " + hold.Waited.ToString("0", CultureInfo.InvariantCulture) +
                           " s for the client to be able to act (a long event or a reload stayed current)");

        private void FinishStep()
        {
            current = null;
            hold.Reset();
            stepIndex++;
            SkipTickSteps();
            timerBaseline = Mp.Playing() ? Mp.Timer() : -1;
        }

        // The events line keeps the exception's first line; Player.log gets the whole exception with its stack, so a
        // step that throws inside the game names the line (R1Q: an expect-gizmo NRE in batch left no stack). A
        // Log.Message is no error, so the error counts do not change.
        private void FailStep(PlanStep step, string text, Exception cause = null)
        {
            Events.Write("step", ("n", (stepIndex + 1).ToString()), ("verb", step.Verb), ("ok", "false"),
                (EventLine.TextKey, text));
            Events.Flush();
            Log.Message("[harness] step " + (stepIndex + 1) + " " + step.Verb + " failed: " + text +
                        (cause == null ? "" : "\n" + cause));
            current = null;
            halted = true;
        }

        private bool ConditionHolds(PlanCondition condition, bool canAct = true)
        {
            if (condition.Kind == ConditionKind.Menu)
                return AtMenu();
            if (condition.Kind == ConditionKind.TimerAfter && Mp.Playing() && timerBaseline < 0)
                timerBaseline = Mp.Timer();
            var playing = Mp.Playing();
            return PlanCursor.Holds(condition, playing, playing ? Mp.Timer() : 0, timerBaseline,
                name => signals.Contains(name) || localSignals.Contains(name), canAct);
        }

        internal static string FirstLine(Exception e)
        {
            var text = e.Message ?? e.GetType().Name;
            var end = text.IndexOfAny(new[] { '\r', '\n' });
            return end < 0 ? text : text.Substring(0, end);
        }
    }
}

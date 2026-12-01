using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. Neither verb sends a command, draws a random number
    // or adds a Harmony patch. The control below is compiled in only when the driver is built with
    // /p:HarnessControl=presence-advance (see HarnessDriver.csproj). The other control, recall-direct, lives in the
    // client's restore (ViewRecallClient) and is built the same way.

    /// <summary>presence-read everyNFrames: reads the Who is on facts and the colony snapshots every n-th frame and writes a
    /// presence event at each multiple of 600 timer ticks.</summary>
    internal sealed class PresenceReadVerb : Verb
    {
        private readonly PlanRunner runner;

        public PresenceReadVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("presence-read needs a playing client, state is " + Mp.ClientState());
            var every = VerbArgs.Int("frames", args[0]);
            if (every < 1)
                throw new ArgumentException("frames '" + args[0] + "' is below 1");
            runner.gameObject.AddComponent<PresenceSampler>().Init(runner, every);
        }
    }

    /// <summary>view-recall: reports every restore of the remembered view as a view event.</summary>
    internal sealed class ViewRecallVerb : Verb
    {
        private readonly PlanRunner runner;

        public ViewRecallVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            runner.gameObject.AddComponent<ViewRecallWatcher>().Init(runner);
        }
    }

    internal sealed class PresenceSampler : MonoBehaviour
    {
        private const int ReportInterval = 600;

        private PlanRunner runner;
        private int everyNFrames;
        private int frame;
        private int refreshes;
        private int skipped;
        private int colonies;
        private int rows;
        private int nextReport = -1;
#if HARNESS_CONTROL_PRESENCE_ADVANCE
        private bool advanced;
#endif

        public void Init(PlanRunner runner, int everyNFrames)
        {
            this.runner = runner;
            this.everyNFrames = everyNFrames;
        }

        private void Update()
        {
            if (runner == null || !Mp.Playing())
                return;
            frame++;
            if (frame % everyNFrames == 0)
            {
                var read = Mp.ReadPresence();
                if (read.Rows < 0)
                    skipped++;
                else
                {
                    refreshes++;
                    rows = read.Rows;
                    colonies = read.Colonies;
                }

                Mp.ReadSnapshots();
            }

            var timer = Mp.Timer();
#if HARNESS_CONTROL_PRESENCE_ADVANCE
            // The control: once, after the join, B adds one tick to a map from outside the game's tick. B's digest must
            // then differ from A's at the first compared window.
            if (!advanced && timer >= 900)
            {
                advanced = true;
                Mp.AdvanceOneMapTick();
            }
#endif
            if (nextReport < 0)
                nextReport = (timer / ReportInterval + 1) * ReportInterval;
            if (timer < nextReport)
                return;
            nextReport = (timer / ReportInterval + 1) * ReportInterval;
            runner.Events.Write("presence", ("refreshes", Num(refreshes)), ("skipped", Num(skipped)),
                ("failed", Num(Mp.PresenceFailures())), ("colonies", Num(colonies)), ("rows", Num(rows)));
        }

        private static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);
    }

    internal sealed class ViewRecallWatcher : MonoBehaviour
    {
        private PlanRunner runner;
        private int seen;

        public void Init(PlanRunner runner)
        {
            this.runner = runner;
        }

        private void Update()
        {
            if (runner == null)
                return;
            var recall = Mp.LastRecall();
            if (recall.Count == seen)
                return;
            seen = recall.Count;
            runner.Events.Write("view", ("restored", recall.Restored),
                ("mapId", recall.MapId.ToString(CultureInfo.InvariantCulture)), ("reason", recall.Reason));
        }
    }
}

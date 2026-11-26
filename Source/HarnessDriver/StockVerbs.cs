using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The stock view is held as object, and neither
    // class calls Verse.Rand or RimWorld.UniqueIDsManager, sends a command or adds a Harmony patch.

    /// <summary>stock-read faction every: adds a StockReader to the runner's object and finishes at once.</summary>
    internal sealed class StockReadVerb : Verb
    {
        private readonly PlanRunner runner;

        public StockReadVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("stock-read needs a playing client, state is " + Mp.ClientState());
            var factionId = VerbArgs.Int("faction id", args[0]);
            var every = VerbArgs.Int("frames", args[1]);
            if (every < 1)
                throw new ArgumentException("frames '" + args[1] + "' is below 1");
            runner.gameObject.AddComponent<StockReader>().Init(runner, factionId, every);
        }
    }

    /// <summary>stock-open faction: in a windowed instance adds a StockWindowKeeper and finishes at once. A batch
    /// instance has no window to look at, so it finishes and adds nothing.</summary>
    internal sealed class StockOpenVerb : Verb
    {
        private readonly PlanRunner runner;

        public StockOpenVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            var factionId = VerbArgs.Int("faction id", args[0]);
            if (Application.isBatchMode)
                return;
            if (!Mp.Playing())
                throw new InvalidOperationException("stock-open needs a playing client, state is " + Mp.ClientState());
            runner.gameObject.AddComponent<StockWindowKeeper>().Init(runner, factionId);
        }
    }

    /// <summary>Refreshes one colony's stock view every n-th frame while playing and reports it at each multiple of
    /// 600 timer ticks.</summary>
    internal sealed class StockReader : MonoBehaviour
    {
        private const int ReportInterval = 600;

        private PlanRunner runner;
        private int factionId;
        private int everyNFrames;
        private object view;
        private int frame;
        private int nextReport = -1;

        public void Init(PlanRunner runner, int factionId, int everyNFrames)
        {
            this.runner = runner;
            this.factionId = factionId;
            this.everyNFrames = everyNFrames;
            view = Mp.NewStockView(factionId);
        }

        private void Update()
        {
            if (runner == null || !Mp.Playing())
                return;
            frame++;
            if (frame % everyNFrames == 0)
                Mp.RefreshStock(view);

            var timer = Mp.Timer();
            if (nextReport < 0)
                nextReport = (timer / ReportInterval + 1) * ReportInterval;
            if (timer < nextReport)
                return;
            nextReport = (timer / ReportInterval + 1) * ReportInterval;
            var c = Mp.StockCounts(view);
            runner.Events.Write("stock", ("faction", Num(factionId)), ("refreshes", Num(c.Refreshes)),
                ("skipped", Num(c.Skipped)), ("guard", Num(c.GuardHits)), ("failed", Num(c.Failures)),
                ("settlements", Num(c.Settlements)), ("groups", Num(c.Groups)), ("readout", Num(c.Readout)),
                ("beacons", Num(c.Beacons)), ("unpowered", Num(c.Unpowered)));
        }

        private static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Opens the stock window once a second while playing when it is not open, which is what a player does
    /// after a join point reload dropped it, and reports at each multiple of 600 timer ticks.</summary>
    internal sealed class StockWindowKeeper : MonoBehaviour
    {
        private const int ReportInterval = 600;

        private PlanRunner runner;
        private int factionId;
        private int opens;
        private float nextCheck;
        private int nextReport = -1;

        public void Init(PlanRunner runner, int factionId)
        {
            this.runner = runner;
            this.factionId = factionId;
        }

        private void Update()
        {
            if (runner == null || !Mp.Playing())
                return;
            var now = Time.realtimeSinceStartup;
            if (now >= nextCheck)
            {
                nextCheck = now + 1f;
                if (!Mp.StockWindowOpen(factionId))
                {
                    Mp.OpenStockWindow(factionId);
                    opens++;
                }
            }

            var timer = Mp.Timer();
            if (nextReport < 0)
                nextReport = (timer / ReportInterval + 1) * ReportInterval;
            if (timer < nextReport)
                return;
            nextReport = (timer / ReportInterval + 1) * ReportInterval;
            runner.Events.Write("stockwindow", ("faction", factionId.ToString(CultureInfo.InvariantCulture)),
                ("opens", opens.ToString(CultureInfo.InvariantCulture)),
                ("open", Mp.StockWindowOpen(factionId) ? "true" : "false"));
        }
    }
}

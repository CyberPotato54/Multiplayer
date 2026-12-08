using System;
using System.IO;
using Multiplayer.Harness.Shared;
using UnityEngine;
using Verse;
using Plan = Multiplayer.Harness.Shared.Plan;

namespace Multiplayer.Harness.Driver
{
    /// <summary>Rule 1: nothing happens without -mpharness=&lt;plan&gt;.</summary>
    [StaticConstructorOnStartup]
    internal static class HarnessBoot
    {
        static HarnessBoot()
        {
            try
            {
                if (!GenCommandLine.TryGetCommandLineArg("mpharness", out var planPath) || string.IsNullOrEmpty(planPath))
                    return;

                Plan plan;
                try
                {
                    plan = PlanParser.Parse(File.ReadAllText(planPath));
                }
                catch (PlanException e)
                {
                    var fallback = new EventWriter(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(planPath)) ?? "", "events.log"));
                    fallback.Write("planerror", ("line", e.Line.ToString()), (EventLine.TextKey, e.Reason));
                    fallback.Flush();
                    Log.Message("[harness] planerror line=" + e.Line + " " + e.Reason);
                    return;
                }

                // The events file of a process the rig started again after a quit already holds the first start's lines.
                var restarted = File.Exists(plan.EventsPath) && new FileInfo(plan.EventsPath).Length > 0;
                var phaseScale = GenCommandLine.TryGetCommandLineArg(PhaseScale.Arg, out var scaleText)
                    ? PhaseScale.Parse(scaleText)
                    : 1.0;
                var events = new EventWriter(plan.EventsPath);
                var watch = ErrorWatch.Install(GenFilePaths.SaveDataFolderPath);
                watch.LoadKnownPatterns(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(planPath)) ?? "",
                    KnownErrorLines.FileName));
                var mode = Application.isBatchMode ? "batch" : "windowed";
                events.Write("boot", ("version", Mp.Version()), ("mode", mode));
                events.Flush();
                Log.Message("[harness] boot version=" + Mp.Version() + " mode=" + mode);

                if (Application.isBatchMode)
                    BatchPatch.Apply();

                if (GenCommandLine.TryGetCommandLineArg(CultureOverride.Arg, out var cultureName) && !string.IsNullOrEmpty(cultureName))
                    CultureOverride.Apply(cultureName, events);

                var go = new GameObject("MultiplayerHarness");
                UnityEngine.Object.DontDestroyOnLoad(go);
                var runner = go.AddComponent<PlanRunner>();
                runner.Init(plan, planPath, events, phaseScale, restarted);
                if (runner.WantsTickHook)
                    TickHook.Install(runner);
                if (QuestGenRecorder.Wanted(plan))
                    QuestGenRecorder.Install(events);
                if (PocketClockRecorder.Wanted(plan))
                    PocketClockRecorder.Install(events);
            }
            catch (Exception e)
            {
                Log.Error("[harness] boot failed: " + e);
            }
        }
    }
}

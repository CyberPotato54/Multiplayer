using System;
using System.Collections.Generic;
using HarmonyLib;
using Multiplayer.Harness.Shared;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace Multiplayer.Harness.Driver
{
    /// <summary>The recorder of the quest generation context (v0.1.3 quests for the owning colony, task C4, the part that
    /// observation row R-QCTX1 needs). A postfix on QuestGen.Generate notes, per quest, the faction that was in force, and in
    /// which kind of tick it was made; a prefix and a finalizer on Storyteller.StorytellerTick tell the postfix whether the
    /// generation came from a storyteller turn. It reads state, writes only the driver's own tables and one `quest-gen`
    /// event per tick generation, draws no random number and sends nothing. It is installed only when the plan reads one of
    /// the keys below (HarnessBoot), so no other row runs it, and nothing of it is in the shipped mod. The postfixes hold no
    /// mod type: the reads are in Mp (QuestContextReads.cs).</summary>
    internal static class QuestGenRecorder
    {
        /// <summary>The read keys the recorder serves.</summary>
        public static readonly string[] Keys =
        {
            "quest-gen-faction", "quest-gen-mode", "quest-gen-spectator", "quest-gen-story", "quest-gen-story-spectator",
        };

        private static int storyDepth;
        private static EventWriter events;

        /// <summary>True when a step of the plan reads a key of the recorder.</summary>
        public static bool Wanted(Multiplayer.Harness.Shared.Plan plan)
        {
            foreach (var step in plan.Steps)
                if ((step.Verb == "expect-read" || step.Verb == "wait-read" || step.Verb == "precondition") &&
                    step.Args.Count > 0 && Array.IndexOf(Keys, step.Args[0]) >= 0)
                    return true;
            return false;
        }

        public static void Install(EventWriter writer)
        {
            events = writer;
            try
            {
                var harmony = new Harmony("rwmt.multiplayer.harness.questgen");
                harmony.Patch(AccessTools.Method(typeof(QuestGen), nameof(QuestGen.Generate),
                        new[] { typeof(QuestScriptDef), typeof(Slate) }),
                    postfix: new HarmonyMethod(typeof(QuestGenRecorder), nameof(GeneratePostfix)));
                // First, so the depth is raised even when another prefix skips the original; the finalizer always runs.
                harmony.Patch(AccessTools.Method(typeof(Storyteller), nameof(Storyteller.StorytellerTick)),
                    prefix: new HarmonyMethod(typeof(QuestGenRecorder), nameof(StoryPrefix)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(QuestGenRecorder), nameof(StoryFinalizer)));
            }
            catch (Exception e)
            {
                events.Write("hookerror", (EventLine.TextKey, "quest-gen recorder install: " + PlanRunner.FirstLine(e)));
                events.Flush();
            }
        }

        private static void StoryPrefix() => storyDepth++;

        private static void StoryFinalizer()
        {
            if (storyDepth > 0)
                storyDepth--;
        }

        private static void GeneratePostfix(Quest __result)
        {
            try
            {
                var line = Mp.RecordQuestGen(__result, storyDepth > 0);
                if (line != null)
                    events.Write("quest-gen", line);
            }
            catch (Exception e)
            {
                events.Write("hookerror", (EventLine.TextKey, "quest-gen recorder: " + PlanRunner.FirstLine(e)));
            }
        }
    }

    /// <summary>quest-subquest parentRoot childRoot [send]: reproduces route E of the quest owner plan at the generation entry. In the command
    /// (the debug action `harnessspectatorsubquest`, which every PC runs) the spectator is pushed as the faction in force, the parent's scope
    /// is opened the way the part patches open it (QuestGenContext.EnterParent, found by name, so a build without it simply leaves the
    /// context as it is) and the first child quest is generated with QuestUtility.GenerateQuestAndMakeAvailable and a `points` slate. It does
    /// not run the part patches themselves (QuestPart_SubquestGenerator, QuestPart_AddQuest): their wiring tests cover those. The action
    /// reads its two roots from the PC that runs it, so every PC runs the step first without `send` (it stores the roots and sends nothing)
    /// and the PC that sends adds `send`, which needs an open quest of the parent root that this PC's colony owns (otherwise a leg
    /// `precondition` `parent-owned`, ok false, and nothing is sent: the run ends `inconclusive`). Harness only: it needs the server's debug
    /// mode.</summary>
    internal sealed class QuestSubquestVerb : Verb
    {
        private readonly PlanRunner runner;
        private readonly DevActionVerb inner;
        private bool sending;

        public QuestSubquestVerb(PlanRunner runner)
        {
            this.runner = runner;
            inner = new DevActionVerb(runner);
        }

        public override float LimitSeconds => inner.LimitSeconds;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("quest-subquest needs a playing client, state is " + Mp.ClientState());
            if (!Mp.DebugModeOn())
                throw new InvalidOperationException("quest-subquest needs the server's debug mode");
            if (args.Count == 3 && args[2] != "send")
                throw new ArgumentException("quest-subquest: the third argument must be send, got '" + args[2] + "'");
            Mp.StoreSubquestRoots(args[0], args[1]);
            var send = args.Count == 3;
            runner.Events.Write("quest-subquest", ("parent", args[0]), ("child", args[1]), ("send", send ? "true" : "false"));
            if (!send)
                return;
            if (!Mp.OwnsOpenQuest(args[0]))
            {
                Checks.WritePrecondition(runner, "parent-owned", false, DlcChecks.LegScope,
                    "parent-owned: no open quest of " + args[0] + " that this colony owns: nothing was sent");
                return;
            }

            sending = true;
            inner.Begin(new List<string> { Mp.SpectatorSubquestLabel });
        }

        public override bool Poll() => !sending || inner.Poll();
    }
}

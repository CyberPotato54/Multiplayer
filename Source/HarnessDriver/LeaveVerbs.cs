using System;
using System.Collections.Generic;
using System.Globalization;
using Multiplayer.Harness.Shared;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Multiplayer.Harness.Driver
{
    /// <summary>leavecheck: writes the leave list the client would show now (item 4 part 2) as a leavecheck event with
    /// via=verb. It finishes at once.</summary>
    internal sealed class LeaveCheckVerb : Verb
    {
        private readonly PlanRunner runner;

        public LeaveCheckVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.ClientPlaying())
                throw new InvalidOperationException("leavecheck needs a playing client, state is " + Mp.ClientState());
            LeaveEvents.Write(runner, "verb");
        }
    }

    /// <summary>split-open caravanId: opens the game's split dialog for the caravan, as its gizmo does. The mod turns
    /// the dialog into its synced caravan splitting session. It finishes once the world holds a splitting session.</summary>
    internal sealed class SplitOpenVerb : Verb
    {
        public override float LimitSeconds => 30f;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("split-open needs a playing client, state is " + Mp.ClientState());
            var caravan = PodArgs.FindCaravan(VerbArgs.Int("caravan id", args[0]));
            Find.WindowStack.Add(new Dialog_SplitCaravan(caravan));
        }

        public override bool Poll() => Mp.SplitSessionOpen();
    }

    /// <summary>
    /// The leave list in plan runs. Before a quit-save or quit-window step the runner writes the list the client
    /// would show (via=the verb). A batch instance presses the list's Leave anyway as soon as it shows, after a
    /// leave-anyway event, so a plan never waits on the window; a windowed instance leaves the list to a person unless the step is `quit-save anyway`.
    /// </summary>
    internal static class LeaveEvents
    {
        /// <summary>Set by `quit-save anyway`: a windowed instance presses Leave anyway as a batch instance does.</summary>
        public static bool PressWhenWindowed;

        public static void Write(PlanRunner runner, string via)
        {
            runner.Events.Write(LeaveCheckLine.EventName, LeaveCheckLine.Fields(via, Mp.LeaveItems()));
            runner.Events.Flush();
        }

        public static void BeforeVerb(PlanRunner runner, string verb)
        {
            if ((verb == "quit-save" || verb == "quit-window") && Mp.ClientPlaying())
                Write(runner, verb);
        }

        public static void OnFrame(PlanRunner runner)
        {
            if (!(Application.isBatchMode || PressWhenWindowed) || !Mp.LeaveListOpen())
                return;
            runner.Events.Write(LeaveCheckLine.PressName,
                ("count", Mp.LeaveItems().Count.ToString(CultureInfo.InvariantCulture)));
            runner.Events.Flush();
            Mp.LeaveAnyway();
        }
    }
}

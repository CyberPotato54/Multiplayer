using System;
using System.Collections.Generic;
using System.Globalization;
using Multiplayer.Harness.Shared;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The read keys of the growth vat row (R-BIO-VAT) are pure reads; the one
    // send is Building_Enterable.SelectPawn, the synced call the vat's Load option makes.
    internal static partial class Mp
    {
        private static int? VatOccupant(Building_GrowthVat vat)
        {
            foreach (var thing in vat.innerContainer)
                if (thing is Pawn pawn)
                    return pawn.thingIDNumber;
            return null;
        }

        public static string VatStateText(int vatId)
        {
            var vat = DlcReads.FindAnyThing(vatId) as Building_GrowthVat;
            return vat == null ? VatRows.StateText(false, false, null) : VatRows.StateText(true, vat.PowerOn, VatOccupant(vat));
        }

        public static string VatOccupiedText(int vatId)
        {
            var vat = DlcReads.FindAnyThing(vatId) as Building_GrowthVat;
            return vat == null ? VatRows.OccupiedText(false, null) : VatRows.OccupiedText(true, VatOccupant(vat));
        }

        /// <summary>Makes the pawn the vat's selected pawn and orders it to enter (SelectPawn, synced), when the vat accepts it; else sends
        /// nothing and returns the reason.</summary>
        public static string VatEnter(int pawnId, int vatId)
        {
            var vat = DlcReads.FindAnyThing(vatId) as Building_GrowthVat;
            if (vat == null || !vat.Spawned)
                return VatRows.NoVat;
            var pawn = DlcReads.FindAnyThing(pawnId) as Pawn;
            if (pawn == null || !pawn.Spawned)
                return VatRows.NoPawn;
            var report = vat.CanAcceptPawn(pawn);
            if (!report.Accepted)
                return VatRows.CannotEnter(report.Reason);
            vat.SelectPawn(pawn);
            return VatRows.Ok;
        }
    }

    /// <summary>vat-enter pawnId vatId: the vat's Load option for the pawn (Building_Enterable.SelectPawn, a synced method: the pawn walks to the vat
    /// and enters), when the vat accepts it (it is powered, empty, the pawn a colonist under 18). With no vat, no pawn or a refusal it sends nothing
    /// and writes a `precondition` event (name `vat-enter-possible`, scope leg, ok false) with the reason: the leg did not come about, so the run
    /// ends `inconclusive` when no check failed. Writes `vat-enter` (`pawn`, `vat`) when sent.</summary>
    internal sealed class VatEnterVerb : Verb
    {
        private readonly PlanRunner runner;

        public VatEnterVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("vat-enter needs a playing client, state is " + Mp.ClientState());
            if (VatRows.CheckEnter(args) is { } refusal)
                throw new ArgumentException(refusal);
            var verdict = Mp.VatEnter(VerbArgs.Int("pawn id", args[0]), VerbArgs.Int("vat id", args[1]));
            if (verdict != VatRows.Ok)
            {
                Checks.WritePrecondition(runner, "vat-enter-possible", false, DlcChecks.LegScope,
                    "vat-enter-possible: " + verdict + ": nothing was sent");
                return;
            }

            runner.Events.Write("vat-enter", ("pawn", args[0]), ("vat", args[1]));
        }
    }

    /// <summary>gizmo-click-soft thingId labelWord: gizmo-click for a command that may not be offered. With the command present and enabled it is
    /// the same click; with none, or a disabled one, it clicks nothing and writes a `precondition` event (name `gizmo-present`, scope leg, ok
    /// false) with the reason, so the run ends `inconclusive` when no check failed instead of `error` for a step that threw.</summary>
    internal sealed class GizmoClickSoftVerb : Verb
    {
        private readonly PlanRunner runner;

        public GizmoClickSoftVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("gizmo-click-soft", args);
            var thing = Drive.SpawnedThing("gizmo-click-soft", args[0]);
            var commands = Drive.Commands(thing);
            var at = Drive.FindCommand("gizmo-click-soft", thing, commands, args[1], out var refusal);
            if (at < 0 || commands[at].Disabled)
            {
                Checks.WritePrecondition(runner, "gizmo-present", false, DlcChecks.LegScope,
                    "gizmo-present: " + (at < 0 ? refusal : commands[at].LabelCap + " is disabled: " + commands[at].disabledReason) +
                    ": nothing was clicked");
                return;
            }

            var command = commands[at];
            command.ProcessInput(Event.current ?? new Event());
            runner.Events.Write("gizmoclick", ("thing", args[0]), (EventLine.TextKey, command.LabelCap ?? ""));
        }
    }
}

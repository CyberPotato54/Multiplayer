using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Multiplayer.Harness.Shared;
using Multiplayer.Client;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Exchange;
using RimWorld;
using Verse;
using Verse.AI;
using MP = Multiplayer.Client.Multiplayer;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. These verbs call the synced claim methods the Mine
    // button calls, and the synced order entry point the float menu calls.

    /// <summary>claim pawnId, release pawnId, take-over pawnId: the synced PawnClaims method of that name with this PC's
    /// player name, as the Mine and Take over buttons call it (without their chat line).</summary>
    internal sealed class ClaimVerb : Verb
    {
        private readonly string what;

        public ClaimVerb(string what)
        {
            this.what = what;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException(what + " needs a playing client, state is " + Mp.ClientState());
            Mp.ClaimCommand(what, VerbArgs.Int("pawn id", args[0]), null);
        }
    }

    /// <summary>forge-claim pawnId name: sends the claim command for a pawn with a name of the plan's choosing, past the
    /// interface (a colony mate's or another colony's pawn). The command checks the sender's faction against the pawn's.</summary>
    internal sealed class ForgeClaimVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("forge-claim needs a playing client, state is " + Mp.ClientState());
            Mp.ClaimCommand("claim", VerbArgs.Int("pawn id", args[0]), args[1]);
        }
    }

    /// <summary>order-pawn pawnId and forge-order pawnId: a Goto order for the pawn through the synced
    /// Pawn_JobTracker.TryTakeOrderedJob, as the float menu sends it. order-pawn goes through the interface guard of a claimed
    /// pawn (the call is stopped before it sends), forge-order past it (the guard is interface only: the command is executed
    /// as always).</summary>
    internal sealed class OrderPawnVerb : Verb
    {
        private readonly PlanRunner runner;
        private readonly bool forge;

        public OrderPawnVerb(PlanRunner runner, bool forge)
        {
            this.runner = runner;
            this.forge = forge;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("order-pawn needs a playing client, state is " + Mp.ClientState());
            var id = VerbArgs.Int("pawn id", args[0]);
            var cell = Mp.OrderPawn(id, forge);
            runner.Events.Write("order", ("pawn", id.ToString(CultureInfo.InvariantCulture)), ("cell", cell),
                ("forge", forge ? "true" : "false"));
        }
    }

    internal static partial class Mp
    {
        private static Pawn PawnOrThrow(int id) =>
            DlcReads.FindAnyThing(id) as Pawn ?? throw new InvalidOperationException("no pawn " + id.ToString(CultureInfo.InvariantCulture));

        /// <summary>The synced claim command of the name for the pawn, with this PC's player name or the given one.</summary>
        public static void ClaimCommand(string what, int pawnId, string name)
        {
            var pawn = PawnOrThrow(pawnId);
            name = name ?? MP.username;
            switch (what)
            {
                case "claim":
                    PawnClaims.Claim(pawn, name);
                    break;
                case "release":
                    PawnClaims.Release(pawn);
                    break;
                default:
                    PawnClaims.TakeOver(pawn, name);
                    break;
            }
        }

        /// <summary>A Goto order five cells from the pawn, sent through the synced TryTakeOrderedJob, and the cell as x,z. The
        /// cell is the first of OrderCells' fixed scan that is in bounds, standable and reachable by the pawn, so the job
        /// lasts long enough for the rows' watcher to see it. Only the role that runs the step chooses: the cell is carried
        /// in the command, so the other PCs run the same order. Throws when no cell qualifies.</summary>
        public static string OrderPawn(int pawnId, bool forge)
        {
            var pawn = PawnOrThrow(pawnId);
            if (pawn.Map == null)
                throw new InvalidOperationException("pawn " + pawnId.ToString(CultureInfo.InvariantCulture) + " is not on a map");
            var map = pawn.Map;
            var offset = OrderCells.Pick(OrderCells.Distance, o =>
            {
                var c = pawn.Position + new IntVec3(o.Dx, 0, o.Dz);
                return c.InBounds(map) && c.Standable(map) && pawn.CanReach(c, PathEndMode.OnCell, Danger.Deadly);
            });
            if (offset == null)
                throw new InvalidOperationException("order-pawn: no reachable cell " +
                    OrderCells.Distance.ToString(CultureInfo.InvariantCulture) + " away from pawn " +
                    pawnId.ToString(CultureInfo.InvariantCulture) + " at " + pawn.Position.x.ToString(CultureInfo.InvariantCulture) +
                    "," + pawn.Position.z.ToString(CultureInfo.InvariantCulture));
            var cell = pawn.Position + new IntVec3(offset.Value.Dx, 0, offset.Value.Dz);
            var job = JobMaker.MakeJob(JobDefOf.Goto, cell);

            PawnClaimSendGuard.bypass = forge;
            try
            {
                pawn.jobs.TryTakeOrderedJob(job);
            }
            finally
            {
                PawnClaimSendGuard.bypass = false;
            }

            return cell.x.ToString(CultureInfo.InvariantCulture) + "," + cell.z.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The claim table as id=name pairs in id order, or none.</summary>
        public static string ClaimsText()
        {
            var table = MP.game?.worldComp?.pawnClaims?.Table;
            if (table == null || table.Count == 0)
                return "none";
            var (ids, names, _) = table.ToSaved();
            return string.Join(",", ids.Select((id, i) => id.ToString(CultureInfo.InvariantCulture) + "=" + names[i]));
        }

        /// <summary>The reason the gate gives for the pawn on this PC (the menu and the draft button read the same function),
        /// or none.</summary>
        public static string ClaimReasonText(int pawnId) => PawnClaimGate.Reason(DlcReads.FindAnyThing(pawnId) as Pawn) ?? "none";

        /// <summary>The newest gift letter in the faction's archive as this PC holds it: its text with line breaks as |
        /// (letter-text), the quoted note (letter-note) or the sender's faction id (letter-from); none without a letter.</summary>
        public static string GiftLetterText(int factionId, string key)
        {
            var archive = FactionArchive(factionId);
            if (archive == null)
                return "none";
            var prefix = string.Format(GiftTexts.LetterLabel, "");
            ChoiceLetter newest = null;
            foreach (var item in archive.ArchivablesListForReading)
                if (item is ChoiceLetter letter && letter.Label.ToString().StartsWith(prefix, StringComparison.Ordinal))
                    newest = letter;
            if (newest == null)
                return "none";

            var text = newest.Text.ToString();
            switch (key)
            {
                case "letter-from":
                    return newest.relatedFaction == null ? "none" : newest.relatedFaction.loadID.ToString(CultureInfo.InvariantCulture);
                case "letter-note":
                    return DlcChecks.LetterNote(text, GiftTexts.LetterNote);
                default:
                    return text.Replace("\n", "|");
            }
        }
    }
}

using System;
using System.Collections.Generic;
using Multiplayer.Harness.Shared;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The verbs of the caravan rows (split-owner, v0.1.2).
    // Each verb takes the path a player's click takes, so the mod's session checks see an honest command.

    /// <summary>bind-caravan-pawn name caravanId first|last: binds $name to the thing id of the first or last pawn of the
    /// caravan's pawn list (PawnsListForReading order) and writes bind. It needs no seed fact for the pawns. Throws when
    /// the caravan has no pawn. Writes no game state.</summary>
    internal sealed class BindCaravanPawnVerb : Verb
    {
        private readonly PlanRunner runner;

        public BindCaravanPawnVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("bind-caravan-pawn needs a playing client, state is " + Mp.ClientState());
            if (DlcChecks.CheckBindCaravanPawn(args) is { } refusal)
                throw new ArgumentException(refusal);
            var caravan = PodArgs.FindCaravan(VerbArgs.Int("caravan id", args[1]));
            var pawns = caravan.PawnsListForReading;
            if (pawns.Count == 0)
                throw new InvalidOperationException("bind-caravan-pawn: caravan " + args[1] + " holds no pawn");
            var pawn = args[2] == "first" ? pawns[0] : pawns[pawns.Count - 1];
            runner.Bind(args[0], DevAction.Id(pawn.thingIDNumber));
        }
    }

    /// <summary>transfer-count thingId n: sets the count of the transferable that holds the thing in the one open session
    /// that has transferables (the world's splitting session, else a forming session on a map), through the synced field
    /// the dialog's count buttons use (Mp.SetTransferCount), so the change goes out as the field command and the
    /// session's issuer check runs on every PC. It finishes at once; the read key transfer-count shows the local value.
    /// Writes session state through the player's own path.</summary>
    internal sealed class TransferCountVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("transfer-count", args);
            Mp.SetTransferCount(VerbArgs.Int("thing id", args[0]), VerbArgs.Int("count", args[1]));
        }
    }

    /// <summary>form-open mapId: opens the game's caravan forming dialog for the map, as the settlement gizmo does. The mod's
    /// constructor patch turns the dialog into the synced StartFormingCaravan, which creates the forming session on every
    /// PC. It finishes once the map holds a forming session.</summary>
    internal sealed class FormOpenVerb : Verb
    {
        private Map map;

        public override float LimitSeconds => 30f;

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("form-open", args);
            map = PodArgs.FindMap(VerbArgs.Int("map id", args[0]));
            Find.WindowStack.Add(new Dialog_FormCaravan(map));
        }

        public override bool Poll() => Mp.HasFormingSession(map);
    }

    /// <summary>form-instant mapId: the forming dialog's debug button "Send instantly" for the map's session: the synced,
    /// debug-only DebugTryFormCaravanInstantly forms the caravan from the pawns with a count and ends the session. It
    /// needs the server's debug mode and dev mode on this PC. It finishes once the map holds no forming session.</summary>
    internal sealed class FormInstantVerb : Verb
    {
        private Map map;

        public override float LimitSeconds => 30f;

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("form-instant", args);
            map = PodArgs.FindMap(VerbArgs.Int("map id", args[0]));
            Mp.FormInstantly(map);
        }

        public override bool Poll() => !Mp.HasFormingSession(map);
    }

    /// <summary>caravan-enter caravanId mapId: the player's Enter click for a caravan standing on the map's own settlement
    /// (Mp.EnterCaravan). It finishes once the caravan is gone from the world: its pawns entered the map.</summary>
    internal sealed class CaravanEnterVerb : Verb
    {
        private int caravanId;

        public override float LimitSeconds => 30f;

        public override void Begin(IReadOnlyList<string> args)
        {
            Drive.NeedPlaying("caravan-enter", args);
            var caravan = PodArgs.FindCaravan(VerbArgs.Int("caravan id", args[0]));
            var map = PodArgs.FindMap(VerbArgs.Int("map id", args[1]));
            caravanId = caravan.ID;
            Mp.EnterCaravan(caravan, map);
        }

        public override bool Poll()
        {
            foreach (var caravan in Find.WorldObjects.Caravans)
                if (caravan.ID == caravanId)
                    return false;
            return true;
        }
    }

    /// <summary>split-accept: calls the world's splitting session's AcceptSplitSession, the call the dialog's Accept
    /// button makes. As a synced method called outside a command it goes out as a command. It finishes at once. Throws
    /// when no splitting session is open.</summary>
    internal sealed class SplitAcceptVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("split-accept needs a playing client, state is " + Mp.ClientState());
            Mp.AcceptSplit();
        }
    }
}

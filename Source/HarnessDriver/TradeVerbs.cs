using System;
using System.Collections.Generic;
using Multiplayer.Harness.Shared;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The verbs of the trade row (dlc-trade, v0.1.2).

    /// <summary>set-has-quest pawnId 0|1: TEST-ONLY. Writes simulation state outside the command stream
    /// (pawn.mindState.hasQuest of a trader); the rig runs it on both roles at one timer, before the trade starts, with
    /// no tick that reads the flag between (only the trade's own quest hand-over reads it). It exists because the game
    /// sets the flag at random (TradeUtility, Odyssey), so the row cannot wait for it. It refuses unless the server's
    /// debug mode is on and unless the pawn is a trader, and it writes a testwrite event for every write, so
    /// events.log shows each one. It lives only in this driver, which loads only under the harness.</summary>
    internal sealed class SetHasQuestVerb : Verb
    {
        private readonly PlanRunner runner;

        public SetHasQuestVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("set-has-quest needs a playing client, state is " + Mp.ClientState());
            if (DlcChecks.CheckDrive("set-has-quest", args) is { } refusal)
                throw new ArgumentException(refusal);
            // The refusal of the debug mode and of a missing Odyssey comes before the pawn is looked up, so a role
            // without them ends the row as an error plan with the reason.
            var pawn = Mp.DebugModeOn() ? Drive.SpawnedPawn("set-has-quest", args[0]) : null;
            if (DlcChecks.SetHasQuestRefusal(Mp.DebugModeOn(), ModsConfig.OdysseyActive,
                    pawn != null && pawn.TraderKind != null && pawn.mindState != null, args[0]) is { } why)
                throw new InvalidOperationException(why);
            pawn.mindState.hasQuest = args[1] == "1";
            runner.Events.Write("testwrite", ("what", "hasQuest"), ("pawn", args[0]), ("value", args[1]));
        }
    }

    /// <summary>bind-trader name mapId: binds $name to the lowest thing id among the spawned pawns on the map that can
    /// trade now (an arrived trade caravan's trader) and writes bind. Throws when none can, naming how many pawns it saw.
    /// Writes no game state.</summary>
    internal sealed class BindTraderVerb : Verb
    {
        private readonly PlanRunner runner;

        public BindTraderVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("bind-trader needs a playing client, state is " + Mp.ClientState());
            if (DlcChecks.CheckDrive("bind-trader", args) is { } refusal)
                throw new ArgumentException(refusal);
            var map = PodArgs.FindMap(VerbArgs.Int("map id", args[1]));
            var id = Mp.FirstTraderId(map, out var spawned);
            if (id < 0)
                throw new InvalidOperationException("bind-trader: no spawned pawn on map " + args[1] +
                                                    " can trade now (" + DevAction.Id(spawned) + " pawns spawned)");
            runner.Bind(args[0], DevAction.Id(id));
        }
    }

    /// <summary>trade-cancel: the trade window's Cancel button for the world's first trade session: the synced
    /// CancelTradeSession removes the session and gives a quest-carrying trader's quest on every PC (TRADE-1). Throws
    /// when no trade session is open.</summary>
    internal sealed class TradeCancelVerb : Verb
    {
        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("trade-cancel needs a playing client, state is " + Mp.ClientState());
            Mp.CancelTradeSession();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Multiplayer.Client;
using Multiplayer.Client.Factions;
using Multiplayer.Common;
using Multiplayer.Common.Social;
using Multiplayer.Harness.Shared;
using RimWorld;
using RimWorld.Planet;
using Verse;
using MP = Multiplayer.Client.Multiplayer;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies, and no lambda of Mp takes or captures one. The forged colony creation
    // of the Gravship row (v0.1.3, ODY-10) and the reads that go with it.
    internal static partial class Mp
    {
        // The scenario of the forged creation, held in a field so the page's next action is a method group (no closure of the class).
        private static ScenarioDef forgedScenario;

        /// <summary>True once the forged creation command was sent (the page's next action ran).</summary>
        public static bool ForgedCreationSent;

        /// <summary>What the creation window sends, with the scenario a modified client names: the starting pawns page opens and makes its
        /// pawns, and its next action sends the pawns (FactionCreator.SendPawn) and the synced CreateFaction with `scenario` in the
        /// command, as FactionSidebar.DoCreateFaction does, but without the sidebar's own pick (its getter replaces a blocked scenario by
        /// Crashlanded, which is the interface's part of the block, not the command's). Null when started, else the refusal.</summary>
        public static string StartForgedCreateFaction(string name, ScenarioDef scenario, int mapSize)
        {
            ForgedCreationSent = false;
            forgedScenario = scenario;
            FactionSidebar.factionNameTextField = name;
            FactionSidebar.chosenMapSize = mapSize;
            FactionSidebar.InitializeDataForGameConfigurationPages();
            var page = new Page_ConfigureStartingPawns_Multifaction { nextAct = ForgedCreateFactionNext };
            Find.WindowStack.Add(page);
            return FinishPawnPage(page, null, 0);
        }

        private static void ForgedCreateFactionNext()
        {
            var playerId = MP.session.playerId;
            var previous = Current.programStateInt;
            var startingPawns = new List<Pawn>();
            var data = new FactionCreationData();
            Current.programStateInt = ProgramState.Playing;
            try
            {
                if (Current.Game.InitData?.startingAndOptionalPawns is { } pawns)
                    for (var i = 0; i < Find.GameInitData.startingPawnCount; i++)
                    {
                        FactionCreator.SendPawn(playerId, pawns[i]);
                        startingPawns.Add(pawns[i]);
                    }

                data.factionName = PlayerText.NewColonyName(FactionSidebar.factionNameTextField);
                data.factionColor = FactionSidebar.factionColor;
                data.startingTile = Find.WorldInterface.SelectedTile;
                data.scenarioDef = forgedScenario;
                data.chooseIdeoInfo = new IdeologyData();
                data.generateMap = true;
                data.startingPossessions = FactionSidebar.GetStartingPossessions(startingPawns);
                data.setupNextMapFromTickZero = FactionSidebar.setupNextMapFromTickZero;
                data.mapSize = FactionSidebar.MapSizeForCommand();
                FactionCreator.CreateFaction(playerId, data);
                ForgedCreationSent = true;
            }
            finally
            {
                Current.programStateInt = previous;
            }
        }

        /// <summary>`colony-pawns`: the free colonists of the colony on the maps and in caravans (humanlike, in the faction, no guest or prisoner);
        /// none for a colony the PC does not know.</summary>
        public static string ColonyPawnsText(string subject)
        {
            var faction = ColonyFaction(subject);
            if (faction == null)
                return "none";
            var count = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive.Count(p => IsColonistOf(p, faction) && p.HostFaction == null);
            return count.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>`creation-refused`: how many times this PC logged the refusal of a creation that names the scenario.</summary>
        public static string CreationRefusedText(string scenario)
        {
            var watch = ErrorWatch.Instance;
            return watch == null ? "none" : watch.MarkLineCount(GravshipRows.CreationRefusedLine(scenario)).ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>forge-create-faction name ScenarioDef (v0.1.3, ODY-10): the colony creation of the Create colony window, with a scenario the
    /// window will not offer: the pages' pawns are made and sent, and the synced CreateFaction goes out naming the scenario, as a modified
    /// client would send it. It needs what create-faction needs (a spectator, a chosen tile, a free name) and finishes when the command was
    /// sent, not when a colony exists: a refused creation makes none. The product refuses The Gravship while unsafe actions are off, on
    /// every PC, and drops the pawns the issuer sent; the row reads the refusal line and the next creation's pawns.</summary>
    internal sealed class ForgeCreateFactionVerb : Verb
    {
        private readonly PlanRunner runner;
        private readonly HashSet<Window> knownDialogs = new HashSet<Window>();
        private readonly HashSet<Window> answered = new HashSet<Window>();

        public ForgeCreateFactionVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override float LimitSeconds => 120f;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (GravshipRows.CheckForge(args) is { } refusal)
                throw new ArgumentException(refusal);
            if (!Mp.Playing())
                throw new InvalidOperationException("forge-create-faction needs a playing client, state is " + Mp.ClientState());
            if (!Mp.Multifaction())
                throw new InvalidOperationException("forge-create-faction needs a multifaction game");
            if (Mp.MyFactionId() != Mp.SpectatorFactionId())
                throw new InvalidOperationException("forge-create-faction needs a spectator; the player is in faction " + Mp.MyFactionId());
            var tile = runner.ChosenTile;
            if (tile < 0)
                throw new InvalidOperationException("forge-create-faction needs a chosen tile: run select-tile first");
            var reason = new System.Text.StringBuilder();
            if (!TileFinder.IsValidTileForNewSettlement(tile, reason))
                throw new InvalidOperationException(reason.ToString());
            if (Find.FactionManager.AllFactions.Any(f => f.Name == args[0]))
                throw new InvalidOperationException("the faction name " + args[0] + " is taken");
            var scenario = DefDatabase<ScenarioDef>.GetNamedSilentFail(args[1]);
            if (scenario == null)
                throw new ArgumentException("no scenario def " + args[1]);
            foreach (var window in Find.WindowStack.Windows)
                if (window is Dialog_MessageBox)
                    knownDialogs.Add(window);
            Find.WorldInterface.SelectedTile = tile;
            var failed = Mp.StartForgedCreateFaction(args[0], scenario, CreateFactionArgs.DefaultMapSize);
            if (failed != null)
                throw new InvalidOperationException(failed);
            runner.Events.Write("forge-create", ("name", args[0]), ("scenario", scenario.defName),
                ("timer", Mp.Timer().ToString(CultureInfo.InvariantCulture)));
        }

        public override bool Poll()
        {
            // The work-type confirmation of Page_ConfigureStartingPawns.DoNext: its first button, once (as create-faction answers it).
            foreach (var window in Find.WindowStack.Windows.ToList())
                if (window is Dialog_MessageBox box && !knownDialogs.Contains(box) && answered.Add(box))
                {
                    box.buttonAAction?.Invoke();
                    box.Close();
                }

            return Mp.ForgedCreationSent;
        }
    }
}

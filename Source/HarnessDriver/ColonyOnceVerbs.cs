using System;
using System.Collections.Generic;
using System.Globalization;
using Multiplayer.Client;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Util;
using Multiplayer.Harness.Shared;
using RimWorld;
using Verse;
using MP = Multiplayer.Client.Multiplayer;

namespace Multiplayer.Harness.Driver
{
    /// <summary>set-map-ticks ticks [send] and add-colonist (v0.1.3 quest owner plan, Stage 2, task O4, the row R-ROY-INTRO). Harness only: both
    /// need the server's debug mode. Royalty's opening quests are offered on a colony's own days (day 8 and day 26 of its home map), and a
    /// row cannot play 1,500,000 ticks, so `set-map-ticks` writes a map clock. Like quest-subquest it takes its value from the PC that runs
    /// the action: every role runs the step without `send` first (it stores the clock and sends nothing), and the PC that sends adds `send`.
    /// The debug action writes the clock of the first home map (the lowest map id) of the faction whose command it is, so each colony sends
    /// its own and the maps are written at their own tick. `add-colonist` sends the debug action `harnessaddcolonist`, which makes one adult
    /// colonist for the command's faction on its first home map (B has two colonists in the row until this runs).</summary>
    internal sealed class SetMapTicksVerb : Verb
    {
        private readonly PlanRunner runner;
        private readonly DevActionVerb inner;
        private bool sending;

        public SetMapTicksVerb(PlanRunner runner)
        {
            this.runner = runner;
            inner = new DevActionVerb(runner);
        }

        public override float LimitSeconds => inner.LimitSeconds;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("set-map-ticks needs a playing client, state is " + Mp.ClientState());
            if (!Mp.DebugModeOn())
                throw new InvalidOperationException("set-map-ticks needs the server's debug mode");
            if (args.Count == 2 && args[1] != "send")
                throw new ArgumentException("set-map-ticks: the second argument must be send, got '" + args[1] + "'");
            if (!int.TryParse(args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks) || ticks < 0)
                throw new ArgumentException("set-map-ticks: the ticks must be a whole number of 0 or more, got '" + args[0] + "'");
            Mp.StoreMapTicks(ticks);
            var send = args.Count == 2;
            runner.Events.Write("set-map-ticks", ("ticks", args[0]), ("send", send ? "true" : "false"));
            if (!send)
                return;
            if (!Mp.OwnHomeMapExists())
            {
                Checks.WritePrecondition(runner, "home-map", false, DlcChecks.LegScope,
                    "home-map: this colony has no home map whose clock could be set: nothing was sent");
                return;
            }

            sending = true;
            inner.Begin(new List<string> { Mp.SetMapTicksLabel });
        }

        public override bool Poll() => !sending || inner.Poll();
    }

    internal sealed class AddColonistVerb : Verb
    {
        private readonly PlanRunner runner;
        private readonly DevActionVerb inner;

        public AddColonistVerb(PlanRunner runner)
        {
            this.runner = runner;
            inner = new DevActionVerb(runner);
        }

        public override float LimitSeconds => inner.LimitSeconds;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("add-colonist needs a playing client, state is " + Mp.ClientState());
            if (!Mp.DebugModeOn())
                throw new InvalidOperationException("add-colonist needs the server's debug mode");
            if (!Mp.OwnHomeMapExists())
            {
                Checks.WritePrecondition(runner, "home-map", false, DlcChecks.LegScope,
                    "home-map: this colony has no home map for a new colonist: nothing was sent");
                return;
            }

            runner.Events.Write("add-colonist");
            inner.Begin(new List<string> { Mp.AddColonistLabel });
        }

        public override bool Poll() => inner.Poll();
    }

    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The reads and the two debug actions of the once-only rows.
    internal static partial class Mp
    {
        /// <summary>The labels of the debug actions below, as the debug tree shows them.</summary>
        public const string SetMapTicksLabel = "harnesssetmapticks", AddColonistLabel = "harnessaddcolonist";

        private static int storedMapTicks = -1;

        /// <summary>Keeps the clock the action will write on this PC (the action runs on every PC and takes no argument).</summary>
        public static void StoreMapTicks(int ticks) => storedMapTicks = ticks;

        // The lowest-id map that is a home of the faction (the product's own test), or null.
        private static Map HomeMapOf(Faction faction, bool skipHeld)
        {
            Map first = null;
            foreach (var map in Find.Maps)
                if (MapRouting.IsHomeOf(map, faction) && (!skipHeld || !HeldMaps.IsHeld(map)) &&
                    (first == null || map.uniqueID < first.uniqueID))
                    first = map;
            return first;
        }

        /// <summary>Whether the local colony has a home map.</summary>
        public static bool OwnHomeMapExists() => MP.RealPlayerFaction != null && HomeMapOf(MP.RealPlayerFaction, false) != null;

        /// <summary>The debug action that set-map-ticks sends: inside the command on every PC, the command's faction's first home map gets
        /// the stored clock. It writes the map's own clock only; the map's next tick copies it to the game's tick.</summary>
        [LudeonTK.DebugAction("Multiplayer", "harnesssetmapticks", allowedGameStates = LudeonTK.AllowedGameStates.PlayingOnMap)]
        public static void HarnessSetMapTicks()
        {
            var home = Faction.OfPlayer == null ? null : HomeMapOf(Faction.OfPlayer, false);
            var comp = home?.AsyncTime();
            if (comp == null || storedMapTicks < 0)
            {
                Log.Error("[harness] harnesssetmapticks: home map " + (home != null) + ", clock comp " + (comp != null) +
                          ", stored ticks " + storedMapTicks);
                return;
            }

            comp.mapTicks = storedMapTicks;
        }

        /// <summary>The debug action that add-colonist sends: one adult colonist for the command's faction, next to a colonist of its first
        /// home map, made with the game's own generator (the command's random state, the same on every PC).</summary>
        [LudeonTK.DebugAction("Multiplayer", "harnessaddcolonist", allowedGameStates = LudeonTK.AllowedGameStates.PlayingOnMap)]
        public static void HarnessAddColonist()
        {
            var faction = Faction.OfPlayer;
            var home = faction == null ? null : HomeMapOf(faction, false);
            if (home == null)
            {
                Log.Error("[harness] harnessaddcolonist: no home map for faction " + (faction == null ? "none" : faction.loadID.ToString()));
                return;
            }

            var near = home.Center;
            foreach (var colonist in home.mapPawns.FreeColonistsSpawned)
            {
                near = colonist.Position;
                break;
            }

            var pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(faction.def.basicMemberKind, faction,
                PawnGenerationContext.PlayerStarter, forceGenerateNewPawn: true, canGeneratePawnRelations: false,
                allowPregnant: false, forcedXenotype: ModsConfig.BiotechActive ? XenotypeDefOf.Baseliner : null,
                developmentalStages: DevelopmentalStage.Adult, biologicalAgeRange: new FloatRange(20f, 40f)));
            GenSpawn.Spawn(pawn, CellFinder.RandomClosewalkCellNear(near, home, 6), home);
        }

        /// <summary>`1` when the colony's once-only record holds the incident, `0` when it does not, `none` without the world comp or when
        /// the game has no such incident def (a game without Royalty).</summary>
        public static string OnceFiredText(string subject)
        {
            var (factionId, defName) = DlcChecks.ParseIdDef("once-fired", subject);
            var table = MP.game?.worldComp?.colonyOnce?.Table;
            if (table == null || DefDatabase<IncidentDef>.GetNamedSilentFail(defName) == null)
                return "none";
            return table.Has(factionId, defName) ? "1" : "0";
        }

        /// <summary>The map clock of the colony's home map that the once-only rule reads (the lowest map id that is a home of the colony
        /// and is not held), as a whole number; `none` when the colony names no faction or has no such map.</summary>
        public static string HomeAgeText(string subject)
        {
            var faction = ColonyFaction(subject);
            var home = faction == null ? null : HomeMapOf(faction, true);
            return home == null ? "none" : (home.AsyncTime()?.mapTicks ?? Find.TickManager.TicksGame).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>`1` when the biome of the colony's home map (the one the once-only rule reads) is extreme, `0` when it is not, `none`
        /// without such a map.</summary>
        public static string HomeExtremeText(string subject)
        {
            var faction = ColonyFaction(subject);
            var home = faction == null ? null : HomeMapOf(faction, true);
            return home == null ? "none" : home.Biome.isExtremeBiome ? "1" : "0";
        }

        /// <summary>`1` when the Empire is hostile to the colony, `0` when it is not, `none` without the Empire (a game without Royalty) or
        /// the colony.</summary>
        public static string EmpireHostileText(string subject)
        {
            var faction = ColonyFaction(subject);
            var empire = Find.FactionManager.OfEmpire;
            return faction == null || empire == null ? "none" : empire.HostileTo(faction) ? "1" : "0";
        }

        /// <summary>`1` when the Empire allows royal favor rewards (the quests give favor), `0` when it does not, `none` without the Empire.</summary>
        public static string EmpireFavorText()
        {
            var empire = Find.FactionManager.OfEmpire;
            return empire == null ? "none" : empire.allowRoyalFavorRewards ? "1" : "0";
        }

        /// <summary>How many free colonists of the colony hold the title Yeoman or a higher one (the noble's skip); `none` without Royalty
        /// or for a colony the PC does not know.</summary>
        public static string TitleHoldersText(string subject)
        {
            var faction = ColonyFaction(subject);
            var yeoman = DefDatabase<RoyalTitleDef>.GetNamedSilentFail("Yeoman");
            if (faction == null || yeoman == null)
                return "none";
            var count = 0;
            foreach (var pawn in PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive)
                if (IsColonistOf(pawn, faction) && pawn.HostFaction == null && pawn.royalty != null &&
                    pawn.royalty.AllTitlesForReading.Count > 0 && pawn.royalty.MainTitle().seniority >= yeoman.seniority)
                    count++;
            return count.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The free colonists of the colony (alive, on a map, in a caravan or a transporter), counted by faction, so no faction is
        /// pushed; `none` when the colony names no faction.</summary>
        public static string FreeColonistsText(string subject)
        {
            var faction = ColonyFaction(subject);
            if (faction == null)
                return "none";
            var count = 0;
            foreach (var pawn in PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive)
                if (IsColonistOf(pawn, faction) && pawn.HostFaction == null)
                    count++;
            return count.ToString(CultureInfo.InvariantCulture);
        }
    }
}

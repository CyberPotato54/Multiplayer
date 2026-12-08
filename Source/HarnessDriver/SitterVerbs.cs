using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using Multiplayer.Client.Factions;
using Multiplayer.Common;
using Multiplayer.Harness.Shared;
using RimWorld;
using RimWorld.Planet;
using Verse;
using MP = Multiplayer.Client.Multiplayer;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The reads and the verb of the colony sitter rows (R-SIT1 to
    // R-SIT5). The reads send nothing and write nothing; every value is text without a space.
    internal static partial class Mp
    {
        /// <summary>The saved sitter table of this PC as `player:faction` pairs sorted by player id and joined by commas, or none.</summary>
        public static string SittersText()
        {
            var table = MP.game?.gameComp?.sitters;
            if (table == null || table.Count == 0)
                return "none";
            return string.Join(",", table.OrderBy(p => p.Key).Select(p =>
                p.Key.ToString(CultureInfo.InvariantCulture) + ":" + p.Value.ToString(CultureInfo.InvariantCulture)));
        }

        /// <summary>The faction id of the colony this PC's player sits in the saved table, or none.</summary>
        public static string SittingText()
        {
            var table = MP.game?.gameComp?.sitters;
            if (table == null || MP.session == null || !table.TryGetValue(MP.session.playerId, out var faction))
                return "none";
            return faction.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>`1` while the pawn exists, is not dead and still belongs to a player colony (its faction or its host faction is
        /// a player's): a banished pawn has neither. none when no map holds a thing with the id.</summary>
        public static string PawnAliveText(int id)
        {
            foreach (var map in Find.Maps)
                if (PodArgs.FindThing(map, id) is Pawn pawn)
                    return Belongs(pawn) ? "1" : "0";
            foreach (var pawn in Find.WorldPawns.AllPawnsAliveOrDead)
                if (pawn.thingIDNumber == id)
                    return Belongs(pawn) ? "1" : "0";
            foreach (var caravan in Find.WorldObjects.Caravans)
                foreach (var pawn in caravan.PawnsListForReading)
                    if (pawn.thingIDNumber == id)
                        return Belongs(pawn) ? "1" : "0";
            return "none";
        }

        private static bool Belongs(Pawn pawn) =>
            !pawn.Dead && !pawn.Destroyed && (pawn.Faction is { IsPlayer: true } || pawn.HostFaction is { IsPlayer: true });

        /// <summary>`ok` when SitterGuard.MissingGuards is empty, else the missing guards joined by commas.</summary>
        public static string SitterGuardsText()
        {
            var missing = SitterGuard.MissingGuards;
            return missing.Count == 0 ? "ok" : string.Join(",", missing);
        }

        /// <summary>The count of live on-screen messages that carry the sitter refusal text (SitterTexts.Refused). The game drops an
        /// identical message of the same frame, so the count tells that the actor saw it, not how often it was asked for; the
        /// log lines (sitter-refusals) count the judgements.</summary>
        public static string SitterMessagesText()
        {
            var text = SitterTexts.Refused(null);
            var prefix = text.Substring(0, text.IndexOf('.') + 1);
            var live = AccessTools.Field(typeof(Messages), "liveMessages")?.GetValue(null) as IEnumerable;
            if (live == null)
                return "none";
            var count = 0;
            foreach (var message in live)
                if (((string)AccessTools.Field(message.GetType(), "text").GetValue(message)).StartsWith(prefix, StringComparison.Ordinal))
                    count++;
            return count.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The count of the session's received chat lines that contain the text (`_` stands for a space).</summary>
        public static string ChatLinesText(string text)
        {
            if (MP.session == null)
                return "none";
            var fragment = SitterRows.ChatFragment(text);
            var count = 0;
            foreach (var message in MP.session.messages)
                if (message.Msg.IndexOf(fragment, StringComparison.Ordinal) >= 0)
                    count++;
            return count.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Whether the map parent offers the caravan one usable Enter option (the one `Mp.EnterCaravan` clicks); false
        /// with the reason otherwise. It builds the option list and clicks nothing.</summary>
        public static bool CanEnterCaravan(Caravan caravan, Map map, out string reason)
        {
            var labels = new List<string>();
            var options = new List<FloatMenuOption>(map.Parent.GetFloatMenuOptions(caravan));
            foreach (var option in options)
                labels.Add(option.Label ?? "");
            var at = DlcChecks.EnterOptionIndex(labels, out var refusal);
            reason = refusal ?? "";
            if (at < 0)
                return false;
            if (options[at].Disabled || options[at].action == null)
            {
                reason = "the option is disabled: " + labels[at];
                return false;
            }

            return true;
        }

        /// <summary>Banishes the pawn through the synced method the Banish button calls, past the button and its confirmation.</summary>
        public static void SitterBanish(int pawnId)
        {
            var thing = PodArgs.FindThingOnAnyMap(pawnId, out _);
            if (thing is not Pawn pawn)
                throw new InvalidOperationException("sitter-try banish: no pawn " + pawnId.ToString(CultureInfo.InvariantCulture));
            PawnBanishUtility.Banish(pawn, PlanetTile.Invalid, true);
        }

        /// <summary>Settles the caravan where it stands, through the synced method the Settle button calls.</summary>
        public static void SitterSettle(int caravanId) => SettleInEmptyTileUtility.Settle(PodArgs.FindCaravan(caravanId));

        /// <summary>Why the Settle button would be disabled at the caravan's tile (the game's own text, or that the tile has a map), or
        /// null when the tile is valid and empty. The synced Settle refuses such a tile (SettleGuard); the button never sends it.</summary>
        public static string SettleTileProblem(Caravan caravan)
        {
            var reason = new System.Text.StringBuilder();
            if (!TileFinder.IsValidTileForNewSettlement(caravan.Tile, reason))
                return reason.ToString();
            return Current.Game.FindMap(caravan.Tile) != null ? "the tile has a map" : null;
        }

        /// <summary>True when this PC's player runs the caravan's colony itself: its faction is the caravan's and it is no sitter.
        /// Only that player's settle is expected to go through; a sitter's or a stranger's is refused before the body runs.</summary>
        public static bool RunsCaravanItself(Caravan caravan) =>
            SittingText() == "none" && caravan.Faction != null && caravan.Faction.loadID == MyFactionId();

        /// <summary>True when a map made on the tile has plain rock and plain ore: the tile's hilliness for elevation generation is
        /// SmallHills or more (flat tiles have next to no rock to scatter ore on), it is not under water, and none of its mutators
        /// changes the ore (one that sets the hilliness for ore generation, or Odyssey's MineralRich). The ore of a settled map is what
        /// the row counts (GenStep_RocksFromGrid scatters it with the storyteller's nomadicMineableResourcesFactor).</summary>
        public static bool TileHasPlainRock(PlanetTile tile)
        {
            var info = tile.Tile;
            if ((int)info.HillinessForElevationGen < (int)Hilliness.SmallHills || (int)info.hilliness >= (int)Hilliness.Impassable)
                return false;
            if (info.PrimaryBiome.isWaterBiome)
                return false;
            foreach (var mutator in info.Mutators)
                if (mutator.hillinessForOreGeneration != Hilliness.Undefined || mutator.defName == "MineralRich")
                    return false;
            return true;
        }

        /// <summary>The kind of a tile as the event `settle-tile` names it: biome, hilliness and the mutators joined by +.</summary>
        public static string TileKindText(int tileId)
        {
            var info = ((PlanetTile)tileId).Tile;
            return info.PrimaryBiome.defName + "/" + info.hilliness + "/" + string.Join("+", info.Mutators.Select(m => m.defName));
        }

        /// <summary>The valid empty settlement tile that the caravan reaches soonest, or -1, with the estimate in timers in `eta`. A valid
        /// tile has no settlement on it or next to it (TileFinder.IsValidTileForNewSettlement), so it is at least 2 tiles from every
        /// settlement. A tile with a map (a camp's) is skipped. The ten nearest candidates by distance are ranked by the game's own
        /// arrival estimate (CaravanArrivalTimeEstimator: the terrain and the night rest), ties by the lowest id; a tile the caravan
        /// cannot path to (estimate 0) is skipped. With `rock` only a tile with plain rock counts (`TileHasPlainRock`). It draws no random
        /// number.</summary>
        public static int NearestSettleTile(Caravan caravan, int maxDistance, out int eta, bool rock = false)
        {
            var grid = Find.WorldGrid;
            var from = caravan.Tile;
            var candidates = new List<KeyValuePair<float, int>>();
            for (var tile = 0; tile < grid.TilesCount; tile++)
            {
                // The distance test is cheap and the validity test scans the world objects, so the distance goes first.
                var distance = grid.ApproxDistanceInTiles(tile, from);
                if (distance < 1f || distance > maxDistance)
                    continue;
                // The rock filter (bind-settle-tile ... rock): a tile whose map has rock without an ore mutator, which is what
                // the ore count of the row reads. The same answer on every client of the world.
                if (rock && !Mp.TileHasPlainRock(tile))
                    continue;
                if (!TileFinder.IsValidTileForNewSettlement(tile) || Current.Game.FindMap(tile) != null)
                    continue;
                candidates.Add(new KeyValuePair<float, int>(distance, tile));
            }

            candidates.Sort((x, y) => x.Key != y.Key ? x.Key.CompareTo(y.Key) : x.Value.CompareTo(y.Value));
            var best = -1;
            eta = 0;
            foreach (var candidate in candidates.Take(10))
            {
                var ticks = CaravanArrivalTimeEstimator.EstimatedTicksToArrive(from, candidate.Value, caravan);
                if (ticks <= 0)
                    continue;
                if (best < 0 || ticks < eta || ticks == eta && candidate.Value < best)
                {
                    best = candidate.Value;
                    eta = ticks;
                }
            }

            return best;
        }

        /// <summary>Abandons the map's parent through the synced method the abandon gizmo calls (it is private in the game).</summary>
        public static void SitterAbandon(int mapId)
        {
            var map = PodArgs.FindMap(mapId);
            var method = AccessTools.Method(typeof(SettlementAbandonUtility), "Abandon");
            if (method == null)
                throw new InvalidOperationException("sitter-try abandon: SettlementAbandonUtility.Abandon was not found");
            method.Invoke(null, new object[] { map.Parent });
        }
    }

    /// <summary>sitter-try kind args: sends the synced command of the kind as the interface would, past the buttons and the
    /// windows, and finishes at once (a refused command changes nothing, so nothing is waited for). banish pawnId, abandon mapId,
    /// settle caravanId, enter caravanId mapId (the caravan's Enter order at the map's settlement, which a sitter's refusal stops in the path).
    /// The row reads what happened.</summary>
    internal sealed class SitterTryVerb : Verb
    {
        private readonly PlanRunner runner;

        public SitterTryVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("sitter-try needs a playing client, state is " + Mp.ClientState());
            if (SitterRows.CheckSitterTry(args) is { } refusal)
                throw new ArgumentException(refusal);
            switch (args[0])
            {
                case "banish":
                    Mp.SitterBanish(VerbArgs.Int("pawn id", args[1]));
                    break;
                case "abandon":
                    Mp.SitterAbandon(VerbArgs.Int("map id", args[1]));
                    break;
                case "settle":
                    var settler = PodArgs.FindCaravan(VerbArgs.Int("caravan id", args[1]));
                    // The settle of the player who runs the colony is expected to go through, and vanilla's Settle crashes the game on
                    // a tile that has a settlement or a map (the button is disabled there, the synced command has the guard
                    // SettleGuard): a plan that sends it from such a tile is a bad plan, so the run ends inconclusive. A sitter's or a
                    // stranger's settle is still sent from any tile: the sitter guard or the owner check refuses it before the body,
                    // and the row counts that refusal.
                    // `force` skips this test: the rig sends the settle the game would not, to show that the guard refuses it.
                    if (args.Count == 2 && Mp.RunsCaravanItself(settler) && Mp.SettleTileProblem(settler) is { } problem)
                    {
                        Checks.WritePrecondition(runner, "settle-tile", false, "run", "settle-tile: " + problem);
                        return;
                    }

                    Mp.SitterSettle(settler.ID);
                    break;
                default:
                    var caravan = PodArgs.FindCaravan(VerbArgs.Int("caravan id", args[1]));
                    var map = PodArgs.FindMap(VerbArgs.Int("map id", args[2]));
                    if (!Mp.CanEnterCaravan(caravan, map, out var reason))
                    {
                        // The settlement of the other colony offers this caravan no Enter option (a game or mod that words it
                        // differently, or lists none for another colony's map): the refusal this row reads was never put to the
                        // product. A run-scope precondition, so the reads that follow (they count the refusal) end the run
                        // inconclusive instead of failing a correct product.
                        Checks.WritePrecondition(runner, "enter-option", false, "run", "enter-option: " + reason);
                        return;
                    }

                    Mp.EnterCaravan(caravan, map);
                    break;
            }

            runner.Events.Write("sitter-try", ("kind", args[0]), ("args", string.Join(",", args.Skip(1))));
        }
    }
}

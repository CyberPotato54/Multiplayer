using System.Globalization;
using Multiplayer.Client;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Harness.Shared;
using RimWorld;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The row `portal-stamp` (v0.1.3): two debug actions that every PC runs in a
    // synced command, and the read keys `portal-gap`, `portal-move` and `portal-raw`. The actions are harness only and need the server's debug
    // mode. They read only synced state (the command faction's home map, the newest pocket map, the map clocks), write the pawn's `canSleepTick`
    // and the pawn's place, and keep what they saw in the driver's own statics, which the read keys return.
    internal static partial class Mp
    {
        /// <summary>The labels of the debug actions below, as the debug tree shows them. The step is `devaction <label>`, sent by the colony
        /// whose pawn it is (every PC runs the command, the command's faction picks the pawn).</summary>
        public const string PortalStampLabel = "harnessportalstamp", PortalMoveLabel = "harnessportalmove";

        // What the last move saw inside its command: the stamp's distance from the pawn's map clock before and after, and the pocket map's
        // clock minus the source's. Every PC runs the command at the same tick, so every PC holds the same numbers.
        private static bool portalMoved;
        private static long portalBefore, portalAfter, portalGap;

        // The pawn of the row: the free colonist with the lowest thing id among those spawned on the map. The same on every PC, and the same
        // pawn for the stamp and for the move while it stands on that map.
        private static Pawn PortalPawn(Map home)
        {
            Pawn best = null;
            foreach (var pawn in home.mapPawns.FreeColonistsSpawned)
                if (!pawn.Dead && pawn.Spawned && pawn.mindState != null && (best == null || pawn.thingIDNumber < best.thingIDNumber))
                    best = pawn;
            return best;
        }

        // The first walkable cell, nearest the map's centre outwards; no Rand, so the cell is the same on every PC.
        private static IntVec3 PortalCell(Map map)
        {
            foreach (var cell in GenRadial.RadialCellsAround(map.Center, 60f, true))
                if (cell.InBounds(map) && cell.Standable(map) && cell.Walkable(map))
                    return cell;
            return IntVec3.Invalid;
        }

        /// <summary>The debug action that `devaction harnessportalstamp` sends: the stamp `canSleepTick` of the row's pawn is set
        /// PortalStampRows.StampAhead ticks ahead of its map's clock. A mind stamp is shifted by the product's rebase
        /// (`TimestampFixer`) and nothing else writes it between two commands of the row.</summary>
        [LudeonTK.DebugAction("Multiplayer", "harnessportalstamp", allowedGameStates = LudeonTK.AllowedGameStates.PlayingOnMap)]
        public static void HarnessPortalStamp()
        {
            var home = Faction.OfPlayer == null ? null : HomeMapOf(Faction.OfPlayer, false);
            var comp = home?.AsyncTime();
            var pawn = home == null ? null : PortalPawn(home);
            if (comp == null || pawn == null)
            {
                Log.Error("[harness] harnessportalstamp: home map " + (home != null) + ", clock comp " + (comp != null) + ", pawn " + (pawn != null));
                return;
            }

            pawn.mindState.canSleepTick = comp.mapTicks + PortalStampRows.StampAhead;
        }

        /// <summary>The debug action that `devaction harnessportalmove` sends: the row's pawn leaves its map by a despawn and is spawned on the
        /// newest pocket map, the two calls `JobDriver_EnterPortal` makes (no world in between). Inside the command it takes the stamp's distance
        /// from the pawn's map clock before the despawn and after the spawn, and the two maps' clocks, and keeps them for `portal-move`.</summary>
        [LudeonTK.DebugAction("Multiplayer", "harnessportalmove", allowedGameStates = LudeonTK.AllowedGameStates.PlayingOnMap)]
        public static void HarnessPortalMove()
        {
            var home = Faction.OfPlayer == null ? null : HomeMapOf(Faction.OfPlayer, false);
            var target = NewestPocketMap();
            var pawn = home == null ? null : PortalPawn(home);
            if (home == null || target == null || target == home || pawn == null)
            {
                Log.Error("[harness] harnessportalmove: home map " + (home != null) + ", pocket map " + (target != null) + ", pawn " + (pawn != null));
                return;
            }

            var cell = PortalCell(target);
            if (!cell.IsValid)
            {
                Log.Error("[harness] harnessportalmove: no walkable cell on map " + target.uniqueID);
                return;
            }

            var oldTicks = (long)home.AsyncTime().mapTicks;
            var before = pawn.mindState.canSleepTick - oldTicks;
            pawn.DeSpawn();
            GenSpawn.Spawn(pawn, cell, target);
            var newTicks = (long)target.AsyncTime().mapTicks;
            portalBefore = before;
            portalAfter = pawn.mindState.canSleepTick - newTicks;
            portalGap = newTicks - oldTicks;
            portalMoved = true;
        }

        /// <summary>`portal-gap`: the newest pocket map's clock minus the clock of the map with the id (PortalStampRows.GapText).</summary>
        public static string PortalGapText(int mapId)
        {
            var pocket = NewestPocketMap();
            Map source = null;
            foreach (var map in Find.Maps)
                if (map.uniqueID == mapId)
                    source = map;
            return PortalStampRows.GapText(pocket != null, source != null, pocket?.AsyncTime().mapTicks ?? 0, source?.AsyncTime().mapTicks ?? 0);
        }

        /// <summary>`portal-move`: `none`, `kept`, or `off-by=<shift>,gap=<gap>` (PortalStampRows.MoveText).</summary>
        public static string PortalMoveText() => PortalStampRows.MoveText(portalMoved, portalBefore, portalAfter, portalGap);

        /// <summary>`portal-raw`: `before=<n>,after=<n>,gap=<n>` as the command saw them (PortalStampRows.RawText).</summary>
        public static string PortalRawText() => PortalStampRows.RawText(portalMoved, portalBefore, portalAfter, portalGap);
    }
}

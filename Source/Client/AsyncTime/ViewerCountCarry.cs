using System.Collections.Generic;
using Multiplayer.Common;
using Multiplayer.Client.Util;
using Verse;

namespace Multiplayer.Client
{
    /// <summary>
    /// The viewer counts (who looks at which map, which sets VTR) are in no save, so an in-process reload (the join point
    /// every client executes, a heal) would make a client hold 0 for every map while the players who join later replay
    /// the join point's baseline (ViewerBaseline) and count the real numbers. The client therefore carries the counts
    /// across its own reload and puts them back after the tick that every load ends with (LoadPatch.TickAfterLoad), the
    /// tick a joiner also takes with its counts at 0 before it replays the baseline. The counts only ever come from
    /// PlayerCount commands; this puts back what those commands made, and reads nothing of the interface.
    /// </summary>
    public sealed class ViewerCountCarry
    {
        private readonly Dictionary<int, int> maps = new();
        private int world;

        private bool active;

        /// <summary>
        /// With carry false (the reload before a game is hosted) nothing is captured and nothing is put back: the loaded
        /// game's counts stay 0, which is what a joiner starts at and what the new server's records say.
        /// </summary>
        public static ViewerCountCarry Capture(bool carry)
        {
            var captured = new ViewerCountCarry();
            if (!carry) return captured;

            captured.active = true;
            foreach (var map in Find.Maps)
            {
                var comp = map.AsyncTime();
                if (comp != null)
                    captured.maps[map.uniqueID] = comp.CurrentPlayerCount;
            }

            captured.world = Multiplayer.AsyncWorldTime.CurrentPlayerCount;
            return captured;
        }

        /// <summary>Queued right after the load registers its own tick, so it runs after that tick.</summary>
        public void RestoreAfterLoad()
        {
            if (active)
                LongEventHandler.ExecuteWhenFinished(Restore);
        }

        private void Restore()
        {
            foreach (var map in Find.Maps)
            {
                if (maps.TryGetValue(map.uniqueID, out var count))
                    map.AsyncTime()?.RestorePlayerCount(count);
            }

            Multiplayer.AsyncWorldTime.RestorePlayerCount(world);
            MpLog.Debug($"Viewer counts carried across the reload: world {world}, maps {string.Join(", ", maps)}");
        }
    }
}

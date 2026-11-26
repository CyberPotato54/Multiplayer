using System.Globalization;
using System.Linq;
using Multiplayer.Harness.Shared;
using Verse;

namespace Multiplayer.Harness.Driver
{
    /// <summary>The level 1 digest fields of economy stage 1 (Part C, Task 9): the allowed sets, the things held in pods
    /// and the items the caravans carry. Each entry reads state behind a value and draws nothing (rule 3). Each field is
    /// computed in an Mp method.</summary>
    internal static class ExchangeDigest
    {
        private static SetHash Set((int Count, ulong Sum, ulong Xor) value)
        {
            return new SetHash { Count = value.Count, Sum = value.Sum, Xor = value.Xor };
        }

        private static string MapPrefix(Map map) => "m" + map.uniqueID.ToString(CultureInfo.InvariantCulture) + ".";

        // m<id>.allowed per map, in map id order.
        public static void AllowedSets(DigestFields fields)
        {
            var maps = Find.Maps;
            if (maps == null)
                return;
            foreach (var map in maps.OrderBy(m => m.uniqueID))
                fields.AddSet(MapPrefix(map) + "allowed", Set(Mp.AllowedSet(map)));
        }

        // m<id>.held per map, in map id order.
        public static void HeldSets(DigestFields fields)
        {
            var maps = Find.Maps;
            if (maps == null)
                return;
            foreach (var map in maps.OrderBy(m => m.uniqueID))
                fields.AddSet(MapPrefix(map) + "held", Set(Mp.HeldSet(map)));
        }

        public static void CaravanItemSets(DigestFields fields)
        {
            if (Find.World == null)
                return;
            fields.AddSet("world.caravanItems", Set(Mp.CaravanItemSet()));
        }
    }
}

using HarmonyLib;
using Multiplayer.Client.Factions;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Verse;

namespace Multiplayer.Client.Comp
{

    [HarmonyPatch(typeof(SettlementAbandonUtility), nameof(SettlementAbandonUtility.Abandon))]
    static class RemoveMapCacheOnAbandon
    {
        static void Prefix(MapParent settlement)
        {
            if (Multiplayer.Client == null) return;
            if (!Multiplayer.GameComp.asyncTime) return;

            var mapAsyncTimeComp = settlement.Map.AsyncTime();
            if (mapAsyncTimeComp != null)
            {
                MultiplayerAsyncQuest.TryRemoveCachedMap(mapAsyncTimeComp);
            }
        }
    }

    /// <summary>
    /// Every map removal ends in MapDeiniter.Deinit (Game.DeinitAndRemoveMap), not only an abandon: a removed settlement
    /// or colony map. The removed map's quests go to the world list at once, as they do on an abandon. Their map is
    /// never ticked again, so they would otherwise wait in its list and read its frozen clock.
    /// A second removal of the same map (an abandon runs first) finds nothing.
    /// </summary>
    [HarmonyPatch(typeof(MapDeiniter), nameof(MapDeiniter.Deinit))]
    static class RemoveMapCacheOnMapRemoval
    {
        static void Prefix(Map map)
        {
            if (Multiplayer.Client == null || Multiplayer.game == null) return;
            if (!Multiplayer.GameComp.asyncTime) return;

            var mapAsyncTimeComp = map.AsyncTime();
            // A map whose clock component is already gone has no list to move: TryRemoveCachedMap would find none either.
            if (mapAsyncTimeComp != null)
                MultiplayerAsyncQuest.TryRemoveCachedMap(mapAsyncTimeComp);
        }
    }

    [HarmonyPatch(typeof(QuestGen), nameof(QuestGen.Generate))]
    static class CacheQuestAfterGeneration
    {
        static void Postfix(ref Quest __result)
        {
            if (Multiplayer.Client == null) return;
            if (!Multiplayer.GameComp.asyncTime) return;

            var questMap = MultiplayerAsyncQuest.CacheQuest(__result);

            // Generation stamped the quest from the clock in force: the world clock in the world tick, a map's clock in
            // that map's tick or command. A quest cached to a map ticks and expires on that map's clock, a quest that no
            // map holds on the world clock. Its stamps move there. Every PC generates the quest at the same tick or
            // command with the same clocks.
            if (questMap != null && Multiplayer.MapContext != questMap.map)
                MultiplayerAsyncQuest.RebaseStamps(__result, questMap.mapTicks - Find.TickManager.TicksGame);
            else if (questMap == null && Multiplayer.MapContext != null)
                MultiplayerAsyncQuest.RebaseStamps(__result,
                    Multiplayer.AsyncWorldTime.worldTicks - Find.TickManager.TicksGame);
        }
    }

    [HarmonyPatch(typeof(QuestManager), nameof(QuestManager.QuestManagerTick))]
    [HarmonyPriority(Priority.Last)]
    static class DisableQuestManagerTickTest
    {
        static bool Prefix()
        {
            if (Multiplayer.Client == null) return true;
            if (!Multiplayer.GameComp.asyncTime) return true;

            //Only tick world quest during world time
            MultiplayerAsyncQuest.TickWorldQuests();
            return false;
        }
    }

    //Clear Cache then Cache all quests on game load
    [HarmonyPatch(typeof(Game), nameof(Game.FinalizeInit))]
    [HarmonyPriority(Priority.Last)]
    static class SetupAsyncTimeLookupForQuests
    {
        static void Postfix()
        {
            if (Multiplayer.Client == null) return;
            if (!Multiplayer.GameComp.asyncTime) return;

            MultiplayerAsyncQuest.Reset();

            foreach (var quest in Find.QuestManager.QuestsListForReading)
            {
                // A running PC drops a quest from the cache when it ends (Quest.End) and never ticks it again. A
                // joiner that cached it would tick its cleanup and, after 1,800,000 ticks, clear its parts.
                if (quest.ended) continue;
                MultiplayerAsyncQuest.CacheQuest(quest);
            }
        }
    }

    [HarmonyPatch]
    static class SetContextForQuest
    {
        static IEnumerable<MethodInfo> TargetMethods()
        {
            yield return AccessTools.PropertyGetter(typeof(Quest), nameof(Quest.TicksSinceAppeared));
            yield return AccessTools.PropertyGetter(typeof(Quest), nameof(Quest.TicksSinceAccepted));
            yield return AccessTools.PropertyGetter(typeof(Quest), nameof(Quest.TicksSinceCleanup));
            yield return AccessTools.Method(typeof(Quest), nameof(Quest.SetInitiallyAccepted));
            yield return AccessTools.Method(typeof(Quest), nameof(Quest.CleanupQuestParts));
        }

        static void Prefix(Quest __instance, ref AsyncTimeComp __state)
        {
            if (Multiplayer.Client == null) return;
            if (!Multiplayer.GameComp.asyncTime) return;

            __state = MultiplayerAsyncQuest.ContextToSwitchTo(MultiplayerAsyncQuest.TryGetCachedQuestMap(__instance));
            __state?.PreContext();
        }

        static void Postfix(AsyncTimeComp __state) => __state?.PostContext();
    }

    /// <summary>
    /// An offer's expiry by the clock of the map its quest is cached to. Vanilla reads the clock in force, so State,
    /// Historical, the Quests tab and the Accept command judged a colony's offer by the world clock, while the cleanup
    /// runs in the map's tick on the map's clock. Inside that tick mapTicks equals TicksGame, so the cleanup reads the
    /// same value as before. The prefix reads synced state only and opens no context, so the interface may call it.
    /// A quest without a cached map keeps vanilla's getter. So does an ended quest: State checks the expiry before
    /// ended, so an ended quest must read vanilla's value whether or not a PC still has it cached. Game.FinalizeInit
    /// does not cache ended quests either, so the two do not differ; the guard is the second line.
    /// </summary>
    [HarmonyPatch(typeof(Quest), nameof(Quest.TicksUntilExpiry), MethodType.Getter)]
    static class QuestExpiryOnMapClock
    {
        static bool Prefix(Quest __instance, ref int __result)
        {
            if (Multiplayer.Client == null) return true;
            if (__instance.ended) return true;
            if (__instance.acceptanceExpireTick == -1) return true;

            var questMap = MultiplayerAsyncQuest.TryGetCachedQuestMap(__instance);
            if (questMap == null) return true;

            __result = MultiplayerAsyncQuest.UntilExpiry(__instance.acceptanceExpireTick, questMap.mapTicks);
            return false;
        }
    }

    [HarmonyPatch(typeof(Quest), nameof(Quest.Accept))]
    static class SetContextForAccept
    {
        static void Prefix(Quest __instance, ref AsyncTimeComp __state)
        {
            if (Multiplayer.Client == null) return;

            // Quest.Accept is a sync method. On a click in the interface its transpiled body only sends the command,
            // and the command runs Accept, with this prefix, on every client. Caching here would add the quest on the
            // clicking client alone.
            if (Multiplayer.ShouldSync) return;

            //Make sure quest is accepted and async time is enabled and there are parts to this quest
            if (__instance.State != QuestState.NotYetAccepted || !Multiplayer.GameComp.asyncTime || __instance.parts == null) return;

            __state = MultiplayerAsyncQuest.ContextToSwitchTo(MultiplayerAsyncQuest.CacheQuest(__instance));
            __state?.PreContext();
        }

        static void Postfix(AsyncTimeComp __state) => __state?.PostContext();
    }

    [HarmonyPatch(typeof(Quest), nameof(Quest.End))]
    static class RemoveQuestFromCacheOnQuestEnd
    {
        static void Postfix(Quest __instance)
        {
            if (Multiplayer.Client == null) return;
            MultiplayerAsyncQuest.TryRemoveCachedQuest(__instance);
        }
    }

    public static class MultiplayerAsyncQuest
    {
        //Probably should move this to a class so its not a Dictionary of Lists
        private static readonly Dictionary<AsyncTimeComp, List<Quest>> mapQuestsCache = new Dictionary<AsyncTimeComp, List<Quest>>();
        private static readonly List<Quest> worldQuestsCache = new List<Quest>();

        // The map whose list holds each map-cached quest, for TryGetCachedQuestMap without a scan or an allocation.
        // Derived from the lists and changed only next to them (CacheQuest, TryRemoveCachedQuest, TryRemoveCachedMap,
        // Reset). Only looked up, never enumerated, so its order decides nothing.
        private static readonly Dictionary<Quest, AsyncTimeComp> questMaps = new Dictionary<Quest, AsyncTimeComp>();

        //List of quest parts that have mapParent as field
        internal static readonly List<Type> questPartsToCheck = new List<Type>()
        {
            typeof(QuestPart_DropPods),
            typeof(QuestPart_SpawnThing),
            typeof(QuestPart_PawnsArrive),
            typeof(QuestPart_Incident),
            typeof(QuestPart_RandomRaid),
            typeof(QuestPart_ThreatsGenerator),
            typeof(QuestPart_Infestation),
            typeof(QuestPart_GameCondition),
            typeof(QuestPart_JoinPlayer),
            typeof(QuestPart_TrackWhenExitMentalState),
            typeof(QuestPart_RequirementsToAcceptBedroom),
            typeof(QuestPart_MechCluster),
            typeof(QuestPart_DropMonumentMarkerCopy),
            typeof(QuestPart_PawnsAvailable),
            // HELD-d, owner answer A233 (4): these act on a map without an incident, so their quests wait with a held colony
            typeof(QuestPart_Skyfaller),
            typeof(QuestPart_BossgroupArrives),
            typeof(QuestPart_SurpriseReinforcement)
        };

        // The HELD-d parts count only in multifaction, where holds exist. A single faction async game keeps their quests
        // on the world clock, as before. W3's stamp reads the whole list, and it runs in multifaction only.
        private static readonly HashSet<Type> multifactionOnlyParts = new HashSet<Type>()
        {
            typeof(QuestPart_Skyfaller),
            typeof(QuestPart_BossgroupArrives),
            typeof(QuestPart_SurpriseReinforcement)
        };

        private static bool IsCheckedPart(Type type) =>
            questPartsToCheck.Contains(type) && (Multiplayer.GameComp.multifaction || !multifactionOnlyParts.Contains(type));

        /// <summary>
        /// Tries to remove Map from cache, then moves all Quests cached to that map to WorldQuestsCache. The quests
        /// tick and expire on the world clock from then on, so their stamps move from the map's clock to it. The
        /// removal runs while the map's AsyncTimeComp still exists, so its mapTicks is the clock the stamps were set
        /// on, on every PC. Ended quests are not cached (Quest.End and the load skip them), so none is moved.
        /// </summary>
        /// <param name="mapAsyncTimeComp">Map to remove</param>
        /// <returns>If map is found in cache</returns>
        public static bool TryRemoveCachedMap(AsyncTimeComp mapAsyncTimeComp)
        {
            if (mapQuestsCache.TryGetValue(mapAsyncTimeComp, out var quests))
            {
                worldQuestsCache.AddRange(quests);
                var offset = Multiplayer.AsyncWorldTime.worldTicks - mapAsyncTimeComp.mapTicks;
                foreach (var quest in quests)
                {
                    questMaps.Remove(quest);
                    RebaseStamps(quest, offset);
                }
                return mapQuestsCache.Remove(mapAsyncTimeComp);
            }

            // No list for this map, or its async time comp is already gone: the stamps are left as they are.
            return false;
        }

        /// <summary>
        /// Tries to remove Quest from Map and World cache
        /// </summary>
        /// <param name="quest">Quest to remove</param>
        /// <returns>If quest is found in cache</returns>
        public static bool TryRemoveCachedQuest(Quest quest)
        {
            // Every entry in every list. The old one-line `?.Remove(quest) ?? false | worldQuestsCache.Remove(quest)`
            // parsed as `?? (false | ...)`, so it skipped the world list whenever a map list held the quest.
            var removed = worldQuestsCache.RemoveAll(q => q == quest) > 0;
            foreach (var quests in mapQuestsCache.Values)
                removed |= quests.RemoveAll(q => q == quest) > 0;
            if (quest != null) questMaps.Remove(quest);
            return removed;
        }

        /// <summary>
        /// Attempts to get the MapAsyncTimeComp cached for that quest
        /// </summary>
        /// <param name="quest">Quest to find MapAsyncTimeComp for</param>
        /// <returns>MapAsyncTimeComp for that quest or Null if not found</returns>
        public static AsyncTimeComp TryGetCachedQuestMap(Quest quest)
        {
            if (!Multiplayer.GameComp.asyncTime || quest == null) return null;
            return questMaps.TryGetValue(quest, out var questMap) ? questMap : null;
        }

        /// <summary>
        /// Vanilla's Quest.TicksUntilExpiry on a given clock: -1 without an expiry, else the ticks left, at least 0.
        /// </summary>
        /// <param name="expireTick">The quest's acceptanceExpireTick</param>
        /// <param name="ticks">The clock to judge it by</param>
        public static int UntilExpiry(int expireTick, int ticks) =>
            expireTick == -1 ? -1 : Math.Max(expireTick - ticks, 0);

        /// <summary>
        /// Moves the tick stamps generation sets (appearanceTick from Quest.MakeRaw, acceptanceExpireTick from QuestGen
        /// and QuestNode_SetTicksUntilAcceptanceExpiry, acceptanceTick from SetInitiallyAccepted for an auto-accepted
        /// quest) by the offset between the clock the quest ticks on and the generation clock. An unset stamp (-1) stays
        /// unset. A set stamp never goes below 0.
        /// </summary>
        /// <param name="quest">The quest QuestGen.Generate returned</param>
        /// <param name="offset">The clock the quest ticks on (its map's ticks, else the world ticks) minus the generation
        /// clock</param>
        public static void RebaseStamps(Quest quest, int offset)
        {
            if (offset == 0) return;
            quest.appearanceTick = Rebase(quest.appearanceTick, offset);
            quest.acceptanceTick = Rebase(quest.acceptanceTick, offset);
            quest.acceptanceExpireTick = Rebase(quest.acceptanceExpireTick, offset);
        }

        // A set stamp never goes below 0: a negative acceptanceTick reads as "not accepted", and -1 as "unset".
        // A stamp that would go below 0 is a tick before the clock it now sits on began: 0 is the nearest tick that exists.
        private static int Rebase(int stamp, int offset) => stamp < 0 ? stamp : Math.Max(0, stamp + offset);

        // Quest.cleanedUp and Quest.ended are private, saved fields (Scribe "cleanedUp", "ended"). Reading them does not touch a clock.
        private static readonly AccessTools.FieldRef<Quest, bool> QuestCleanedUp = AccessTools.FieldRefAccess<Quest, bool>("cleanedUp");
        private static readonly AccessTools.FieldRef<Quest, bool> QuestEnded = AccessTools.FieldRefAccess<Quest, bool>("ended");

        /// <summary>0.1.2 could leave an accepted quest's acceptanceTick at -2 or lower (a clock rebase went below 0), which
        /// reads as "not accepted". -1 is the unset value and stays. A quest that 0.1.2 already cleaned up (its first tick
        /// read the stamp as an expired offer and ran CleanupQuestParts, cleanedUp true) or ended is left as it is: writing 0
        /// would turn it back into an ongoing quest with cleaned-up parts. The guard reads only the quest's own saved flags,
        /// no clock. Runs at the start of the quest's own tick on every PC, never at load: a joiner would write it while
        /// the running clients, which never reload, kept the old value.</summary>
        public static void RepairStamps(Quest quest)
        {
            if (quest.acceptanceTick >= -1) return;
            if (QuestCleanedUp(quest) || QuestEnded(quest)) return;
            quest.acceptanceTick = 0;
        }

        /// <summary>
        /// The map context a quest patch opens for the quest's map: null when the quest has no map, or when that map's
        /// context is already the one in force (Multiplayer.MapContext, the ticking map or the command's map).
        /// QuestManager.Add sorts by TicksSinceAppeared and Quest.End runs CleanupQuestParts inside the tick of the map
        /// that generated or ends the quest. A second bracket there would re-seed Rand from the map's start-of-tick
        /// state in the middle of its tick, and it once left the map's clock in the world clock (the A219 WMD report).
        /// </summary>
        /// <param name="questMap">MapAsyncTimeComp cached for the quest, or null</param>
        /// <returns>The MapAsyncTimeComp whose PreContext the patch runs, or null for none</returns>
        public static AsyncTimeComp ContextToSwitchTo(AsyncTimeComp questMap)
        {
            if (questMap == null || Multiplayer.MapContext == questMap.map) return null;
            return questMap;
        }

        /// <summary>
        /// Determines if a quest has a MapAsyncTimeComp, if it does it will cache it to the mapQuestsCache otherwise to worldQuestsCache.
        /// A quest has one entry in one list: caching it again where it already is changes nothing.
        /// </summary>
        /// <param name="quest">Quest to Cache</param>
        /// <returns>MapAsyncTimeComp for that quest or Null if not found</returns>
        public static AsyncTimeComp CacheQuest(Quest quest)
        {
            if (!Multiplayer.GameComp.asyncTime || quest == null) return null;

            //Check if quest targets players map
            var mapAsyncTimeComp = TryGetQuestMap(quest);

            //if it does add it to the cache for that map, if it doesn't add it to the world quest list
            var quests = mapAsyncTimeComp != null ? MapQuests(mapAsyncTimeComp) : worldQuestsCache;

            // Generation caches a quest and accepting it caches it again. Each entry is one QuestTick per tick, so the
            // quest keeps its one entry, and its place in the tick order, when it already is in this list.
            if (!quests.Contains(quest) || Entries(quest) != 1)
            {
                TryRemoveCachedQuest(quest);
                quests.Add(quest);
            }

            // The quest now has its one entry, in this list.
            if (mapAsyncTimeComp != null)
                questMaps[quest] = mapAsyncTimeComp;
            else
                questMaps.Remove(quest);

            if (MpVersion.IsDebug)
            {
                if (mapAsyncTimeComp != null)
                    Log.Message($"Info: Found AsyncTimeMap: '{mapAsyncTimeComp.map.Parent.Label}' for Quest: '{quest.name}'");
                else
                    Log.Message($"Info: Could not find AsyncTimeMap for Quest: '{quest.name}'");
            }

            return mapAsyncTimeComp;
        }

        /// <summary>
        /// Caches the quest again where its parts now put it (a hand-off retargets the map parents), then puts the list
        /// that holds it back in quest manager order. A running client appends a quest, a client that loads caches in
        /// manager order, so the sort makes both tick the same quests in the same order. It reads the cache and the
        /// quest manager only, both synced.
        /// </summary>
        /// <param name="quest">The quest whose map parents changed</param>
        public static void RecacheInManagerOrder(Quest quest)
        {
            if (!Multiplayer.GameComp.asyncTime || quest == null) return;

            TryRemoveCachedQuest(quest);
            var questMap = CacheQuest(quest);
            var quests = questMap != null ? MapQuests(questMap) : worldQuestsCache;

            var sortedIds = QuestCacheOrder.Sorted(
                quests.Select(q => q.id).ToList(),
                Find.QuestManager.QuestsListForReading.Select(q => q.id).ToList());

            var byId = new Dictionary<int, Quest>();
            foreach (var q in quests)
                byId[q.id] = q;

            quests.Clear();
            foreach (var id in sortedIds)
                quests.Add(byId[id]);
        }

        /// <summary>
        /// Clears all cache for both mapQuestsCache and worldQuestsCache as they are static and requires manually clearing on load
        /// </summary>
        public static void Reset()
        {
            mapQuestsCache.Clear();
            worldQuestsCache.Clear();
            questMaps.Clear();
        }

        /// <summary>
        /// Runs QuestTick() on all quests cached for worldQuestsCache
        /// </summary>
        public static void TickWorldQuests()
        {
            TickQuests(worldQuestsCache);
        }

        /// <summary>
        /// Runs QuestTick() on all quests cached for a specific map
        /// </summary>
        /// <param name="mapAsyncTimeComp">Map to tick Quests for</param>
        public static void TickMapQuests(AsyncTimeComp mapAsyncTimeComp)
        {
            if (mapQuestsCache.TryGetValue(mapAsyncTimeComp, out var quests))
            {
                TickQuests(quests);
            }
        }

        /// <summary>
        /// Runs QuestTick() on all quests passed
        /// </summary>
        /// <param name="quests">Quests to run QuestTick() on</param>
        private static void TickQuests(IEnumerable<Quest> quests)
        {
            foreach (var quest in quests.ToList())
            {
                RepairStamps(quest);
                quest.QuestTick();
            }
        }

        /// <summary>
        /// Attempts to find the map the quest will target, via its Quest Parts. Filtering on the faction-free colony rule (MapRouting) in multifaction, on Map.IsPlayerHome otherwise, and then check if it contains a MapAsyncTimeComp
        /// </summary>
        /// <param name="quest">Quest to check Map Parts on</param>
        /// <returns>MapAsyncTimeComp for that quest or Null if not found</returns>
        private static AsyncTimeComp TryGetQuestMap(Quest quest)
        {
            //Really terrible way to determine if any quest parts have a map which also has an async time
            foreach (var part in quest.parts.Where(x => x != null && IsCheckedPart(x.GetType())))
            {
                if (part.GetType().GetField("mapParent")?.GetValue(part) is MapParent { Map: not null } mapParent)
                {
                    var mapAsyncTimeComp = IsQuestHome(mapParent.Map) ? mapParent.Map.AsyncTime() : null;
                    if (mapAsyncTimeComp != null) return mapAsyncTimeComp;
                }
            }

            return null;
        }

        /// <summary>
        /// HELD-a (design 6.3): whether a quest naming the map lives with it. In multifaction, a colony map with a
        /// routing owner: Map.IsPlayerHome answers for Faction.OfPlayer, which differs between the world tick, a
        /// colony's tick and Game.FinalizeInit, so a colony's quest could turn world-cached after a reload and tick
        /// while its colony is held. Keyed on ownership, not on hold: holding never moves a quest. Without multifaction
        /// there is one player faction, so Map.IsPlayerHome is already stable and stays.
        /// </summary>
        private static bool IsQuestHome(Map map) =>
            Multiplayer.GameComp.multifaction ? MapRouting.IsColonyMap(map) && MapRouting.OwnerOf(map) != null : map.IsPlayerHome;

        /// <summary>
        /// The quest list of a map, created on first use
        /// </summary>
        /// <param name="mapAsyncTimeComp">Map that will hold the quest</param>
        private static List<Quest> MapQuests(AsyncTimeComp mapAsyncTimeComp)
        {
            if (!mapQuestsCache.TryGetValue(mapAsyncTimeComp, out var quests))
                mapQuestsCache[mapAsyncTimeComp] = quests = new List<Quest>();
            return quests;
        }

        /// <summary>
        /// How many entries the quest has in the world list and all map lists together
        /// </summary>
        private static int Entries(Quest quest)
            => worldQuestsCache.Count(q => q == quest) + mapQuestsCache.Values.Sum(quests => quests.Count(q => q == quest));
    }
}

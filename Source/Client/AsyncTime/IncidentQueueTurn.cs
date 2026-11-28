using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using Multiplayer.Client.Comp;
using Multiplayer.Client.Factions;
using Multiplayer.Common;
using RimWorld;
using Verse;

namespace Multiplayer.Client.AsyncTime;

// A queued incident for a map runs in that map's own tick (the o1 J-report, section 4). Every faction's storyteller
// ticks in every map's tick and in the world's (AsyncTimeComp.Tick, FactionRepeater.StorytellerTickPatch), and the
// game's queue fires an entry in the first tick whose clock is past its fire tick (decompile 1.6.4871
// RimWorld/IncidentQueue.cs:59-90). In the dlc-day6 run colony B's StrangerInBlackJoin for map 1 fired in map 0's tick,
// so the pawn was generated on map 0's clock and random stream, 179,568 ticks ahead of map 1's.

/// <summary>
/// Passes over an entry whose target is another map, or any map in the world's tick, inside the game's loop. The entry
/// stays where it is in the list, so the queue keeps its order, and nothing about it changes: its fire tick, its tried
/// flag and its retry window wait for its own map's tick. A paused or held map does not tick, so its entries wait until
/// it runs again. World, caravan and untargeted entries are looked at in every tick, as before.
/// </summary>
[HarmonyPatch(typeof(IncidentQueue), nameof(IncidentQueue.IncidentQueueTick))]
static class IncidentQueueOwnMapTick
{
    // The game's loop reads each entry with queuedIncidents[num] into a local and steps with num--. After the read the
    // patch keeps a copy of the entry and asks Skips about it; a skipped entry goes straight to the step.
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
    {
        var codes = new List<CodeInstruction>(instructions);
        var getItem = AccessTools.PropertyGetter(typeof(List<QueuedIncident>), "Item");

        var reads = new List<int>();
        for (int i = 1; i + 1 < codes.Count; i++)
            if (codes[i].Calls(getItem) && codes[i + 1].IsStloc())
                reads.Add(i);

        var steps = new List<int>();
        if (reads.Count == 1 && codes[reads[0] - 1].IsLdloc())
        {
            var index = codes[reads[0] - 1];
            for (int i = 0; i + 3 < codes.Count; i++)
                if (codes[i].opcode == index.opcode && Equals(codes[i].operand, index.operand) &&
                    codes[i + 1].opcode == OpCodes.Ldc_I4_1 && codes[i + 2].opcode == OpCodes.Sub && codes[i + 3].IsStloc() &&
                    codes[i + 3].LocalIndex() == index.LocalIndex())
                    steps.Add(i);
        }

        if (reads.Count != 1 || steps.Count != 1)
        {
            Log.Error("Multiplayer: IncidentQueueOwnMapTick expects one entry read and one index step in " +
                      $"IncidentQueue.IncidentQueueTick, found {reads.Count} and {steps.Count}. Queued map incidents " +
                      "fire in any tick.");
            return codes;
        }

        var step = codes[steps[0]];
        if (step.labels.Count == 0)
            step.labels.Add(il.DefineLabel());

        var read = reads[0];
        codes.Insert(read + 1, new CodeInstruction(OpCodes.Dup));
        codes.InsertRange(read + 3, new[]
        {
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(IncidentQueueOwnMapTick), nameof(Skips))),
            new CodeInstruction(OpCodes.Brtrue, step.labels[0]),
        });

        return codes;
    }

    /// <summary>Whether this tick passes over the entry. Reads only the synced tick context and the entry.</summary>
    public static bool Skips(QueuedIncident entry)
    {
        if (Multiplayer.Client == null) return false;
        if (entry?.FiringIncident?.parms?.target is not Map map) return false;

        return !QueuedIncidentTurn.MayConsider(map.uniqueID, AsyncTimeComp.tickingMap?.uniqueID,
            AsyncWorldTimeComp.tickingWorld);
    }
}

/// <summary>
/// The rules a map entry meets when it is queued, in this order, with a client and a map target only. Callers compute
/// the fire tick from the TicksGame of the moment: GameComponent_Anomaly in the world's tick (decompile
/// GameComponent_Anomaly.cs:300, :500, :666), StorytellerComp_Triggered in the tick of the map where the pawn went down,
/// for Find.AnyPlayerHomeMap (StorytellerComp_Triggered.cs:26-33).
/// 1. N3: an entry for a map that is no longer in Find.Maps is dropped, since no tick is that map's own and it would
///    wait forever. A map enters Find.Maps before its generation steps run (MapGenerator.cs:146), so a map in
///    generation counts as present.
/// 2. N5: in a multifaction game an entry added to the spectator's queue for a map a real player owns goes to that
///    player's queue (QueuedIncidentTurn.RouteTo). The world's tick runs under the spectator, whose queue never runs,
///    so GameComponent_Anomaly's harbinger checks, void curiosity and level incidents never happened. The owner's Add
///    runs these rules again, so the move in step 3 happens there, once.
/// 3. The fire tick moves onto the target map's clock with the delay kept, since that clock is the only one the entry
///    is compared with. Inside the target map's own context nothing moves. The moved value is the saved fire tick, so
///    a join point carries it.
/// 4. N4: a harbinger tree or void curiosity entry that is due is dropped when the same queue holds an untried entry
///    of the same def for the same map that is due too (QueuedIncidentTurn.IsPileUp). A held or paused map does not
///    tick, and the world's checks for it piled up and fired together at its first tick after the hold.
/// Every step reads only synced state: the maps, their owners, the faction data and the clocks.
/// </summary>
[HarmonyPatch(typeof(IncidentQueue), nameof(IncidentQueue.Add), typeof(QueuedIncident))]
static class IncidentQueueAddOnMapClock
{
    static bool Prefix(IncidentQueue __instance, QueuedIncident qi, ref bool __result)
    {
        if (Multiplayer.Client == null) return true;
        if (qi?.FiringIncident?.parms?.target is not Map map) return true;

        if (!Find.Maps.Contains(map))
        {
            Log.Warning($"Multiplayer: dropped the queued incident {qi.FiringIncident.def?.defName} for map " +
                        $"{map.uniqueID}, which is gone");
            __result = false;
            return false;
        }

        if (IncidentQueues.RoutedFrom(__instance, map) is { } ownerQueue)
        {
            __result = ownerQueue.Add(qi);
            return false;
        }

        var time = map.AsyncTime();
        if (time == null) return true;

        qi.fireTick = QueuedIncidentTurn.OnTargetClock(qi.fireTick, Find.TickManager.TicksGame, time.mapTicks);

        if (IncidentQueues.PilesUp(__instance.queuedIncidents, qi, map, time.mapTicks))
        {
            __result = false;
            return false;
        }

        return true;
    }
}

/// <summary>
/// The incident queues of the game and the questions the queue rules ask about them. Every faction has its own
/// storyteller and queue (FactionWorldData), saved with the faction's world data.
/// </summary>
static class IncidentQueues
{
    /// <summary>
    /// Every queue once: each faction's in ascending faction id (the faction data is a SortedDictionary), then the
    /// installed storyteller's when no faction holds it.
    /// </summary>
    internal static List<IncidentQueue> All()
    {
        var queues = new List<IncidentQueue>();
        if (Multiplayer.game?.worldComp?.factionData is { } factionData)
            foreach (var data in factionData.Values)
                if (data?.storyteller?.incidentQueue is { } queue && !queues.Contains(queue))
                    queues.Add(queue);
        if (Find.Storyteller?.incidentQueue is { } installed && !queues.Contains(installed))
            queues.Add(installed);
        return queues;
    }

    /// <summary>The spectator's queue in a multifaction game, found by the spectator's id; else null.</summary>
    internal static IncidentQueue SpectatorsQueue()
    {
        var game = Multiplayer.game;
        if (game?.gameComp is not { multifaction: true }) return null;

        var spectator = game.worldComp?.spectatorFaction;
        var factionData = game.worldComp?.factionData;
        if (spectator == null || factionData == null) return null;

        return factionData.TryGetValue(spectator.loadID, out var data) ? data?.storyteller?.incidentQueue : null;
    }

    /// <summary>
    /// The queue that takes over an entry for the map from this one (QueuedIncidentTurn.RouteTo), or null. Only the
    /// spectator's queue hands entries on. It is recognised by reference to the spectator's own faction data, so
    /// nothing here depends on the faction data's order.
    /// On the one world tick at GameComponent_Anomaly.metalHellClosedTick + 60, GameComponentTick runs under the void
    /// node activator's faction (DisruptGoodwillForTheActivator), so Find.Storyteller is the activator's. A harbinger
    /// pick on that tick is added to the activator's queue and is not routed. It still fires in its map's own tick,
    /// since every faction's storyteller ticks in every map's tick.
    /// </summary>
    internal static IncidentQueue RoutedFrom(IncidentQueue queue, Map map)
    {
        var spectatorsQueue = SpectatorsQueue();
        if (spectatorsQueue == null || spectatorsQueue != queue) return null;

        var worldComp = Multiplayer.game.worldComp;
        var spectatorId = worldComp.spectatorFaction.loadID;
        var to = QueuedIncidentTurn.RouteTo(spectatorId, spectatorId, MapRouting.OwnerOf(map)?.loadID);
        if (to == null || !worldComp.factionData.TryGetValue(to.Value, out var owner)) return null;

        var ownerQueue = owner?.storyteller?.incidentQueue;
        return ownerQueue != null && ownerQueue != queue ? ownerQueue : null;
    }

    /// <summary>
    /// Whether the entry piles up on one of the waiting entries (QueuedIncidentTurn.MayPileUp and IsPileUp): the same
    /// def, the same map, both due on the map's clock, the waiting one untried.
    /// </summary>
    internal static bool PilesUp(IEnumerable<QueuedIncident> waiting, QueuedIncident entry, Map map, int mapClock)
    {
        var def = entry.FiringIncident.def;
        if (!QueuedIncidentTurn.MayPileUp(def?.defName)) return false;

        foreach (var other in waiting)
            if (other != null && other != entry && other.FiringIncident is { } fi && fi.def == def &&
                fi.parms?.target == map &&
                QueuedIncidentTurn.IsPileUp(other.FireTick, other.TriedToFire, entry.FireTick, mapClock))
                return true;

        return false;
    }
}

/// <summary>
/// GameComponent_Anomaly queues a harbinger tree check for Find.AnyPlayerHomeMap in the world's tick (decompile
/// GameComponent_Anomaly.cs:659-667). Under the spectator that is always the first colony map in Find.Maps, so in a game
/// with several colonies one colony would get every check. The check now takes the colonies in turn: the real player
/// factions that own a colony map that is not held, in ascending faction id, each with its lowest map id, from the
/// saved cursor MultiplayerGameComp.incidentRouteCursor. With no such colony, or outside a multifaction game, it takes
/// the game's Find.AnyPlayerHomeMap. The entry then lands in the spectator's queue and the Add rules hand it to the
/// colony's owner.
/// </summary>
[HarmonyPatch(typeof(GameComponent_Anomaly), nameof(GameComponent_Anomaly.TrySpawnHarbingerTrees))]
static class HarbingerTreeColony
{
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var codes = new List<CodeInstruction>(instructions);
        var homeMap = AccessTools.PropertyGetter(typeof(Find), nameof(Find.AnyPlayerHomeMap));

        var reads = new List<CodeInstruction>();
        foreach (var code in codes)
            if (code.Calls(homeMap))
                reads.Add(code);

        if (reads.Count != 1)
        {
            Log.Error("Multiplayer: HarbingerTreeColony expects one Find.AnyPlayerHomeMap read in " +
                      $"GameComponent_Anomaly.TrySpawnHarbingerTrees, found {reads.Count}. The world's harbinger " +
                      "checks keep the game's map.");
            return codes;
        }

        // A static call in place of a static call: the stack and the instruction's labels stay as they were
        reads[0].opcode = OpCodes.Call;
        reads[0].operand = AccessTools.Method(typeof(HarbingerTreeColony), nameof(Pick));
        return codes;
    }

    /// <summary>
    /// The map the world's harbinger check targets. It reads only synced state (the maps, the factions of their
    /// parents, the world's held maps and the saved cursor) and moves the cursor only here, in the world's tick, so
    /// every client and a joiner from a join point pick the same map.
    /// </summary>
    public static Map Pick()
    {
        var comp = Multiplayer.Client == null ? null : Multiplayer.game?.gameComp;
        if (comp == null || !comp.multifaction) return Find.AnyPlayerHomeMap;

        var colonies = new List<(int FactionId, int MapId)>();
        foreach (var faction in PlayerFactions.AllReal())
            foreach (var map in Find.Maps)
                if (MapRouting.IsHomeOf(map, faction) && !HeldMaps.IsHeld(map))
                    colonies.Add((faction.loadID, map.uniqueID));

        var roster = QueuedIncidentTurn.ColonyRoster(colonies);
        var index = QueuedIncidentTurn.NextColonyIndex(comp.incidentRouteCursor, roster.Count);
        if (index < 0) return Find.AnyPlayerHomeMap;

        comp.incidentRouteCursor = index + 1;
        foreach (var map in Find.Maps)
            if (map.uniqueID == roster[index].MapId)
                return map;
        return Find.AnyPlayerHomeMap;
    }
}

/// <summary>
/// Brings the queues of an older save up to the current rules, once per save (the saved marker
/// MultiplayerGameComp.incidentQueueClocks). Every client loads the same data and changes the same entries, and the
/// marker stops a second change, so a join point taken later is loaded as it was saved.
/// Marker 0, a save from before the own map tick rule (protocol 5708 and earlier): its map entries' fire ticks count on
/// the clock that queued them, often the world's or another map's. Under the old rule an entry fired in the first tick
/// of any clock past its fire tick, which after a load is the fastest clock. The load moves each map entry onto its
/// map's clock with the same distance to that fastest clock: an entry that was due is due at its map's next tick, a
/// waiting one keeps its remaining wait, and a tried entry keeps the rest of its retry window. The list keeps its order.
/// Marker 1, a save of 0.1.0: in a multifaction game the spectator's queue holds the world's entries for colony maps,
/// which never ran (up to one harbinger check every 6 to 18 hours of the world). The load drops the ones the Add rules
/// would now hand to the map's owner and keeps those for a map without an owner, as the Add rules do. Then each queue
/// keeps the first due harbinger tree or void curiosity entry per map and drops the later ones that pile up on it.
/// </summary>
[HarmonyPatch(typeof(Game), nameof(Game.LoadGame))]
static class IncidentQueueOldSaveClocks
{
    static void Postfix()
    {
        if (Multiplayer.Client == null) return;

        var gameComp = Multiplayer.game?.gameComp;
        if (gameComp == null || gameComp.incidentQueueClocks >= MultiplayerGameComp.IncidentQueueClocksNow) return;
        var saved = gameComp.incidentQueueClocks;
        gameComp.incidentQueueClocks = MultiplayerGameComp.IncidentQueueClocksNow;

        var queues = IncidentQueues.All();
        if (saved < 1)
            MoveOntoMapClocks(queues);
        if (saved < 2)
        {
            DropTheSpectatorsColonyEntries();
            DropPileUps(queues);
        }
    }

    static void MoveOntoMapClocks(List<IncidentQueue> queues)
    {
        var fastest = Multiplayer.game.asyncWorldTimeComp?.worldTicks ?? Find.TickManager.TicksGame;
        foreach (var map in Find.Maps)
            if (map.AsyncTime() is { } time && time.mapTicks > fastest)
                fastest = time.mapTicks;

        var moved = 0;
        foreach (var queue in queues)
            foreach (var entry in queue.queuedIncidents)
            {
                if (entry?.FiringIncident?.parms?.target is not Map map || map.AsyncTime() is not { } time) continue;

                entry.fireTick = QueuedIncidentTurn.OnTargetClock(entry.fireTick, fastest, time.mapTicks);
                moved++;
            }

        if (moved > 0)
            Log.Message($"Multiplayer: moved {moved} queued map incidents of an older save onto their maps' clocks");
    }

    static void DropTheSpectatorsColonyEntries()
    {
        var queue = IncidentQueues.SpectatorsQueue();
        if (queue == null) return;

        var dropped = queue.queuedIncidents.RemoveAll(entry =>
            entry?.FiringIncident?.parms?.target is Map map && IncidentQueues.RoutedFrom(queue, map) != null);

        if (dropped > 0)
            Log.Message($"Multiplayer: dropped {dropped} map incidents that waited in the spectator's queue of an older save");
    }

    static void DropPileUps(List<IncidentQueue> queues)
    {
        var dropped = 0;
        foreach (var queue in queues)
        {
            var kept = new List<QueuedIncident>();
            var droppedHere = 0;
            foreach (var entry in queue.queuedIncidents)
            {
                if (entry?.FiringIncident?.parms?.target is Map map && map.AsyncTime() is { } time &&
                    IncidentQueues.PilesUp(kept, entry, map, time.mapTicks))
                    droppedHere++;
                else
                    kept.Add(entry);
            }

            if (droppedHere == 0) continue;
            queue.queuedIncidents.Clear();
            queue.queuedIncidents.AddRange(kept);
            dropped += droppedHere;
        }

        if (dropped > 0)
            Log.Message($"Multiplayer: dropped {dropped} repeated map incidents of an older save");
    }
}

/// <summary>
/// N2: the game's Notify_MapRemoved removes with x.FiringIncident.parms.target == map (decompile
/// RimWorld/IncidentQueue.cs:92-95), which throws on an entry without parms (Add(def, fireTick) allows parms = null),
/// and the queue then kept every entry for the removed map. The removal now reads the target null-safely, in one
/// RemoveAll that never throws, so the list is changed in one step. An entry without parms stays.
/// </summary>
[HarmonyPatch(typeof(IncidentQueue), nameof(IncidentQueue.Notify_MapRemoved))]
static class IncidentQueueMapRemovedSafely
{
    static bool Prefix(IncidentQueue __instance, Map map)
    {
        if (Multiplayer.Client == null) return true;

        __instance.queuedIncidents.RemoveAll(x => x?.FiringIncident?.parms?.target == map);
        return false;
    }
}

/// <summary>
/// MapDeiniter tells only Find.Storyteller's queue that a map is gone (decompile Verse/MapDeiniter.cs:129). Each faction
/// has its own storyteller and queue (FactionWorldData), and an entry for a removed map would wait in the others for a
/// tick that never comes. This tells every other queue, in ascending faction id. Their own calls reach the postfix on a
/// queue other than the installed one and pass through. The removal itself cannot throw (IncidentQueueMapRemovedSafely),
/// so every queue is told.
/// </summary>
[HarmonyPatch(typeof(IncidentQueue), nameof(IncidentQueue.Notify_MapRemoved))]
static class IncidentQueueMapRemovedEverywhere
{
    static void Postfix(IncidentQueue __instance, Map map)
    {
        if (Multiplayer.Client == null || __instance != Find.Storyteller?.incidentQueue) return;

        foreach (var queue in IncidentQueues.All())
            if (queue != __instance)
                queue.Notify_MapRemoved(map);
    }
}

using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using Multiplayer.Client.Comp;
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
/// Moves a map entry's fire tick onto its map's clock when it is queued. Callers compute the fire tick from the TicksGame
/// of the moment: GameComponent_Anomaly in the world's tick (decompile GameComponent_Anomaly.cs:300, :500, :666),
/// StorytellerComp_Triggered in the tick of the map where the pawn went down, for Find.AnyPlayerHomeMap
/// (StorytellerComp_Triggered.cs:26-33). The delay is kept and counts on the target map's clock, which is the only
/// clock the entry is now compared with. Inside the target map's own context nothing moves. The moved value is the
/// saved fire tick, so a join point carries it.
/// </summary>
[HarmonyPatch(typeof(IncidentQueue), nameof(IncidentQueue.Add), typeof(QueuedIncident))]
static class IncidentQueueAddOnMapClock
{
    static void Prefix(QueuedIncident qi)
    {
        if (Multiplayer.Client == null) return;
        if (qi?.FiringIncident?.parms?.target is not Map map) return;

        var time = map.AsyncTime();
        if (time == null) return;

        qi.fireTick = QueuedIncidentTurn.OnTargetClock(qi.fireTick, Find.TickManager.TicksGame, time.mapTicks);
    }
}

/// <summary>
/// A save from before the own map tick rule (protocol 5708 and earlier) holds map entries whose fire ticks count on the
/// clock that queued them, often the world's or another map's. Under the old rule an entry fired in the first tick of
/// any clock past its fire tick, which after a load is the fastest clock. The load moves each map entry onto its map's
/// clock with the same distance to that fastest clock: an entry that was due is due at its map's next tick, a waiting
/// one keeps its remaining wait, and a tried entry keeps the rest of its retry window. The list keeps its order. Every
/// client loads the same data and moves the same entries, and the saved marker stops a second move, so a join point
/// taken later is loaded as it was saved.
/// </summary>
[HarmonyPatch(typeof(Game), nameof(Game.LoadGame))]
static class IncidentQueueOldSaveClocks
{
    static void Postfix()
    {
        if (Multiplayer.Client == null) return;

        var gameComp = Multiplayer.game?.gameComp;
        if (gameComp == null || gameComp.incidentQueueClocks >= MultiplayerGameComp.IncidentQueueClocksNow) return;
        gameComp.incidentQueueClocks = MultiplayerGameComp.IncidentQueueClocksNow;

        var fastest = Multiplayer.game.asyncWorldTimeComp?.worldTicks ?? Find.TickManager.TicksGame;
        foreach (var map in Find.Maps)
            if (map.AsyncTime() is { } time && time.mapTicks > fastest)
                fastest = time.mapTicks;

        var queues = new List<IncidentQueue>();
        if (Multiplayer.game.worldComp?.factionData is { } factionData)
            foreach (var data in factionData.Values)
                if (data?.storyteller?.incidentQueue is { } queue && !queues.Contains(queue))
                    queues.Add(queue);
        if (Find.Storyteller?.incidentQueue is { } installed && !queues.Contains(installed))
            queues.Add(installed);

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
}

/// <summary>
/// MapDeiniter tells only Find.Storyteller's queue that a map is gone (decompile Verse/MapDeiniter.cs:129). Each faction
/// has its own storyteller and queue (FactionWorldData), and an entry for a removed map would wait in the others for a
/// tick that never comes. This tells every other faction's queue, in the faction data's order. Their own calls reach
/// the postfix on a queue other than the installed one and pass through.
/// </summary>
[HarmonyPatch(typeof(IncidentQueue), nameof(IncidentQueue.Notify_MapRemoved))]
static class IncidentQueueMapRemovedEverywhere
{
    static void Postfix(IncidentQueue __instance, Map map)
    {
        if (Multiplayer.Client == null || __instance != Find.Storyteller?.incidentQueue) return;

        var factionData = Multiplayer.game?.worldComp?.factionData;
        if (factionData == null) return;

        foreach (var data in factionData.Values)
        {
            var queue = data?.storyteller?.incidentQueue;
            if (queue == null || queue == __instance) continue;

            // The game's predicate throws on an entry without parms; one such queue must not keep the others' entries
            try
            {
                queue.Notify_MapRemoved(map);
            }
            catch (System.Exception e)
            {
                Log.Error($"Multiplayer: could not remove the queued incidents of map {map?.uniqueID} from faction " +
                          $"{data.factionId}'s queue: {e}");
            }
        }
    }
}

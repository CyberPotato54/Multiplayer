using Multiplayer.API;
using RimWorld;
using Verse;

namespace Multiplayer.Client.AsyncTime;

/// <summary>
/// The synced path of the harness verb queue-incident (docs/harness.md, rows R-INCIDENT-OWNTICK and R-INCIDENT-HELD):
/// it queues an incident for a map in one faction's queue, as the game's own callers do (FactionDialogMaker, the
/// psychic ritual toils). The game has no debug action that queues an incident, and a local Add on one PC desyncs, so
/// this is a debug-only synced method: the server drops it unless the sender may use dev mode, and every client queues
/// the same entry. It takes ids and no Map, so it travels as a world command and runs in AsyncWorldTimeComp.ExecuteCmd
/// on every client. TicksGame is the world's clock there, and IncidentQueueAddOnMapClock moves the fire tick onto the
/// map's clock with the delay kept. The parms are forced, so the fire does not hang on the storyteller's settings.
/// </summary>
public static class QueuedIncidentDebug
{
    /// <summary>The longest delay the method takes: ten days. The harness driver refuses a longer one with the same
    /// number (DlcChecks.MaxQueueDelay; a test holds them equal), so TicksGame + delay cannot overflow.</summary>
    public const int MaxDelayTicks = 600000;

    [SyncMethod(debugOnly = true)]
    public static void QueueIncident(int factionId, int mapId, int delayTicks, IncidentDef def)
    {
        if (def == null || delayTicks < 0 || delayTicks > MaxDelayTicks) return;

        IncidentQueue queue = null;
        if (Multiplayer.WorldComp?.factionData != null &&
            Multiplayer.WorldComp.factionData.TryGetValue(factionId, out var data))
            queue = data?.storyteller?.incidentQueue;

        Map map = null;
        foreach (var m in Find.Maps)
            if (m.uniqueID == mapId)
                map = m;

        if (queue == null || map == null)
        {
            Log.Warning($"Multiplayer: queue incident {def.defName} found no queue of faction {factionId} or no map {mapId}");
            return;
        }

        var parms = StorytellerUtility.DefaultParmsNow(def.category, map);
        parms.forced = true;
        queue.Add(def, Find.TickManager.TicksGame + delayTicks, parms);
    }
}

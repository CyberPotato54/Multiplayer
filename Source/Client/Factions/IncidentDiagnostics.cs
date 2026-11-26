#nullable enable
using System;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// Read-only diagnostics for the multifaction incident rules: a local tally of the incidents this client saw and
/// which faction each one belonged to. Nothing here is saved, sent or read by the simulation.
/// </summary>
public static class IncidentDiagnostics
{
    private static IncidentTally tally = new();
    // Weak, so an ended session (its data snapshot and packet logs) is not kept alive through single player.
    private static System.WeakReference<MultiplayerSession>? tallySession;

    public static IncidentTally Tally
    {
        get
        {
            var session = Multiplayer.session;
            MultiplayerSession? held = null;
            tallySession?.TryGetTarget(out held);

            if (!ReferenceEquals(held, session))
            {
                tally = new IncidentTally();
                tallySession = session == null ? null : new System.WeakReference<MultiplayerSession>(session);
            }

            return tally;
        }
    }

    internal static bool Active => Multiplayer.Client != null && Multiplayer.game != null;

    internal static void Record(IncidentStage stage, IncidentDef? def, IncidentParms? parms)
    {
        var kind = IncidentTargetKind.None;
        Faction? owner = null;
        switch (parms?.target)
        {
            case Map map:
                kind = IncidentTargetKind.Map;
                owner = MapRouting.OwnerOf(map);
                break;
            case Caravan caravan:
                kind = IncidentTargetKind.Caravan;
                owner = PlayerFactions.IsReal(caravan.Faction) ? caravan.Faction : null;
                break;
            case World:
                kind = IncidentTargetKind.World;
                break;
        }

        var context = Faction.OfPlayer;
        var spectator = Multiplayer.game.worldComp?.spectatorFaction;
        var key = new IncidentKey(
            stage,
            def?.defName ?? "unknown",
            kind,
            IncidentTally.RelationOf(owner?.loadID, context?.loadID ?? -1, spectator?.loadID ?? -1),
            IncidentTally.KindOf(Multiplayer.ExecutingCmds, Multiplayer.Ticking));

        var line = Tally.Count(key, owner?.Name, context?.Name, TickPatch.Timer);
        if (line != null) Log.Message(line);
    }

    internal static void RecordStorytellerTick(Storyteller storyteller)
    {
        var tickable = IncidentTally.TickableOf(AsyncTimeComp.tickingMap?.uniqueID, AsyncWorldTimeComp.tickingWorld);

        var factionId = Faction.OfPlayer.loadID;
        var data = Multiplayer.WorldComp?.factionData;
        if (data != null)
            foreach (var (id, d) in data)
                if (ReferenceEquals(d.storyteller, storyteller))
                {
                    factionId = id;
                    break;
                }

        var name = Find.FactionManager.GetById(factionId)?.Name;
        var line = Tally.CountStorytellerTick(tickable, factionId, name, TickPatch.Timer);
        if (line != null) Log.Message(line);
    }
}

[HarmonyPatch(typeof(IncidentWorker), nameof(IncidentWorker.TryExecute))]
static class IncidentTryExecuteDiagnostics
{
    static void Postfix(IncidentWorker __instance, IncidentParms parms, bool __runOriginal)
    {
        if (!__runOriginal || !IncidentDiagnostics.Active) return;
        try
        {
            IncidentDiagnostics.Record(IncidentStage.Executed, __instance.def, parms);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Incident diagnostics failed: {e}", 0x4D460101);
        }
    }
}

[HarmonyPatch(typeof(Storyteller), nameof(Storyteller.TryFire))]
static class StorytellerTryFireDiagnostics
{
    static void Postfix(FiringIncident fi, bool __runOriginal)
    {
        if (!__runOriginal || !IncidentDiagnostics.Active) return;
        try
        {
            IncidentDiagnostics.Record(IncidentStage.Tried, fi.def, fi.parms);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Incident diagnostics failed: {e}", 0x4D460101);
        }
    }
}

[HarmonyPatch(typeof(IncidentQueue), nameof(IncidentQueue.Add), typeof(QueuedIncident))]
static class IncidentQueueAddDiagnostics
{
    static void Postfix(QueuedIncident qi, bool __runOriginal)
    {
        if (!__runOriginal || !IncidentDiagnostics.Active) return;
        try
        {
            IncidentDiagnostics.Record(IncidentStage.Queued, qi.FiringIncident.def, qi.FiringIncident.parms);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Incident diagnostics failed: {e}", 0x4D460101);
        }
    }
}

[HarmonyPatch(typeof(Storyteller), nameof(Storyteller.StorytellerTick))]
static class StorytellerTickDiagnostics
{
    static void Postfix(Storyteller __instance, bool __runOriginal)
    {
        if (!__runOriginal || !IncidentDiagnostics.Active) return;
        try
        {
            IncidentDiagnostics.RecordStorytellerTick(__instance);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Incident diagnostics failed: {e}", 0x4D460101);
        }
    }
}

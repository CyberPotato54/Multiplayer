using Multiplayer.Client.Util;
using Multiplayer.Common;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// Thin client glue for the auto catch-up and the join point issued during a catch-up. Every decision is
/// <see cref="CatchUpPolicy"/>'s.
/// </summary>
public static class AutoCatchUp
{
    private static float? canceledAt;

    // A catch-up is the simulation to tickUntil that Escape can leave: the red indicator's and this class's.
    private static bool InCatchUp => TickPatch.simulating is { targetIsTickUntil: true, canEsc: true };

    private static bool OnStandalone => Multiplayer.session?.ConnectedToStandaloneServer == true;

    public static void OnFrame(int ticksBehind)
    {
        // The issuer leaves its catch-up at CreateJoinPoint and the upload decision reads TickPatch.Simulating later,
        // inside the queued long event, so no catch-up may start while one is queued.
        if (LongEventHandler.eventQueue.Count > 0) return;

        if (!CatchUpPolicy.ShouldStart(OnStandalone, Multiplayer.IsReplay, TickPatch.Simulating, ticksBehind,
                Time.realtimeSinceStartup, canceledAt))
            return;

        MpLog.Log($"Multiplayer: catching up by itself, {ticksBehind} ticks behind");
        TickPatch.SetSimulation(toTickUntil: true, canEsc: true);
    }

    public static void NoteEscape() => canceledAt = Time.realtimeSinceStartup;

    public static void BeforeWorldCommand(ScheduledCommand cmd)
    {
        if (cmd.type != CommandType.CreateJoinPoint) return;
        if (!CatchUpPolicy.LeaveForJoinPoint(OnStandalone, Multiplayer.IsReplay, cmd.IsIssuedBySelf(), InCatchUp))
            return;

        MpLog.Log("Multiplayer: left the catch-up to make the join point issued to this client");
        TickPatch.ClearSimulating();
    }
}

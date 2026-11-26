using System.Linq;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.AsyncTime;

/// <summary>
/// Thin client glue that reports the colony's maps to a standalone server as claimed. Every decision is
/// <see cref="MapClaimTracker"/>'s.
/// </summary>
public static class MapClaimReporter
{
    // Weak, so an ended session (its data snapshot and packet logs) is not kept alive through single player.
    private static System.WeakReference<MultiplayerSession> trackerSession;
    private static MapClaimTracker tracker = new();

    public static void OnFrame()
    {
        var session = Multiplayer.session;
        if (session == null || Multiplayer.Client == null) return;
        if (LongEventHandler.eventQueue.Count > 0 || Multiplayer.IsReplay) return;

        // A new session makes a new tracker, so every join reports again.
        MultiplayerSession held = null;
        trackerSession?.TryGetTarget(out held);
        if (!ReferenceEquals(held, session))
        {
            trackerSession = new System.WeakReference<MultiplayerSession>(session);
            tracker = new MapClaimTracker();
        }

        // Most frames stop here, before anything is built.
        if (!tracker.IsDue(Time.realtimeSinceStartup, session.ConnectedToStandaloneServer)) return;

        var faction = Multiplayer.RealPlayerFaction;
        if (faction == null || faction == Multiplayer.WorldComp.spectatorFaction) return;

        var owned = Find.Maps.Where(m => m.ParentFaction == faction).Select(m => m.uniqueID);
        var due = tracker.Due(Time.realtimeSinceStartup, session.ConnectedToStandaloneServer, faction.loadID,
            faction == Multiplayer.WorldComp.spectatorFaction, owned);

        foreach (var id in due)
            Multiplayer.Client.Send(ClientChatPacket.Create(MapClaimTracker.Command(id)));
    }
}

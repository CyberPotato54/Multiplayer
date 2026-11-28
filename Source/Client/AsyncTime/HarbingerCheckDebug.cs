using Multiplayer.API;
using Verse;

namespace Multiplayer.Client.AsyncTime;

/// <summary>
/// The synced path of the harness verb harbinger-check (docs/harness.md, row R-INCIDENT-ROUTE): it makes the world's
/// next tick run GameComponent_Anomaly's harbinger tree check, which otherwise comes every 6 to 18 hours of the world.
/// It only moves the check's tick. The check itself then runs in the world's own tick under the spectator, as in play,
/// so the row sees the same picker and the same queue as a natural check. It takes no argument, so it travels as a
/// world command and runs on every client; it is debug only, so the server drops it unless the sender may use dev mode.
/// It lives in the harness commit, so a control build without the routing keeps it.
/// </summary>
public static class HarbingerCheckDebug
{
    [SyncMethod(debugOnly = true)]
    public static void CheckNow()
    {
        var anomaly = Find.Anomaly;
        if (anomaly == null) return;

        // GameComponentTick checks when TicksGame > nextHarbingerTreeCheckTick (decompile GameComponent_Anomaly.cs:281)
        anomaly.nextHarbingerTreeCheckTick = Find.TickManager.TicksGame - 1;
    }
}

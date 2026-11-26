using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// The server's autosave on a standalone server (item 8a): every [history] autosaveMinutes of the shared clock it
/// starts a join point with the cause "autosave". The count runs from the last completed join point of any cause, and
/// before the first one from the tick the server loaded. EverySecond calls OnSecond, which reads the setting each time,
/// so a reload changes it. The join point goes past JoinPointRequestLimiter, so it starts no player's request window,
/// and the server picks the issuer as it does for a request. When no player may issue it, the next second tries again.
/// No autosave starts while a colony is leaving (item 4 part 3), so it cannot store that colony unpaused.
/// </summary>
public sealed class ServerAutosave
{
    public const int TicksPerMinute = 3600;
    public const int MaxMinutes = 120;

    private readonly MultiplayerServer server;
    private readonly int loadedTick;

    /// Made after the load, so the server's timer is the loaded tick.
    public ServerAutosave(MultiplayerServer server)
    {
        this.server = server;
        loadedTick = server.gameTimer;
    }

    /// The tick the interval counts from: the last completed join point, else the loaded tick.
    public int CountsFrom =>
        server.worldData.lastJoinPointAtTick >= 0 ? server.worldData.lastJoinPointAtTick : loadedTick;

    public void OnSecond()
    {
        var minutes = HistorySettings.Of(server).History.AutosaveMinutes;
        if (minutes <= 0 || server.BootstrapMode) return;

        var world = server.worldData;
        if (world.CreatingJoinPoint || !server.PlayingIngamePlayers.Any() || server.offlinePolicy?.AnyLeaving == true)
            return;
        if (server.gameTimer - CountsFrom < minutes * TicksPerMinute) return;

        world.TryStartJoinPointCreation(sourcePlayer: null, cause: JoinPointCauses.Autosave);
    }
}

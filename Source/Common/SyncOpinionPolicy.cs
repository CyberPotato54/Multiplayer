namespace Multiplayer.Common;

public static class SyncOpinionPolicy
{
    /// <summary>A client finishes its sync window at the end of every timer tick that is a multiple of this.</summary>
    public const int WindowTicks = 30;

    /// <summary>
    /// Whether a client sends its finished sync opinion to the server. A standalone server needs every client's
    /// opinions to pick a reference, so a client connected to one always sends. In a hosted game only the host and the
    /// arbiter send. Nobody sends while simulating (catching up), as that opinion is not comparable.
    /// </summary>
    public static bool ShouldSend(bool simulating, bool hosting, bool arbiter, bool connectedToStandalone) =>
        !simulating && (hosting || arbiter || connectedToStandalone);

    /// <summary>
    /// Whether the boundary check at the end of a timer tick finishes the window that began at
    /// <paramref name="startTick"/>. A window that began at this same timer value stays open until the next boundary.
    /// Such a window begins with the tick after a load (a join point or a join on a multiple of 30) or with the first
    /// command or tick after an idle stretch. Finished at once, it was followed by a second window with the same
    /// start tick whenever something more was recorded before the timer moved on: the visit link census, on a
    /// multiple of 60 (A197). A start tick is all that names a window, on the clients and on a standalone server.
    /// </summary>
    public static bool ClosesAtBoundary(int startTick, int timer) => timer % WindowTicks == 0 && startTick != timer;

    /// <summary>
    /// Whether a client finishes the window in building before the reload of a join point at this timer value. The
    /// reload starts the windows over: every client that runs the join point, and every player who joins from it,
    /// begins a window with the tick after the load. A window that began at an earlier timer value ends here, where
    /// all clients that run the join point hold the same entries in it. Before, the reload dropped it and its ticks
    /// were never checked. A window that began at this timer value holds only the commands of this value that ran
    /// before the reload, and it is still dropped: finished, it would share its start tick with the window the load
    /// opens, and kept open, it would differ from the window of a player who loads the join point.
    /// </summary>
    public static bool ClosesBeforeJoinPoint(int startTick, int timer) => startTick < timer;
}

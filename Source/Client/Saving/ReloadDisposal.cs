using System;
using Multiplayer.Common;
using Verse;

namespace Multiplayer.Client.Saving;

/// <summary>
/// Disposes the current game before a reload path clears its maps and world (ReloadDisposePolicy), always on the main
/// thread. SaveLoad.LoadInMainThread and ConvertToSp call DisposeCurrentGame inside their synchronous long events. The
/// paths that clear the game in an asynchronous long event, on a worker thread, call QueueDisposeCurrentGame right before
/// they queue that event.
/// </summary>
public static class ReloadDisposal
{
    private static readonly ReloadDisposeGuard<Game> guard = new();

    public static void DisposeCurrentGame(string site)
    {
        var game = Current.Game;
        switch (guard.Decide(game, UnityData.IsInMainThread))
        {
            case ReloadDisposePolicy.Decision.Dispose:
                try
                {
                    game.Dispose();
                }
                catch (Exception e)
                {
                    // A failed dispose only leaks what it did not free. The reload goes on.
                    Log.Error($"Multiplayer: disposing the game before a reload ({site}) failed: {e}");
                }
                break;
            case ReloadDisposePolicy.Decision.NotOnMainThread:
                Log.Error($"Multiplayer: {site} did not dispose the game before a reload: Game.Dispose only works on the main thread");
                break;
        }
    }

    /// <summary>
    /// For a path that clears the game in an asynchronous long event: call it right before queueing that event. When a
    /// game exists, it queues a synchronous long event, without text or window, that disposes the current game on the
    /// main thread when it runs. The dispose then waits for a long event that is current but has not run yet (a
    /// synchronous event waits one frame to be displayed; a join point's save and reload is one), so that event never
    /// saves or reloads a disposed game, and it never runs under an asynchronous event's worker thread. The event that
    /// clears the game becomes current in the same frame as the dispose, so no frame updates or draws the disposed game.
    /// Without a game nothing is queued, and the path runs as it did before the dispose existed. The event is one of the
    /// SceneChangeEvents, so OnMainThread.Update handles no packets while it is current.
    /// </summary>
    public static void QueueDisposeCurrentGame(string site)
    {
        if (Current.Game == null) return;
        SceneChangeEvents.Queue(() => DisposeCurrentGame(site), null, hidden: true);
    }
}

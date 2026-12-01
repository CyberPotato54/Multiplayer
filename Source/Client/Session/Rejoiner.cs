using System;
using Multiplayer.Client.Saving;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Verse;
using Verse.Profile;

namespace Multiplayer.Client;

public static class Rejoiner
{
    public static void ReturnToEntry(Action onFinished)
    {
        LongEventHandler.ClearQueuedEvents();
        // As in vanilla's GenScene.GoToMainMenu, the game is disposed on the main thread before the long event below
        // clears it on a worker thread, where Game.Dispose would throw. The dispose is queued in front of that event:
        // ClearQueuedEvents leaves a current event in place, and a synchronous one that has not run yet (a join point
        // waiting to be displayed) must still find the game intact.
        ReloadDisposal.QueueDisposeCurrentGame(nameof(ReturnToEntry));
        LongEventHandler.QueueLongEvent(() =>
        {
            MemoryUtility.ClearAllMapsAndWorld();
            Current.Game = null;

            LongEventHandler.ExecuteWhenFinished(() =>
            {
                MpUI.ClearWindowStack();
                onFinished?.Invoke();
            });
        }, "Entry", "LoadingLongEvent", true, null, false);
    }

    public static void DoRejoin()
    {
        // The view is read while the game still exists; the return to the entry disposes it.
        ViewRecallClient.Capture();

        Multiplayer.Client.Send(Packets.Client_RequestRejoin);

        Multiplayer.Client.ChangeState(ConnectionStateEnum.ClientLoading);
        Multiplayer.Client.Lenient = true;

        Multiplayer.session.desynced = false;

        Log.Message("Multiplayer: rejoining");

        ReturnToEntry(() => Find.WindowStack.Add(new RejoiningWindow()));
    }
}

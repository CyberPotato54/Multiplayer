using System;
using System.Collections.Generic;
using Multiplayer.Client.DebugUi;
using Multiplayer.Client.Desyncs;
using Multiplayer.Client.Networking;
using Multiplayer.Client.Saving;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using UnityEngine;
using Verse;
using Verse.Steam;

namespace Multiplayer.Client
{
    public class OnMainThread : MonoBehaviour
    {
        private static ActionQueue queue = new();
        private static List<(Action action, float atTime)> scheduled = new();

        public void Update()
        {
            // Changing scene, or about to (SceneChangeEvents)
            if (LongEventHandler.currentEvent is { levelToLoad: not null } || SceneChangeEvents.IsCurrent)
                return;

            MpInput.Update();
            queue.RunQueue(Log.Error);
            RunScheduled();
            QuitSave.Update();

            if (SteamManager.Initialized)
                SteamIntegration.UpdateRichPresence();

            if (Multiplayer.Client == null) return;

            Multiplayer.session.Update();
            SyncFieldUtil.UpdateSync();

            if (PerformanceRecorder.IsRecording)
            {
                PerformanceRecorder.RecordFrame();
            }

            if (!Multiplayer.arbiterInstance && Application.isFocused && !TickPatch.Simulating &&
                !Multiplayer.session.desynced && Multiplayer.session.client.State == ConnectionStateEnum.ClientPlaying)
                Multiplayer.session.playerCursors.SendVisuals();

            if (Multiplayer.Client is ITickableConnection conn)
            {
                try
                {
                    conn.Tick();
                }
                catch (Exception e)
                {
                    Log.Error($"Exception handling packet by {conn}: {e}");

                    ConnectionStatusListeners.TryNotifyAll_Disconnected(
                        SessionDisconnectInfo.FromLocalPacketReadException(e));
                    Multiplayer.StopMultiplayer();
                }
            }
        }

        // Unity 2022.3 sends MonoBehaviour.OnApplicationQuit even when Application.wantsToQuit returned false (Unity
        // UUM-32027). The quit gate refuses a quit to show the leave list or to run the quit save, and the session must
        // live on for both. Unity raises Application.quitting only when the quit goes on, so the session stops there.
        public void Awake()
        {
            Application.quitting += OnQuitting;
        }

        // Unity calls the quitting handlers with no catch of its own, so a throw here would skip the handlers after it.
        private static void OnQuitting()
        {
            try
            {
                JittedMethods.OnApplicationQuit();
                Multiplayer.StopMultiplayer();
            }
            catch (Exception e)
            {
                Log.Error($"Stopping multiplayer on quit failed: {e}");
            }
        }

        private static void RunScheduled()
        {
            for (int i = scheduled.Count - 1; i >= 0; i--)
            {
                try
                {
                    var item = scheduled[i];
                    if (Time.realtimeSinceStartup > item.atTime)
                    {
                        scheduled.RemoveAt(i);
                        item.action();
                    }
                }
                catch (Exception e)
                {
                    Log.Error($"Exception running scheduled action: {e}");
                }

                if (scheduled.Count == 0) // The action can call ClearScheduled
                    return;
            }
        }

        public static void Enqueue(Action action)
        {
            queue.Enqueue(action);
        }

        public static void Schedule(Action action, float time)
        {
            scheduled.Add((action, Time.realtimeSinceStartup + time));
        }

        public static void ClearScheduled()
        {
            scheduled.Clear();
        }
    }

}


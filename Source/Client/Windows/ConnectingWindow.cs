using System.Linq;
using Multiplayer.Client.Networking;
using Multiplayer.Client.Util;
using Multiplayer.Common.Presence;
using Steamworks;
using UnityEngine;
using Verse;

namespace Multiplayer.Client
{
    public abstract class BaseConnectingWindow : Window, IConnectionStatusListener
    {
        public override Vector2 InitialSize => new(400f, 150f);

        protected abstract string ConnectingString { get; }

        public bool returnToServerBrowser;
        public bool suppressPostCloseActions;
        protected string result;

        // Real time the loading state was first drawn in the waiting step; the waiting text counts from it.
        private float waitingSince = -1f;

        // Only show this window if there aren't any others during connecting
        private bool ShouldShow => Find.WindowStack.Windows.Count(w => w.layer == WindowLayer.Dialog) == 1;

        public BaseConnectingWindow()
        {
            closeOnAccept = false;
            closeOnCancel = false;
        }

        // ExtraOnGUI is called before drawing the window shadow and WindowOnGUI
        public override void ExtraOnGUI()
        {
            drawShadow = ShouldShow;
        }

        public override void WindowOnGUI()
        {
            if (ShouldShow)
                base.WindowOnGUI();
        }

        public override void DoWindowContents(Rect inRect)
        {
            string label;

            switch (Multiplayer.Client?.StateObj)
            {
                case ClientLoadingState { subState: LoadingState.Waiting }:
                    if (waitingSince < 0f) waitingSince = Time.realtimeSinceStartup;
                    label = JoinProgress.WaitingText((int)(Time.realtimeSinceStartup - waitingSince)) + LastJoinTail();
                    break;
                case ClientLoadingState { subState: LoadingState.Downloading } state:
                    // WorldExpectedSize is 0 until the first fragment names the size: the text then has no total.
                    label = JoinProgress.DownloadText(state.WorldReceivedSize, state.WorldExpectedSize,
                        state.DownloadSpeedKBps * 1000L) + LastJoinTail();
                    break;
                default:
                    label = result ?? (ConnectingString + MpUI.FixedEllipsis());
                    break;
            }

            // Both builds, once the join data has named the server's.
            if (Multiplayer.session?.buildsLine is { } builds) label += "\n" + builds;

            const float buttonHeight = 40f;
            const float buttonWidth = 120f;

            var isDownloading = Multiplayer.Client?.StateObj is ClientLoadingState { subState: LoadingState.Downloading };

            Rect textRect = new Rect(inRect);
            if (isDownloading)
            {
                var textSize = Text.CalcSize(label);
                textRect.height = textSize.y;
            } else
                textRect.height = Mathf.Max(60f, Text.CalcHeight(label, textRect.width));

            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(textRect, label);
            Text.Anchor = TextAnchor.UpperLeft;

            Rect buttonRect = new Rect((inRect.width - buttonWidth) / 2f, inRect.yMax - buttonHeight - 10f, buttonWidth, buttonHeight);
            if (Multiplayer.Client?.StateObj is ClientLoadingState { subState: LoadingState.Downloading } state2)
            {
                Rect progressBarRect = new Rect(inRect)
                {
                    y = textRect.yMax + 10f,
                    height = 30f
                };
                buttonRect.y = progressBarRect.yMax + 10f;
                buttonRect.height = buttonHeight;
                var oldHeight = inRect.height;
                inRect.yMax = buttonRect.yMax + 10f;
                windowRect.height += inRect.height - oldHeight;

                Widgets.FillableBar(progressBarRect, state2.DownloadProgress, Widgets.BarFullTexHor,
                    Widgets.DefaultBarBgTex, doBorder: true);
            }
            else
            {
                // The builds line under a two-line status makes the label taller; the window grows so it never runs into Cancel.
                windowRect.height = InitialSize.y + Mathf.Max(0f, textRect.height - 60f);
            }

            if (Widgets.ButtonText(buttonRect, "CancelButton".Translate(), true, false))
            {
                Close();
            }
        }

        private static string LastJoinTail() => JoinTimer.LastJoinLine() is { } last ? "\n" + last : "";

        public override void PostClose()
        {
            if (suppressPostCloseActions)
                return;

            Multiplayer.StopMultiplayer();

            if (returnToServerBrowser)
                Find.WindowStack.Add(new ServerBrowser());
        }

        public void Connected() => result = "MpConnected".Translate();
        public void Disconnected(SessionDisconnectInfo info) { }
    }

    public class RejoiningWindow : BaseConnectingWindow
    {
        protected override string ConnectingString => "MpJoining".Translate();
    }

    public class ConnectingWindow(string address, int port) : BaseConnectingWindow
    {
        protected override string ConnectingString => "MpConnectingTo".Translate(address, port);
    }

    public class SteamConnectingWindow(CSteamID hostId) : BaseConnectingWindow
    {
        protected override string ConnectingString =>
            (hostUsername.NullOrEmpty() ? "" : $"{"MpSteamConnectingTo".Translate(hostUsername)}\n") +
            "MpSteamConnectingWaiting".Translate();

        public string hostUsername = SteamFriends.GetFriendPersonaName(hostId);
    }
}

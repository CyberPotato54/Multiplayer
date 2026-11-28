using System;
using JetBrains.Annotations;
using Multiplayer.Client.Desyncs;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using UnityEngine;
using Verse;

namespace Multiplayer.Client
{
    public class DesyncedWindow : Window
    {
        const int NumButtons = 6;
        const float ButtonsWidth = 120 * NumButtons + 10 * (NumButtons - 1);

        // The line of automatic resync text exists on a standalone server only; a hosted game keeps its old height.
        public override Vector2 InitialSize =>
            new(30 + 130 * NumButtons, Multiplayer.session?.ConnectedToStandaloneServer == true ? 135 : 110);

        private static readonly ResyncBudget autoResyncBudget = new();

        private string text;
        private readonly AutoResyncTimer autoResync;
        private readonly SaveableDesyncInfo desyncInfo;
        private float openedAt;
        private bool infoWritten;
        private bool rejoining;
        [CanBeNull] private SaveableDesyncInfo.HostInfo hostInfo;

        public DesyncedWindow(string text, SaveableDesyncInfo desyncInfo)
        {
            this.text = text;
            this.desyncInfo = desyncInfo;

            closeOnClickedOutside = false;
            closeOnAccept = false;
            closeOnCancel = false;
            absorbInputAroundWindow = true;
            openedAt = Time.realtimeSinceStartup;
            autoResync = new AutoResyncTimer(
                Multiplayer.session?.ConnectedToStandaloneServer == true,
                Multiplayer.session?.desynced == true,
                Multiplayer.settings.autoResync,
                autoResyncBudget,
                Time.realtimeSinceStartup);

            layer = WindowLayer.Super;

#if DEBUG
            doCloseX = true;
#endif
        }

        public override void DoWindowContents(Rect inRect)
        {
            Text.Font = GameFont.Small;

            Text.Anchor = TextAnchor.UpperCenter;
            var label = "MpDesynced".Translate();
            if (MpVersion.IsDebug || Prefs.DevMode) label += "\n" + text;
            else label += "\n" + "MpDesyncedSubtitle".Translate();
            Widgets.Label(new Rect(0, 0, inRect.width, 40), label);
            Text.Anchor = TextAnchor.UpperLeft;

            var buttonsRect = new Rect((inRect.width - ButtonsWidth) / 2, 40, ButtonsWidth, 35);

            GUI.BeginGroup(buttonsRect);

            float x = 0;
            if (Widgets.ButtonText(new Rect(x, 0, 120, 35), "MpTryResync".Translate()) && !rejoining)
            {
                // A manual resync must not also count as one of the automatic ones.
                autoResync.Cancel();
                rejoining = true;
                Log.Message("Multiplayer: requesting rejoin");
                Rejoiner.DoRejoin();
            }

            x += 120 + 10;

            if (Widgets.ButtonText(new Rect(x, 0, 120, 35), "Save".Translate()))
            {
                autoResync.Cancel();
                Find.WindowStack.Add(new SaveGameWindow(Multiplayer.session.gameName) { layer = WindowLayer.Super });
            }

            x += 120 + 10;

            if (Widgets.ButtonText(new Rect(x, 0, 120, 35), "MpChatButton".Translate()))
            {
                autoResync.Cancel();
                Find.WindowStack.Add(new ChatWindow
                {
                    closeOnClickedOutside = true,
                    absorbInputAroundWindow = true,
                    saveSize = false,
                    layer = WindowLayer.Super
                });
            }

            x += 120 + 10;

            var openDesyncsFolder = MpUI.ButtonTextWithTip(
                new Rect(x, 0, 120, 35),
                "MpOpenDesyncFolder".Translate(),
                infoWritten ? null : "MpDesyncedWaiting".Translate() + MpUI.FixedEllipsis(), !infoWritten, 9793021
            );
            if (openDesyncsFolder)
            {
                autoResync.Cancel();
                ShellOpenDirectory.Execute(Multiplayer.DesyncsDir);
            }

            x += 120 + 10;

            var makeReport = MpUI.ButtonTextWithTip(
                new Rect(x, 0, 120, 35),
                ReportTexts.Button,
                infoWritten ? null : "MpDesyncedWaiting".Translate() + MpUI.FixedEllipsis(), !infoWritten, 9793022
            );
            if (makeReport)
            {
                autoResync.Cancel();
                ReportFile.Make(new ReportFacts(
                    DateTime.UtcNow,
                    ReportKind.Desync,
                    MpVersion.Version,
                    Multiplayer.session?.serverBuild,
                    null,
                    null,
                    desyncInfo.local.startTick,
                    ConnectionText.HostOf(Multiplayer.session?.connector?.GetConnectionString())), true,
                    Multiplayer.session?.connector?.GetConnectionString());
            }

            x += 120 + 10;

            if (Widgets.ButtonText(new Rect(x, 0, 120, 35), "Quit".Translate()))
            {
                autoResync.Cancel();
                MainMenuPatch.AskQuitToMainMenu();
            }

            GUI.EndGroup();

            var autoText = AutoResyncText();
            if (autoText != null)
            {
                Text.Anchor = TextAnchor.UpperCenter;
                Widgets.Label(new Rect(0, 80, inRect.width, 25), autoText);
                Text.Anchor = TextAnchor.UpperLeft;
            }
        }

        private string AutoResyncText()
        {
            if (autoResync.SecondsLeft > 0)
                return $"Resyncing in {autoResync.SecondsLeft} s.";

            return autoResync.StopReason switch
            {
                ResyncStop.QuickRepeat => ReportTexts.QuickRepeatLine,
                ResyncStop.Cap => ReportTexts.CapLine,
                _ => null
            };
        }

        public void HandleHostDesyncInfo(SaveableDesyncInfo.HostInfo hostInfo)
        {
            this.hostInfo = hostInfo;
        }

        public override void WindowUpdate()
        {
            const float maxWait = 5f;

            var shouldWrite = hostInfo != null || Time.realtimeSinceStartup - openedAt > maxWait;
            if (!infoWritten && shouldWrite && desyncInfo.ReadyToSave)
            {
                desyncInfo.Save(hostInfo);
                infoWritten = true;
            }

            if (autoResync.Update(Time.realtimeSinceStartup, infoWritten) == AutoResyncStep.Fire && !rejoining)
            {
                rejoining = true;
                Log.Message($"Multiplayer: requesting rejoin (automatic resync {autoResyncBudget.Used} of 3)");
                Rejoiner.DoRejoin();
            }
        }
    }

}

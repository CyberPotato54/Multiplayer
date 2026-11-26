using System;
using Multiplayer.Common;
using UnityEngine;
using Verse;

namespace Multiplayer.Client
{

    public class DisconnectedWindow : Window
    {
        public override Vector2 InitialSize => new(info.wideWindow ? 430f : 320f, height);

        public override float Margin => 26f;

        private float height;
        protected SessionDisconnectInfo info;
        public bool returnToServerBrowser;
        public ReconnectOffer reconnect;

        private readonly float openedAt = Time.realtimeSinceStartup;
        private bool autoCancelled;
        private bool attemptStarted;

        private bool AutoShown => reconnect.Advice == ReconnectAdvice.Auto && !autoCancelled && !attemptStarted;

        public DisconnectedWindow(SessionDisconnectInfo info)
        {
            this.info = info;

            if (this.info.titleTranslated.NullOrEmpty())
                this.info.titleTranslated = "MpDisconnected".Translate();

            closeOnAccept = false;
            closeOnCancel = false;
            closeOnClickedOutside = false;
            forcePause = true;
            absorbInputAroundWindow = true;
        }

        const float ButtonHeight = 40f;
        const float ButtonSpacing = 10f;

        public override void DoWindowContents(Rect inRect)
        {
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperCenter;

            var text = info.descTranslated.NullOrEmpty()
                ? info.titleTranslated
                : $"<b>{info.titleTranslated}</b>\n{info.descTranslated}";

            var extraLine = ReconnectLine();
            if (extraLine != null)
                text += "\n" + extraLine;

            var buttonHeight = ButtonHeight + ButtonSpacing;
            if (info.specialButtonTranslated != null)
                buttonHeight += ButtonHeight + ButtonSpacing;
            if (AutoShown)
                buttonHeight += ButtonHeight + ButtonSpacing;
            var textHeight = Text.CalcHeight(text, inRect.width);
            height = textHeight + buttonHeight + Margin * 2;

            SetInitialSizeAndPosition();

            Widgets.Label(inRect, text);
            Text.Anchor = TextAnchor.UpperLeft;

            DrawButtons(inRect);
        }

        private string ReconnectLine()
        {
            if (AutoShown)
            {
                var left = Math.Max(0, (int)Math.Ceiling(reconnect.DelaySeconds - (Time.realtimeSinceStartup - openedAt)));
                return $"Reconnecting in {left} s (attempt {reconnect.Attempt}).";
            }

            if (reconnect.Advice == ReconnectAdvice.Manual && reconnect.GaveUp)
                return "Automatic reconnect stopped. The server did not come back within " +
                       $"{Multiplayer.settings.autoReconnectMinutes} minutes.";

            return null;
        }

        public override void WindowUpdate()
        {
            base.WindowUpdate();

            if (AutoShown && Time.realtimeSinceStartup - openedAt >= reconnect.DelaySeconds)
            {
                attemptStarted = true;
                returnToServerBrowser = false;
                Close();
                Reconnector.StartAttempt();
            }
        }

        private void DrawButtons(Rect inRect)
        {
            var isPlaying = Current.ProgramState != ProgramState.Entry;

            var buttonWidth = isPlaying ? 140f : 120f;
            var buttonRect = new Rect((inRect.width - buttonWidth) / 2f, inRect.height - ButtonHeight, buttonWidth, ButtonHeight);
            var buttonText = isPlaying ? "QuitToMainMenu" : "CloseButton";

            if (Widgets.ButtonText(buttonRect, buttonText.Translate()))
            {
                Reconnector.End();
                // The window may keep updating while the scene unloads; the countdown must not start an attempt.
                autoCancelled = true;

                if (isPlaying)
                    GenScene.GoToMainMenu();
                else
                    Close();
            }

            if (info.specialButtonTranslated == null)
                return;

            var connectAsBtn = buttonRect;
            connectAsBtn.y -= ButtonHeight + ButtonSpacing;
            connectAsBtn.width = Text.CalcSize(info.specialButtonTranslated).x + 30;
            connectAsBtn = connectAsBtn.CenteredOnXIn(buttonRect);

            if (Widgets.ButtonText(connectAsBtn, info.specialButtonTranslated))
            {
                returnToServerBrowser = false;
                attemptStarted = true;
                info.specialButtonAction();
                Close();
                return;
            }

            if (AutoShown)
            {
                var cancelBtn = connectAsBtn;
                cancelBtn.y -= ButtonHeight + ButtonSpacing;
                cancelBtn.width = 120f;
                cancelBtn = cancelBtn.CenteredOnXIn(buttonRect);

                if (Widgets.ButtonText(cancelBtn, "Cancel"))
                {
                    Reconnector.CancelAuto();
                    autoCancelled = true;
                }
            }
        }

        public override void PostClose()
        {
            if (returnToServerBrowser)
                Find.WindowStack.Add(new ServerBrowser());
        }
    }
}

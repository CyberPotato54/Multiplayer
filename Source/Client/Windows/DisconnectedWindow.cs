using System;
using Multiplayer.Client.Util;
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
        // Keep trying: Offer and GaveUp show the Keep trying button, Counting the count and the Stop button.
        public PinWaitOffer pinWait;
        // The facts of Make a report, built by the session before it ended.
        public ReportFacts report;
        // The connect string of the ended session, for the port redaction of the log.
        public string reportConnect;

        private readonly float openedAt = Time.realtimeSinceStartup;
        private bool autoCancelled;
        private bool attemptStarted;
        // When the Keep trying count began: the window's opening, or the press of Keep trying.
        private float pinCountFrom = Time.realtimeSinceStartup;

        private bool AutoShown => reconnect.Advice == ReconnectAdvice.Auto && !autoCancelled && !attemptStarted;
        private bool PinShown => pinWait.Step != PinWaitStep.None && !attemptStarted;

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

            var pinLine = PinWaitLine();
            if (pinLine != null)
                text += "\n" + pinLine;

            // The close button and the Make a report button are always there.
            var buttonHeight = 2 * (ButtonHeight + ButtonSpacing);
            if (info.specialButtonTranslated != null)
                buttonHeight += ButtonHeight + ButtonSpacing;
            if (AutoShown)
                buttonHeight += ButtonHeight + ButtonSpacing;
            if (PinShown)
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

        private string PinWaitLine()
        {
            if (!PinShown) return null;

            switch (pinWait.Step)
            {
                case PinWaitStep.Counting:
                    var left = Math.Max(0,
                        (int)Math.Ceiling(pinWait.DelaySeconds - (Time.realtimeSinceStartup - pinCountFrom)));
                    return PinWaitTexts.CountingLine(left, pinWait.Attempt);
                case PinWaitStep.GaveUp:
                    return PinWaitTexts.GaveUpLine;
                default:
                    return PinWaitTexts.OfferLine;
            }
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

            if (PinShown && pinWait.Step == PinWaitStep.Counting &&
                Time.realtimeSinceStartup - pinCountFrom >= pinWait.DelaySeconds)
            {
                // The window closes only for an attempt that started. Without a running sequence it stays and offers
                // Keep trying again. The flags are set first, as the attempt may change the scene.
                var toBrowser = returnToServerBrowser;
                attemptStarted = true;
                returnToServerBrowser = false;
                if (PinWaitRetrier.StartAttempt())
                    Close();
                else
                {
                    attemptStarted = false;
                    returnToServerBrowser = toBrowser;
                    pinWait = new PinWaitOffer(PinWaitStep.Offer, 0, 0);
                }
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
                PinWaitRetrier.End();
                // The window may keep updating while the scene unloads; the countdowns must not start an attempt.
                autoCancelled = true;
                pinWait = default;

                if (isPlaying)
                    GenScene.GoToMainMenu();
                else
                    Close();
            }

            if (report != null)
            {
                var reportBtn = buttonRect;
                reportBtn.y -= ButtonHeight + ButtonSpacing;
                reportBtn.width = Math.Max(120f, Text.CalcSize(ReportTexts.Button).x + 30);
                reportBtn = reportBtn.CenteredOnXIn(buttonRect);

                if (Widgets.ButtonText(reportBtn, ReportTexts.Button))
                    ReportFile.Make(report, true, reportConnect);
            }

            // Make a report sits above the close button. Keep trying sits above the other buttons.
            if (PinShown)
            {
                var rows = 2 + (info.specialButtonTranslated != null ? 1 : 0) + (AutoShown ? 1 : 0);
                var label = pinWait.Step == PinWaitStep.Counting ? PinWaitTexts.StopButton : PinWaitTexts.KeepTryingButton;
                var pinBtn = buttonRect;
                pinBtn.y -= rows * (ButtonHeight + ButtonSpacing);
                pinBtn.width = Math.Max(120f, Text.CalcSize(label).x + 30);
                pinBtn = pinBtn.CenteredOnXIn(buttonRect);

                if (Widgets.ButtonText(pinBtn, label))
                {
                    if (pinWait.Step == PinWaitStep.Counting)
                    {
                        PinWaitRetrier.End();
                        pinWait = new PinWaitOffer(PinWaitStep.Offer, 0, 0);
                    }
                    else
                    {
                        pinWait = PinWaitRetrier.Start();
                        pinCountFrom = Time.realtimeSinceStartup;
                    }
                }
            }

            if (info.specialButtonTranslated == null)
                return;

            var connectAsBtn = buttonRect;
            connectAsBtn.y -= 2 * (ButtonHeight + ButtonSpacing);
            connectAsBtn.width = Text.CalcSize(info.specialButtonTranslated).x + 30;
            connectAsBtn = connectAsBtn.CenteredOnXIn(buttonRect);

            if (Widgets.ButtonText(connectAsBtn, info.specialButtonTranslated))
            {
                // The player chose another way, so a running Keep trying ends and a later refusal does not count on.
                PinWaitRetrier.End();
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

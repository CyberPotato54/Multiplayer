using Multiplayer.Client.Util;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;
using UnityEngine;
using Verse;

namespace Multiplayer.Client
{
    /// <summary>The login window of a standalone server: log in, set up a login, change the password.</summary>
    public class LoginWindow : Window
    {
        public bool returnToServerBrowser;

        private const float Row = 30f;
        private const float Gap = 6f;

        private LoginWindowMode mode;
        private readonly LoginMode serverMode;
        private readonly string openedWithName;
        private string name;
        private string serverPassword = "";
        private string password = "";
        private string newPassword = "";
        private string repeat = "";
        private bool remember = true;
        private bool opened;

        // serverPasswordFill may be null.
        public LoginWindow(string username, LoginWindowMode mode, string serverPasswordFill, LoginMode serverMode)
        {
            this.mode = mode;
            this.serverMode = serverMode;
            openedWithName = username;
            name = username;
            serverPassword = serverPasswordFill ?? "";

            doCloseX = false;
            closeOnCancel = false;
            closeOnClickedOutside = false;
            absorbInputAroundWindow = true;
        }

        public override Vector2 InitialSize => new(480f, 440f);

        // Null for Ok.
        private static string RuleLine(NewPasswordCheck check) => check switch
        {
            NewPasswordCheck.TooShort => ClientLoginPolicy.TooShortLine,
            NewPasswordCheck.TooLong => ClientLoginPolicy.TooLongLine,
            NewPasswordCheck.ControlCharacter => ClientLoginPolicy.ControlCharacterLine,
            NewPasswordCheck.SameAsName => ClientLoginPolicy.SameAsNameLine,
            NewPasswordCheck.SameAsServerPassword => ClientLoginPolicy.SameAsServerPasswordLine,
            NewPasswordCheck.Common => ClientLoginPolicy.CommonLine,
            NewPasswordCheck.Mismatch => ClientLoginPolicy.MismatchLine,
            _ => null
        };

        private NewPasswordCheck Check() =>
            ClientLoginPolicy.CheckNewPassword(name, mode == LoginWindowMode.SetUp ? serverPassword : null,
                newPassword, repeat);

        public override void DoWindowContents(Rect inRect)
        {
            var y = 0f;
            var width = inRect.width;

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0, y, width, 32f), mode switch
            {
                LoginWindowMode.SetUp => "Set up my login",
                LoginWindowMode.Change => "Change my password",
                _ => ClientLoginPolicy.LayoutFor(serverMode).Title
            });
            Text.Font = GameFont.Small;
            y += 38f;

            Field(ref y, width, "Name", ref name, false, "LoginName");

            switch (mode)
            {
                case LoginWindowMode.LogIn:
                    Field(ref y, width, ClientLoginPolicy.LayoutFor(serverMode).PasswordLabel, ref password, true,
                        "LoginPassword");
                    break;
                case LoginWindowMode.SetUp:
                    Field(ref y, width, "Server password", ref serverPassword, true, "LoginServerPassword");
                    Field(ref y, width, "New password", ref newPassword, true, "LoginNewPassword");
                    Field(ref y, width, "Repeat the password", ref repeat, true, "LoginRepeat");
                    break;
                case LoginWindowMode.Change:
                    Field(ref y, width, "Current password", ref password, true, "LoginCurrent");
                    Field(ref y, width, "New password", ref newPassword, true, "LoginNewPassword");
                    Field(ref y, width, "Repeat the password", ref repeat, true, "LoginRepeat");
                    break;
            }

            Widgets.CheckboxLabeled(new Rect(0, y, width, 24f), "Remember on this computer", ref remember);
            y += 28f;

            if (mode != LoginWindowMode.LogIn)
            {
                var advice = ClientLoginPolicy.PasswordAdviceLine;
                var h = Text.CalcHeight(advice, width);
                Widgets.Label(new Rect(0, y, width, h), advice);
                y += h + Gap;

                // The rule that the new password breaks, shown once the player typed something in it.
                var line = newPassword.Length > 0 || repeat.Length > 0 ? RuleLine(Check()) : null;
                if (line != null)
                {
                    GUI.color = new Color(1f, 0.45f, 0.45f);
                    Widgets.Label(new Rect(0, y, width, 24f), line);
                    GUI.color = Color.white;
                }
            }
            else
            {
                var layout = ClientLoginPolicy.LayoutFor(serverMode);
                if (layout.HintLine != null)
                {
                    var h = Text.CalcHeight(layout.HintLine, width);
                    Widgets.Label(new Rect(0, y, width, h), layout.HintLine);
                    y += h + Gap;
                }

                if (layout.ShowLinks)
                {
                    if (Widgets.ButtonText(new Rect(0, y, width, 26f), "First time here? Set up my login", false))
                        SwitchMode(LoginWindowMode.SetUp);
                    y += 28f;
                    if (Widgets.ButtonText(new Rect(0, y, width, 26f), "Change my password", false))
                        SwitchMode(LoginWindowMode.Change);
                }
            }

            if (!opened)
            {
                UI.FocusControl("LoginName", this);
                opened = true;
            }

            var buttons = new Rect(0f, inRect.height - 35f, 210f, 35f).CenteredOnXIn(inRect);
            if (Widgets.ButtonText(buttons.LeftPartPixels(100), "MpConnectButton".Translate()))
                Connect();
            if (Widgets.ButtonText(buttons.RightPartPixels(100),
                    mode == LoginWindowMode.LogIn ? "CancelButton".Translate() : "Back"))
            {
                if (mode == LoginWindowMode.LogIn) OnCancel();
                else SwitchMode(LoginWindowMode.LogIn);
            }
        }

        private void SwitchMode(LoginWindowMode newMode)
        {
            mode = newMode;
            password = newPassword = repeat = "";
            if (newMode != LoginWindowMode.SetUp) serverPassword = "";
        }

        private static void Field(ref float y, float width, string label, ref string value, bool masked, string control)
        {
            Widgets.Label(new Rect(0, y + 4f, 170f, Row), label);
            var rect = new Rect(175f, y, width - 175f, Row);
            if (masked)
            {
                MpUI.DoPasswordField(rect, control, ref value);
            }
            else
            {
                GUI.SetNextControlName(control);
                value = Widgets.TextField(rect, value ?? "");
            }

            y += Row + Gap;
        }

        public override void OnAcceptKeyPressed()
        {
            Connect();
        }

        private void Connect()
        {
            var client = Multiplayer.Client;
            var session = Multiplayer.session;
            if (client == null || session == null)
            {
                OnCancel();
                return;
            }

            name = (name ?? "").Trim();
            if (name.Length == 0) return;

            string text;
            LoginForm form;
            if (mode == LoginWindowMode.LogIn)
            {
                if (password.Length == 0) return;
                form = LoginForm.Plain;
                text = password;
            }
            else
            {
                if (Check() != NewPasswordCheck.Ok) return;
                if (mode == LoginWindowMode.SetUp && serverPassword.Length == 0) return;
                if (mode == LoginWindowMode.Change && password.Length == 0) return;
                form = mode == LoginWindowMode.SetUp ? LoginForm.Set : LoginForm.Change;
                text = newPassword;
            }

            var policy = SavedLogins.Policy;

            // A changed name belongs to another saved entry and another device key. Starting the attempt again for the
            // new name makes the policy look them up and save under that name.
            var renamed = name != openedWithName;
            if (renamed)
                policy.OnProtocolOk(session.connector.GetConnectionString(), name, true, true, true, serverMode);

            LoginSecrets secrets;
            switch (form)
            {
                case LoginForm.Plain:
                    secrets = policy.BuildPlain(text);
                    break;
                case LoginForm.Set:
                    secrets = policy.BuildSet(serverPassword, newPassword);
                    break;
                default:
                    secrets = policy.BuildChange(password, newPassword);
                    break;
            }

            policy.OnSent(form, text, remember);
            SavedLogins.PendingName = renamed ? name : null;

            // The window closes and takes its typed texts with it; the exchange keeps them until the login ends.
            password = serverPassword = newPassword = repeat = "";
            Close(false);
            (client.StateObj as ClientJoiningState)?.BeginLogin(name, ClientLoginPolicy.IntentOf(form), serverMode,
                secrets);
        }

        private void OnCancel()
        {
            Multiplayer.StopMultiplayerAndClearAllWindows();

            if (returnToServerBrowser)
                Find.WindowStack.Add(new ServerBrowser());
        }
    }
}

using System;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common.Accounts.Client;

public enum LoginSend { Bare, Window, Saved, Retry }
public enum LoginWindowMode { LogIn, SetUp, Change }
public enum LoginForm { Plain, Set, Change }

/// <summary>
/// What the Log in mode of the window draws for a server's login mode. Title is the window's heading: a server with one
/// shared password asks for that password under its own heading, so it does not read as the personal login. HintLine is
/// null for no hint.
/// </summary>
public readonly record struct LoginLayout(bool ShowLinks, string PasswordLabel, string? HintLine, string Title);

/// <summary>Secrets: what a Saved or Retry login proves with. Null for Bare and Window.</summary>
public readonly record struct LoginStart(LoginSend Send, LoginSecrets? Secrets = null)
{
    // For Saved and Retry the secrets hold the saved key or a password and the device key, so they are never printed.
    public override string ToString() => $"LoginStart {{ Send = {Send}, Secrets = <redacted> }}";
}

public enum NewPasswordCheck
{
    Ok, TooShort, TooLong, ControlCharacter, SameAsName, SameAsServerPassword, Common, Mismatch
}

public enum RefusalOutcome { ShowAsUsual, OfferSetUp, SavedForgotten, OfferEnterPassword, OfferLogIn }

/// <summary>Decides what the client does at each step of a login to a standalone server.</summary>
public sealed class ClientLoginPolicy
{
    public const string RejectedSavedLine = "The saved password was rejected and has been forgotten.";
    public const string WrongLoginLine = "Wrong name or password. First time on this server? Choose Set up my login.";
    public const string WrongServerPasswordLine = "Wrong server password. Check it with the owner and try again.";

    public const string SharedPasswordHint =
        "This server has one shared password. Type the server password the owner sent you.";

    public const string AccountsHint =
        "Type your own password. First time here? Choose \"Set up my login\" below and have the server password the owner sent you ready.";

    public const string LogInTitle = "Log in";
    public const string SharedPasswordTitle = "Enter the server password";

    public const string EnterPasswordButton = "Enter password";
    public const string LogInButton = "Log in";
    public const string SetUpButton = "Set up my login";
    public const string ChangePasswordButton = "Change password";
    public const string ForgetOneButton = "Forget";
    public const string ForgetButton = "Forget saved passwords ({0})";
    public const string ForgetConfirm = "Forget every saved password? You type them again at the next join.";

    public const string PasswordAdviceLine =
        "Use 12 to 128 characters. A phrase of several words works well. Use a password that you use nowhere else.";

    /// <summary>The line the game shows when it leaves because the server's signature did not check.</summary>
    public const string ServerNotProvedLine =
        "The server did not prove that it holds this password. The game left without logging in.";

    public const string TooShortLine = "Use at least 12 characters.";
    public const string TooLongLine = "Use at most 128 characters.";
    public const string ControlCharacterLine = "A password may not contain control characters.";
    public const string SameAsNameLine = "A password may not be your name.";
    public const string SameAsServerPasswordLine = "A password may not be the server password.";
    public const string CommonLine = "That password is too common.";
    public const string MismatchLine = "The two passwords differ.";

    private enum SendKind { None, Bare, Saved, Window, Retry }

    private sealed class Attempt
    {
        public string Server = "", User = "";
        public bool Standalone;
        public SendKind Kind;
        public LoginForm Form;
        public string Password = "";   // the password a window send would make the account's, for the T3 retry
        public string SentText = "";   // the text a plain window send carried, for the T1 fill
        public bool Remember = true;
        public string? Key;
        public bool KeyIsNew;
    }

    private Attempt attempt = new();
    private bool windowRequested;
    private string? requestServer, requestUser;
    private string? retryPassword, retryServer, retryUser;
    private bool retryRemember = true;
    private bool requestIsRefusal;
    private LoginWindowMode requestMode;
    private string? requestFill;

    public ClientLoginPolicy(SavedLoginStore store)
    {
        Store = store;
    }

    public SavedLoginStore Store { get; }
    public bool WindowRequested => windowRequested;
    public LoginWindowMode WindowMode { get; private set; }
    public string? ServerPasswordFill { get; private set; }

    /// <summary>What the server said at the last OnProtocolOk. OnRefused and OnAccepted leave it.</summary>
    public LoginMode ServerMode { get; private set; }

    public static LoginLayout LayoutFor(LoginMode mode) => mode switch
    {
        LoginMode.SharedPassword => new LoginLayout(false, "Server password", SharedPasswordHint, SharedPasswordTitle),
        LoginMode.Accounts => new LoginLayout(true, "Password", AccountsHint, LogInTitle),
        _ => new LoginLayout(true, "Password", null, LogInTitle)
    };

    public static string WrongPasswordLine(LoginMode mode) =>
        mode == LoginMode.SharedPassword ? WrongServerPasswordLine : WrongLoginLine;

    public void RequestWindow(LoginWindowMode mode)
    {
        windowRequested = true;
        requestServer = requestUser = null;
        requestIsRefusal = false;
        requestMode = WindowMode = mode;
        requestFill = ServerPasswordFill = null;
    }

    private void RequestWindowAfterRefusal(Attempt a, LoginWindowMode mode, string? serverPasswordFill)
    {
        windowRequested = true;
        requestServer = a.Server;
        requestUser = a.User;
        requestIsRefusal = true;
        requestMode = WindowMode = mode;
        requestFill = ServerPasswordFill = serverPasswordFill;
    }

    public void RequestWindowFor(string server, string user, LoginWindowMode mode)
    {
        windowRequested = true;
        requestServer = server.ToLowerInvariant();
        requestUser = user.ToLowerInvariant();
        requestIsRefusal = false;
        requestMode = WindowMode = mode;
        requestFill = ServerPasswordFill = null;
    }

    public LoginStart OnProtocolOk(string server, string user, bool hasPassword, bool standalone, bool shiftHeld,
        LoginMode mode = LoginMode.Unspecified)
    {
        server = server.ToLowerInvariant();
        user = user.ToLowerInvariant();
        attempt = new Attempt { Server = server, User = user, Standalone = standalone };
        ServerMode = mode;

        // A retry and a request made after a refusal belong to the server and name that were refused.
        // A connect to another pair drops them, so a password is never sent or filled in for the wrong server.
        if (retryPassword != null && (retryServer != server || retryUser != user))
            retryPassword = null;
        if (windowRequested && requestIsRefusal && (requestServer != server || requestUser != user))
        {
            windowRequested = false;
            requestServer = requestUser = null;
            requestIsRefusal = false;
            requestFill = ServerPasswordFill = null;
        }

        if (!hasPassword)
        {
            attempt.Kind = SendKind.Bare;
            return new LoginStart(LoginSend.Bare);
        }

        if (!standalone)
        {
            attempt.Kind = SendKind.Window;
            return new LoginStart(LoginSend.Window);
        }

        var entry = Store.Find(server, user);
        attempt.Key = entry?.Key;

        var requested = WindowRequestCovers(server, user);
        if (shiftHeld || requested)
        {
            if (requested)
            {
                WindowMode = requestMode;
                ServerPasswordFill = requestFill;
                windowRequested = false;
                requestServer = requestUser = null;
                requestIsRefusal = false;
                requestFill = null;
            }
            else
            {
                WindowMode = LoginWindowMode.LogIn;
                ServerPasswordFill = null;
            }

            // A server with one shared password has no personal passwords: no Set up, no Change, no fill.
            if (mode == LoginMode.SharedPassword)
            {
                WindowMode = LoginWindowMode.LogIn;
                ServerPasswordFill = null;
            }

            retryPassword = null;
            attempt.Kind = SendKind.Window;
            return new LoginStart(LoginSend.Window);
        }

        if (retryPassword != null)
        {
            // The text goes to the exchange only; the attempt keeps no copy.
            var password = retryPassword;
            retryPassword = null;
            attempt.Kind = SendKind.Retry;
            attempt.Remember = retryRemember;
            return new LoginStart(LoginSend.Retry, BuildPlain(password));
        }

        if (entry is { HasSavedLogin: true })
        {
            // The login key when the entry has one. A text v0.1.0 saved goes along when present, and the exchange
            // uses it where the key does not fit. A saved send never fills the set-up window.
            attempt.Kind = SendKind.Saved;
            return new LoginStart(LoginSend.Saved, new LoginSecrets(
                Password: entry.Password.Length > 0 ? entry.Password : null,
                Saved: entry.LoginKey,
                DeviceKey: DeviceKeyForLogin()));
        }

        WindowMode = LoginWindowMode.LogIn;
        ServerPasswordFill = null;
        attempt.Kind = SendKind.Window;
        return new LoginStart(LoginSend.Window);
    }

    // A window request opens the login window at the next connect to its server and name, or at any connect when it
    // names none. server and user are lower case.
    private bool WindowRequestCovers(string server, string user) =>
        windowRequested && (requestServer == null || (requestServer == server && requestUser == user));

    /// <summary>
    /// True when the next connect to this server and name logs in without the window: the server asks for no
    /// password, or a saved login proves itself with its key and no window request covers the pair. Keep trying
    /// offers only such a login. It reads no secret and changes nothing.
    /// </summary>
    public bool LogsInUnattended(string server, string user, bool hasPassword)
    {
        if (!hasPassword) return true;
        server = server.ToLowerInvariant();
        user = user.ToLowerInvariant();
        if (WindowRequestCovers(server, user)) return false;
        return Store.Find(server, user) is { HasSavedLogin: true };
    }

    private SavedLogin? AttemptEntry => attempt.Server.Length == 0 ? null : Store.Find(attempt.Server, attempt.User);

    private string EnsureKey()
    {
        if (attempt.Key == null)
        {
            attempt.Key = DeviceKey.Create();
            attempt.KeyIsNew = true;
        }

        return attempt.Key;
    }

    /// <summary>
    /// The device key a login carries, sealed in the proof. An accounts server and a standalone server with one shared
    /// password get this device's key: the server keeps a reserve of checks for devices that logged in before, which
    /// a stranger guessing under the player's name cannot spend. Other servers get none.
    /// </summary>
    private string? DeviceKeyForLogin()
    {
        var entry = AttemptEntry;
        var withKey = entry is { Accounts: true } || (attempt.Standalone && ServerMode == LoginMode.SharedPassword);
        return withKey ? EnsureKey() : null;
    }

    /// <summary>The secrets of a typed password: the password and the device key as <see cref="DeviceKeyForLogin"/> says.</summary>
    public LoginSecrets BuildPlain(string password) => new(Password: password, DeviceKey: DeviceKeyForLogin());

    /// <summary>The secrets of a set-up: the server password, the new password and this device's key.</summary>
    public LoginSecrets BuildSet(string serverPassword, string newPassword) =>
        new(ServerPassword: serverPassword, NewPassword: newPassword, DeviceKey: EnsureKey());

    /// <summary>The secrets of a change: the current password, the new password and this device's key.</summary>
    public LoginSecrets BuildChange(string current, string newPassword) =>
        new(Password: current, NewPassword: newPassword, DeviceKey: EnsureKey());

    /// <summary>The exchange's intent for what the window sends.</summary>
    public static LoginIntent IntentOf(LoginForm form) => form switch
    {
        LoginForm.Set => LoginIntent.SetPassword,
        LoginForm.Change => LoginIntent.ChangePassword,
        _ => LoginIntent.Login
    };

    public static NewPasswordCheck CheckNewPassword(string name, string? serverPassword, string newPassword,
        string repeat)
    {
        if (repeat != newPassword) return NewPasswordCheck.Mismatch;
        switch (PasswordRules.Check(newPassword, name, serverPassword))
        {
            case PasswordCheck.TooShort: return NewPasswordCheck.TooShort;
            case PasswordCheck.TooLong: return NewPasswordCheck.TooLong;
            case PasswordCheck.ControlCharacter: return NewPasswordCheck.ControlCharacter;
            case PasswordCheck.SameAsName: return NewPasswordCheck.SameAsName;
            case PasswordCheck.SameAsServerPassword: return NewPasswordCheck.SameAsServerPassword;
            case PasswordCheck.Common: return NewPasswordCheck.Common;
            default: return NewPasswordCheck.Ok;
        }
    }

    /// <summary>Records what the window sent. passwordThatWillBeTheAccounts is the typed text or the new password.</summary>
    public void OnSent(LoginForm form, string passwordThatWillBeTheAccounts, bool remember)
    {
        attempt.Kind = SendKind.Window;
        attempt.Form = form;
        attempt.Password = passwordThatWillBeTheAccounts;
        attempt.SentText = form == LoginForm.Plain ? passwordThatWillBeTheAccounts : "";
        attempt.Remember = remember;
    }

    /// <summary>
    /// The server accepted the login. key is the proved exchange's key to save, null when no exchange ran. A typed
    /// login with Remember on saves the key and no text; with Remember off it saves no key. A saved login saves a key
    /// that differs from the one it holds, which replaces a text v0.1.0 saved. The attempt, with any typed text, is
    /// dropped.
    /// </summary>
    public void OnAccepted(SavedKey? key)
    {
        var a = attempt;
        attempt = new Attempt();
        if (!a.Standalone) return;
        SaveAccepted(a, key);
    }

    private void SaveAccepted(Attempt a, SavedKey? key)
    {
        var entry = Store.Find(a.Server, a.User);
        switch (a.Kind)
        {
            case SendKind.Window:
            case SendKind.Retry:
            {
                var accounts = a.Form != LoginForm.Plain || a.Kind == SendKind.Retry || entry is { Accounts: true };
                if (a.Remember)
                {
                    Store.Save(new SavedLogin(a.Server, a.User, "", "", a.Key, accounts, key));
                }
                else if (entry != null || a.Key != null || accounts)
                {
                    Store.Save(new SavedLogin(a.Server, a.User, "", "", a.Key ?? entry?.Key, accounts));
                }

                break;
            }
            case SendKind.Saved:
            {
                if (entry == null) break;
                var next = entry;
                if (a.KeyIsNew) next = next with { Key = a.Key };
                if (key != null && (next.Password.Length > 0 || next.LoginKey == null ||
                                    next.LoginKey.Format() != key.Format()))
                    next = next with { Password = "", LoginKey = key };
                if (!ReferenceEquals(next, entry)) Store.Save(next);
                break;
            }
        }
    }

    /// <summary>
    /// The game left because the server did not prove that it holds the password. Drops the attempt with any typed
    /// text and changes no entry.
    /// </summary>
    public void OnNotProved()
    {
        attempt = new Attempt();
    }

    /// <summary>
    /// The server refused the join. provedKey is the key of a login the server proved (ClientLoginSteps.TakeKeyToSave),
    /// null when none was proved. A proved login that the server then refused with one of the two texts of a server
    /// that waits for an admin (<see cref="PinWaitSequence.IsPinWait"/>) was accepted, so its key is saved as
    /// <see cref="OnAccepted"/> saves it, only when the player kept Remember on. Keep trying then logs in with it.
    /// </summary>
    public RefusalOutcome OnRefused(MpDisconnectReason reason, string? text, SavedKey? provedKey = null)
    {
        var a = attempt;
        attempt = new Attempt();
        if (!a.Standalone) return RefusalOutcome.ShowAsUsual;

        if (provedKey != null && a.Remember && PinWaitSequence.IsPinWait(reason, text))
        {
            SaveAccepted(a, provedKey);
            return RefusalOutcome.ShowAsUsual;
        }

        if (reason == MpDisconnectReason.BadGamePassword)
        {
            switch (a.Kind)
            {
                case SendKind.Saved:
                    Store.ForgetPassword(a.Server, a.User);
                    return RefusalOutcome.SavedForgotten;
                case SendKind.Window:
                case SendKind.Retry:
                    return RefusalOutcome.OfferEnterPassword;
                default:
                    return RefusalOutcome.ShowAsUsual;
            }
        }

        if (reason != MpDisconnectReason.GenericKeyed) return RefusalOutcome.ShowAsUsual;

        // T14 says this server has no personal passwords. It proves nothing about the name, so no entry is marked,
        // forgotten or saved, and whatever the attempt was, the player goes back to Log in.
        if (text == AccountTexts.NoPersonalPasswords) return RefusalOutcome.OfferEnterPassword;

        var signal = text == AccountTexts.SetupRequired || text == AccountTexts.LoginReset ||
                     text == AccountTexts.HasPassword || text == AccountTexts.PasswordNotAllowed;
        if (!signal) return RefusalOutcome.ShowAsUsual;

        MarkAccountServer(a);

        if (text == AccountTexts.SetupRequired)
        {
            var plain = (a.Kind == SendKind.Window && a.Form == LoginForm.Plain) || a.Kind == SendKind.Saved;
            if (!plain) return RefusalOutcome.ShowAsUsual;
            // Only a typed text fills the server password. A saved login holds a key, so the player types it once.
            RequestWindowAfterRefusal(a, LoginWindowMode.SetUp, a.SentText.Length > 0 ? a.SentText : null);
            return RefusalOutcome.OfferSetUp;
        }

        if (text == AccountTexts.LoginReset)
        {
            RequestWindowAfterRefusal(a, LoginWindowMode.SetUp, null);
            return RefusalOutcome.OfferSetUp;
        }

        if (text == AccountTexts.HasPassword)
        {
            if (a.Kind == SendKind.Window && a.Form == LoginForm.Set)
            {
                retryPassword = a.Password;
                retryServer = a.Server;
                retryUser = a.User;
                retryRemember = a.Remember;
                return RefusalOutcome.OfferLogIn;
            }

            RequestWindowAfterRefusal(a, LoginWindowMode.LogIn, null);
            return RefusalOutcome.OfferEnterPassword;
        }

        return RefusalOutcome.ShowAsUsual;
    }

    /// <summary>
    /// The server reset this player's login (T12) after the login was accepted, so no attempt is in progress. Marks
    /// the entry as an accounts server, forgets its saved login and makes the Set up request, bound to this server and
    /// name. It always acts: an entry that does not exist yet is created, so there is no case to decline.
    /// </summary>
    public void OnResetWhileJoined(string server, string user)
    {
        var a = new Attempt { Server = server.ToLowerInvariant(), User = user.ToLowerInvariant(), Standalone = true };
        a.Key = Store.Find(a.Server, a.User)?.Key;
        MarkAccountServer(a);
        Store.ForgetPassword(a.Server, a.User);
        RequestWindowAfterRefusal(a, LoginWindowMode.SetUp, null);
    }

    private void MarkAccountServer(Attempt a)
    {
        var entry = Store.Find(a.Server, a.User);
        if (entry is { Accounts: true })
        {
            // A marked entry without a key takes the key of this attempt, so a retry sends the key that was sent.
            if (entry.Key == null && a.Key != null) Store.Save(entry with { Key = a.Key });
            return;
        }

        var marked = entry != null
            ? entry with { Accounts = true, Key = entry.Key ?? a.Key }
            : new SavedLogin(a.Server, a.User, "", "", a.Key, true);
        Store.Save(marked);
    }

    /// <summary>The refusal's reason and, for GenericKeyed, its text. Null for no bytes or a read error.</summary>
    public static (MpDisconnectReason Reason, string? Text)? ReadRefusal(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            var reader = new ByteReader(bytes);
            var reason = (MpDisconnectReason)reader.ReadByte();
            if (reason != MpDisconnectReason.GenericKeyed) return (reason, null);
            return (reason, reader.ReadString());
        }
        catch (Exception)
        {
            return null;
        }
    }
}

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

/// <summary>Field: the password field to send, for Saved and Retry.</summary>
public readonly record struct LoginStart(LoginSend Send, string? Field = null)
{
    // For Saved and Retry the field holds the saved password and the device key, so it is never printed.
    public override string ToString() => $"LoginStart {{ Send = {Send}, Field = <redacted> }}";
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
        "Use 12 to 128 characters. A phrase of several words works well. The password is sent to the server as you type it and is not encrypted on the way, so use one that you use nowhere else.";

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
        public string Password = "";   // the password that would become the account's
        public string SentText = "";   // the text a plain send carried, for the T1 fill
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

        var requested = windowRequested && (requestServer == null || (requestServer == server && requestUser == user));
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
            var password = retryPassword;
            retryPassword = null;
            attempt.Kind = SendKind.Retry;
            attempt.Password = attempt.SentText = password;
            attempt.Remember = retryRemember;
            return new LoginStart(LoginSend.Retry, BuildPlain(password));
        }

        if (entry != null && entry.Password.Length > 0)
        {
            attempt.Kind = SendKind.Saved;
            attempt.Password = attempt.SentText = entry.Password;
            return new LoginStart(LoginSend.Saved, BuildPlain(entry.Password));
        }

        WindowMode = LoginWindowMode.LogIn;
        ServerPasswordFill = null;
        attempt.Kind = SendKind.Window;
        return new LoginStart(LoginSend.Window);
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
    /// The field for a typed or saved password. An accounts server and a standalone server with one shared password
    /// get the key form, which carries this device's key: the shared-password server keeps a reserve of checks for
    /// devices that logged in before, which a stranger guessing under the player's name cannot spend. Other servers
    /// get the plain password.
    /// </summary>
    public string BuildPlain(string password)
    {
        var entry = AttemptEntry;
        var withKey = entry is { Accounts: true } || (attempt.Standalone && ServerMode == LoginMode.SharedPassword);
        return withKey ? LoginField.BuildKey(EnsureKey(), password) : LoginField.BuildPlain(password);
    }

    public string BuildSet(string serverPassword, string newPassword) =>
        LoginField.BuildSet(serverPassword, newPassword, EnsureKey());

    public string BuildChange(string current, string newPassword) =>
        LoginField.BuildChange(current, newPassword, EnsureKey());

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

    public void OnAccepted()
    {
        var a = attempt;
        attempt = new Attempt();
        if (!a.Standalone) return;

        var entry = Store.Find(a.Server, a.User);
        switch (a.Kind)
        {
            case SendKind.Window:
            case SendKind.Retry:
            {
                var accounts = a.Form != LoginForm.Plain || a.Kind == SendKind.Retry || entry is { Accounts: true };
                if (a.Remember)
                {
                    Store.Save(new SavedLogin(a.Server, a.User, a.Password, "", a.Key, accounts));
                }
                else if (entry != null || a.Key != null || accounts)
                {
                    Store.Save(new SavedLogin(a.Server, a.User, "", "", a.Key ?? entry?.Key, accounts));
                }

                break;
            }
            case SendKind.Saved:
                if (a.KeyIsNew && entry != null)
                    Store.Save(entry with { Key = a.Key });
                break;
        }
    }

    public RefusalOutcome OnRefused(MpDisconnectReason reason, string? text)
    {
        var a = attempt;
        attempt = new Attempt();
        if (!a.Standalone) return RefusalOutcome.ShowAsUsual;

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
            RequestWindowAfterRefusal(a, LoginWindowMode.SetUp, a.SentText);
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
    /// the entry as an accounts server, forgets its password and makes the Set up request, bound to this server and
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

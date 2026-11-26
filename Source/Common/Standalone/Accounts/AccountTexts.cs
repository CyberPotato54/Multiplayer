namespace Multiplayer.Common;

/// <summary>The refusal texts of the account login. The client recognises them by their text.</summary>
public static class AccountTexts
{
    public const string SetupRequired = "This name has no password yet. In the join window choose \"Set up my login\".";
    public const string NotListed = "This server only admits listed players. Ask an admin to add your name.";
    public const string HasPassword = "This name already has a password. Log in with it, or ask an admin to reset it.";
    public const string Banned = "You are banned from this server.";
    public const string Locked = "Too many failed logins for this name. Try again in a few minutes.";
    public const string OverBudget = "The server is checking too many logins. Try again in a minute.";
    public const string SaveFailed = "The server could not save your password. Tell the admin.";
    public const string LoggedInElsewhere = "You logged in from another place.";
    public const string SetupAdminsOnly = "This server is being set up. Only an admin can connect now.";
    public const string Removed = "Your account was removed from this server.";
    public const string LoginReset =
        "Your password was reset by the server's owner. Join again and choose \"Set up my login\".";
    public const string PasswordNotAllowed =
        "That password is not allowed. Use 12 to 128 characters, no control characters, and not your name, the server password or a common password.";

    // Sent only by a standalone server with accounts off, to a set or change form. Older fork clients show it as it is.
    public const string NoPersonalPasswords =
        "This server has no personal passwords. Join again and type the server password the owner sent you.";

    private const string BannedPrefix = "You are banned from this server: ";

    private static readonly string[] All =
    {
        SetupRequired, NotListed, HasPassword, Banned, Locked, OverBudget, SaveFailed, LoggedInElsewhere,
        SetupAdminsOnly, Removed, LoginReset, PasswordNotAllowed, NoPersonalPasswords
    };

    /// <summary>Banned for a null or empty reason.</summary>
    public static string BannedWithReason(string? reason) =>
        string.IsNullOrEmpty(reason) ? Banned : BannedPrefix + reason;

    public static bool IsLoginRefusal(string? text)
    {
        if (text == null) return false;
        if (text.StartsWith(BannedPrefix, System.StringComparison.Ordinal)) return true;
        foreach (var known in All)
            if (text == known) return true;
        return false;
    }
}

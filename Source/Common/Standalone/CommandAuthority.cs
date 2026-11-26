namespace Multiplayer.Common;

/// <summary>Who may run a command. The values are ordered: a higher level may run everything a lower one may.</summary>
public enum CommandAccess : byte
{
    Everyone,
    Admin,
    Local
}

/// <summary>The one function that decides whether a source may run a command.</summary>
public static class CommandAuthority
{
    /// <summary>A source that is no player (the console, a control channel) is Local; an admin player is Admin.</summary>
    public static CommandAccess Of(IChatSource s) =>
        s is not ServerPlayer p ? CommandAccess.Local : p.IsAdmin ? CommandAccess.Admin : CommandAccess.Everyone;

    public static bool Allows(CommandAccess required, IChatSource s) => Of(s) >= required;

    /// <summary>A player's username, the name an INamedChatSource gives, else "console".</summary>
    public static string SourceName(IChatSource s) => s switch
    {
        ServerPlayer p => p.Username,
        INamedChatSource named => named.SourceName,
        _ => "console"
    };
}

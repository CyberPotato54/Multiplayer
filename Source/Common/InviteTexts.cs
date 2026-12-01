namespace Multiplayer.Common;

/// <summary>Player-facing and operator-facing texts of the invite line, in literal English.</summary>
public static class InviteTexts
{
    /// <summary>The server's reply to /invite starts with this, then the line. The game copies only such a reply.</summary>
    public const string ChatPrefix = "Invite line: ";

    public const string SendHelp = "Send the line to a friend. In the game they open Direct and press Paste invite.";

    public const string NoPublicAddress =
        "This server has no public address set, so it cannot make an invite line. The owner sets publicAddress under [onboarding] in settings.toml.";

    public const string BuildNotAllowed =
        "This server's build text cannot be put in an invite line, so it cannot make one.";

    public const string Copied = "Invite copied. Paste it to a friend.";

    public const string NotRequested = "No invite was copied.";

    public const string PasteButton = "Paste invite";

    public const string CopyButton = "Copy invite";

    public const string JoinButton = "Join";

    public static string Problem(InviteError error) => error switch
    {
        InviteError.Empty => "The clipboard holds no text. Copy an invite line first.",
        InviteError.NotAnInvite => "The clipboard does not hold an invite line.",
        InviteError.NewerVersion => "This invite comes from a newer version of the mod. Update the mod and try again.",
        InviteError.Damaged => "This invite line is damaged or cut short. Copy it again, whole.",
        _ => "This invite line holds a value the game does not accept."
    };

    // An IPv6 address is bracketed, so the port is not read as part of it.
    public static string Confirm(InviteData invite) =>
        $"Join {(invite.Address.IndexOf(':') >= 0 ? "[" + invite.Address + "]" : invite.Address)}:{invite.Port}?\nServer build: {invite.Build}\n" +
        "Only join a server of someone you know. The invite line holds an address and a build, and nothing else.";
}

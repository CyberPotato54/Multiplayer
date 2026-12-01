namespace Multiplayer.Common;

/// Chat lines that the server sends to a player whose faction move was refused.
public static class FactionTexts
{
    public const string NotMember = "That colony belongs to other players. A member can let you in with /faction invite <your name>.";
    public const string ClaimLimit = "You have claimed 2 colonies already. An admin can release one with /faction remove.";
    public const string Full = "The server's colony list is full. Tell an admin.";
    public const string UnknownColony = "The server does not know that colony. If you just created it, use Save in the Escape menu and tell an admin.";
}

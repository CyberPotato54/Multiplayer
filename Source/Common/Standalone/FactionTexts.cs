namespace Multiplayer.Common;

/// Chat lines that the server sends to a player whose faction move was refused.
public static class FactionTexts
{
    public const string NotMember = "That colony belongs to other players. A member can let you in with /faction invite <your name>.";
    public const string ClaimLimit = "You have claimed 2 colonies already. An admin can release one with /faction remove.";
    public const string Full = "The server's colony list is full. Tell an admin.";
    public const string UnknownColony = "The server does not know that colony. If you just created it, use Save in the Escape menu and tell an admin.";

    /// Log line of a move that the join point's faction list refuses (not a colony of the world).
    public static string NotAColonyLog(string mover, string target, int factionId) =>
        $"Refused: {mover} tried to move {target} into faction {factionId}, which is not a colony of the world (join point list).";

    /// Log line of a join point upload whose faction list tail was taken.
    public static string ListReadLog(int factions, int players, int nextId) =>
        $"Join point faction list: {factions} factions, {players} player colonies, next id {nextId}.";

    /// Log line of a join point upload whose faction list tail could not be used.
    public static string ListIgnoredLog(string reason) =>
        $"Ignored the faction list of the join point upload: {reason}.";

    /// Log line of a start that loaded the faction list of the world it holds (Saved/factions.bin).
    public static string ListLoadedLog(int factions, int players, int nextId) =>
        $"Loaded the faction list from Saved/: {factions} factions, {players} player colonies, next id {nextId}.";

    /// Log line of a start that could not use Saved/factions.bin: it judges by the older rule until the next join point.
    public static string ListFileIgnoredLog(string reason) =>
        $"Ignored Saved/factions.bin, so the server has no faction list until the next join point: {reason}.";

    /// Log line of a command dropped because its sender stands in a faction that is no colony of the world.
    public static string NpcCommandDroppedLog(string player, int factionId) =>
        $"Dropped a command from {player}: faction {factionId} is not a colony of the world (join point list).";

    /// Chat line for a player the server moved to the spectators because the world's faction list says their faction is no colony.
    public const string HeldPlayerMoved = "The server moved you to the spectators: the faction you were in is not a colony of this world. Pick a colony in the Factions window to play.";

    /// Log line of a player moved to the spectator faction because the join point list says their faction is no colony.
    public static string HeldPlayerMovedLog(string player, int factionId) =>
        $"Moved {player} out of faction {factionId} to the spectator faction: the join point list says it is not a colony of the world.";

    /// Log line of a failure while the held players are moved after the join point list was taken. The join point goes on.
    public static string HeldMoveFailedLog(string exceptionType, string message) =>
        $"The held players could not all be moved after the join point list ({exceptionType}: {message}). The join point goes on. A player who is still held is moved at the next list or when they join.";

    /// Log line of a join point list that calls a faction an NPC faction while the server knows it as a colony: the server keeps its record.
    public static string ListContradictsLog(int factionId) =>
        $"The join point list marks faction {factionId} as no colony, but the server knows it as a colony. The server keeps its record and moves nobody.";

    /// Warning of a client that was told to move into a faction it cannot play in (an NPC faction, an unknown id): it stays.
    public static string ClientMoveIgnoredLog(int factionId) =>
        $"Multiplayer: the server moved this player into faction {factionId}, which is not a player colony this game knows. Staying in the current faction.";
}

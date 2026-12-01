namespace Multiplayer.Common.Social;

/// <summary>Answers a player's page request. The server holds one on a standalone server; a hosted game has none.</summary>
public interface IPageAnswers
{
    /// <summary>Sends the player the page of this kind, or nothing when the server has no such page.</summary>
    void Answer(ServerPlayer player, byte kind);
}

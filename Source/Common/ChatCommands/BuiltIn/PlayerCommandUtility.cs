namespace Multiplayer.Common.ChatCommands;

internal static class PlayerCommandUtility
{
    public static string GetRole(ServerPlayer player)
    {
        if (player.IsHost)
            return "host";

        if (player.IsAdmin)
            return "admin";

        return player.IsArbiter ? "arbiter" : "player";
    }
}

namespace Multiplayer.Common;

public static class JoinGreeting
{
    public const string AdminLine = "You are an admin on this server.";

    /// True for the admin line, with surrounding whitespace ignored (the visit link strip's admin switch, Task 23).
    public static bool IsAdminLine(string msg) => msg != null && msg.Trim() == AdminLine;

    /// Sends each [join] message line to the player, then AdminLine for an admin.
    public static void Send(MultiplayerServer server, ServerPlayer player)
    {
        foreach (var line in server.standaloneSettings.Identity.JoinMessage)
            player.SendMsg(line);
        if (player.IsAdmin)
            player.SendMsg(AdminLine);
    }
}

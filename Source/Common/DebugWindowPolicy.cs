namespace Multiplayer.Common;

/// <summary>
/// Whether the client takes over a window that a command opens while it runs: a debug option lister, a float menu or a
/// targeter. Taken over, the window opens only on the issuer, its options send DebugTools commands, and every client
/// runs the picked option from that command. Left alone, the window opens on every client and a pick runs only where
/// it is made.
/// <para>A DebugTools command is always taken over. The server relays it only when its own settings allow dev mode,
/// and the world's debugMode is the value the world was saved with, which a later change to settings.toml does not
/// touch (SettingsReloader.WorldKeys). With the world's flag alone, a world saved without debug mode on a server that
/// allows it left a Destroy Map lister alone, and the issuer's pick removed the map on the issuer only (rig row
/// VL19). Any other command is taken over in a debug world only, as before. That includes the debug-only Sync
/// commands the server also gates on its dev mode setting; none of them opens such a window today.</para>
/// </summary>
public static class DebugWindowPolicy
{
    public static bool Wraps(bool worldDebugMode, CommandType? executing) =>
        executing == CommandType.DebugTools || (executing != null && worldDebugMode);
}

namespace Multiplayer.Common;

/// <summary>
/// Lines that put the server's build next to this game's own, so a version mismatch is plain to see. Literal English
/// like the fork's other texts: Languages/ is the upstream locale submodule and takes no key from this repository.
/// </summary>
public static class VersionTexts
{
    public const string UnnamedBuild = "an unnamed build";

    // The server controls its build text, so it is cleaned. An empty one gets a name.
    public static string ShownBuild(string? serverBuild)
    {
        var shown = BuildCheck.Clean(serverBuild);
        return shown.Length == 0 ? UnnamedBuild : shown;
    }

    // Callers pass MpVersion.Version, so the line follows SimpleVersion.
    public static string YourVersion(string localBuild) => $"Your version: {localBuild}";

    public static string ServerAndYou(string? serverBuild, string localBuild) =>
        $"Server: {ShownBuild(serverBuild)} · You: {localBuild}";

    public static string ServerAndYou(string? serverBuild, int serverProtocol, string localBuild, int localProtocol) =>
        $"Server: {ShownBuild(serverBuild)} (protocol {serverProtocol}) · You: {localBuild} (protocol {localProtocol})";
}

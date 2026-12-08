namespace Multiplayer.Common;

/// <summary>
/// The texts a client shows when the server runs another RimWorld version, and the check that finds that case from the
/// two RimWorld version strings. Literal English like the fork's other texts.
/// </summary>
public static class GameLineTexts
{
    public const string TripwireTitle = "Another RimWorld version";

    /// <summary>The place of the running game's line in <see cref="StaysOff"/>.</summary>
    public const string RunningPlaceholder = "{running}";

    // Consts, so the loader can show it before MultiplayerCommon.dll is loaded. This build's version and line come
    // from the constants of MpVersion and GameLine.
    public const string StaysOff = "Multiplayer (LordRevan) " + MpVersion.SimpleVersion + " is made for RimWorld " +
        GameLine.Name + ", so it stays off on RimWorld " + RunningPlaceholder + ".";

    /// <summary>
    /// The line ("1.6") of a RimWorld version text such as "1.6.4871 rev1190". The text must start with two numbers
    /// joined by a dot and go on with a dot, a space or its end. Leading zeros are dropped. Anything else gives null.
    /// </summary>
    public static string? LineOfGameVersion(string? rwVersion)
    {
        if (string.IsNullOrEmpty(rwVersion)) return null;
        var text = rwVersion!;
        var i = 0;
        var major = ReadNumber(text, ref i);
        if (major == null || i >= text.Length || text[i] != '.') return null;
        i++;
        var minor = ReadNumber(text, ref i);
        if (minor == null) return null;
        if (i < text.Length && text[i] != '.' && text[i] != ' ') return null;
        return major.Value + "." + minor.Value;
    }

    private static int? ReadNumber(string text, ref int i)
    {
        var start = i;
        while (i < text.Length && text[i] >= '0' && text[i] <= '9') i++;
        if (i == start) return null;
        return int.TryParse(text.Substring(start, i - start), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    public static string SteamBranchStep(string line) =>
        $"Choose RimWorld's {line} version in Steam under Properties, Betas.";

    /// <summary>
    /// The protocol window's text for a server of another line. Null when this build does not know its own line, so
    /// the normal texts apply.
    /// </summary>
    public static string? ProtocolAcrossLines(string serverLine, string localLine, string? localGameLine,
        string? refusalVersion, int serverProtocol, string localBuild, int localProtocol)
    {
        if (string.IsNullOrEmpty(localLine)) return null;
        var text = localGameLine != serverLine
            ? $"This server runs RimWorld {serverLine}, and your Multiplayer build is for RimWorld {localLine}. " +
              $"Updating the mod does not change that. To join this server, start RimWorld {serverLine}. " +
              SteamBranchStep(serverLine)
            : $"This server runs RimWorld {serverLine}. Your game runs RimWorld {serverLine} too, and it loaded the " +
              $"Multiplayer build for RimWorld {localLine}. Close RimWorld, let Steam finish updating the mod, and " +
              "start RimWorld again.";
        return text + "\n" + VersionTexts.ServerAndYou(WorkshopUpdate.ServerBuildOf(refusalVersion), serverProtocol,
            localBuild, localProtocol);
    }

    /// <summary>The text that stops a join when the two games run different RimWorld lines. Null otherwise.</summary>
    public static string? Tripwire(string? serverRwVersion, string localRwVersion)
    {
        var serverLine = LineOfGameVersion(serverRwVersion);
        var localLine = LineOfGameVersion(localRwVersion);
        if (serverLine == null || localLine == null || serverLine == localLine) return null;
        return TwoVersionsText(BuildCheck.Clean(serverRwVersion), localRwVersion, serverLine);
    }

    /// <summary>
    /// A standalone server's refusal of a joiner whose game runs a RimWorld line other than this build's line
    /// (GameLine.Name). Such a joiner never supplies or replaces the server's RimWorld version and mod reference, so
    /// the tripwire of the players on this build's line stays quiet. Null when the joiner's version has no line, or
    /// has this build's line.
    /// </summary>
    public static string? JoinerOfAnotherLine(string? joinerRwVersion)
    {
        var joinerLine = LineOfGameVersion(joinerRwVersion);
        if (joinerLine == null || joinerLine == GameLine.Name) return null;
        return TwoVersionsText(GameLine.Name, BuildCheck.Clean(joinerRwVersion), GameLine.Name);
    }

    private static string TwoVersionsText(string serverVersion, string localVersion, string serverLine) =>
        $"This server runs RimWorld {serverVersion}, and your game runs RimWorld {localVersion}. The two versions " +
        $"cannot play together. To join this server, start RimWorld {serverLine}. {SteamBranchStep(serverLine)}";
}

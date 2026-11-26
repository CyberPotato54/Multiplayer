using System.Text;

namespace Multiplayer.Common;

public enum BuildVerdict : byte { Same, Differs, Blocked }

public static class BuildCheck
{
    private const int MaxVersionLength = 64;

    // Not standalone: Same. Standalone: ordinal equality gives Same; else Blocked with enforce, Differs without.
    // A null or empty server string counts as different.
    public static BuildVerdict Compare(bool standalone, string? serverVersion, string clientVersion, bool enforce)
    {
        if (!standalone) return BuildVerdict.Same;
        if (!string.IsNullOrEmpty(serverVersion) && string.Equals(serverVersion, clientVersion, System.StringComparison.Ordinal))
            return BuildVerdict.Same;
        return enforce ? BuildVerdict.Blocked : BuildVerdict.Differs;
    }

    public static string BlockedText(string? serverVersion, string clientVersion)
    {
        var server = VersionTexts.ShownBuild(serverVersion);
        var runs = server == VersionTexts.UnnamedBuild ? $"This server runs {server} of Multiplayer." : $"This server runs Multiplayer {server}.";
        return $"{runs} This game has {clientVersion}. " +
               "Install the server's build and join again. The server owner has the file.";
    }

    // The server controls this string, so it loses control characters and markup characters and is cut short.
    // Cleaning a cleaned string changes nothing.
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder();
        foreach (var c in text!)
        {
            if (char.IsControl(c) || c == '<' || c == '>' || c == '{' || c == '}') continue;
            if (sb.Length >= MaxVersionLength) break;
            sb.Append(c);
        }
        return sb.ToString();
    }
}

using System;
using System.Text.RegularExpressions;

namespace Multiplayer.Common;

/// <summary>Reads the host out of a saved connection string. The text never holds a port.</summary>
public static class ConnectionText
{
    private const string LiteNetPrefix = "lnl:";
    private const string SteamPrefix = "steam:";

    /// <summary>
    /// The one key form of a join text (v0.1.3, A585): an <c>lnl:</c> text for an IPv6 host that parses becomes
    /// <c>lnl:[host]:port</c>, so the text 0.1.2 wrote without brackets and the bracketed one are the same key. Any other
    /// text, including an IPv4 or host name text, is returned unchanged.
    /// </summary>
    public static string Canonical(string connect)
    {
        if (!connect.StartsWith(LiteNetPrefix, StringComparison.Ordinal)) return connect;
        if (!LnlAddress.TryParse(connect.Substring(LiteNetPrefix.Length), MultiplayerServer.DefaultPort, out var host, out var port))
            return connect;
        return host.IndexOf(':') < 0 ? connect : LiteNetPrefix + LnlAddress.Format(host, port);
    }

    /// <summary>
    /// <c>lnl:host:port</c> gives the host (an IPv6 address keeps its brackets), <c>steam:id</c> gives "Steam",
    /// anything else gives null.
    /// </summary>
    public static string? HostOf(string? connect)
    {
        if (string.IsNullOrEmpty(connect)) return null;

        if (connect.StartsWith(SteamPrefix, StringComparison.Ordinal)) return "Steam";
        if (!connect.StartsWith(LiteNetPrefix, StringComparison.Ordinal)) return null;

        var rest = connect.Substring(LiteNetPrefix.Length);

        // An unbracketed text with several colons is the IPv6 text that 0.1.2 saved: the address is whatever LnlAddress reads
        // (never the part up to the first colon). It is shown in brackets, as the writer now writes it.
        if (!rest.StartsWith("[", StringComparison.Ordinal) && rest.IndexOf(':') != rest.LastIndexOf(':') &&
            LnlAddress.TryParse(rest, MultiplayerServer.DefaultPort, out var parsed, out _))
            return parsed.IndexOf(':') < 0 ? parsed : "[" + parsed + "]";

        int end;
        if (rest.StartsWith("[", StringComparison.Ordinal))
        {
            var close = rest.IndexOf(']');
            end = close < 0 ? rest.Length : close + 1;
        }
        else
        {
            var colon = rest.IndexOf(':');
            end = colon < 0 ? rest.Length : colon;
        }

        var host = rest.Substring(0, end);
        return host.Length == 0 ? null : host;
    }
}

/// <summary>What the main menu keeps of the last clean join to a standalone server.</summary>
public static class RejoinTarget
{
    public const int MaxNameLength = 40;

    private static readonly Regex Tags = new("<[^>]*>", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(" {2,}", RegexOptions.Compiled);

    public static bool ShouldRemember(bool standalone, string? connect) =>
        standalone && connect != null && connect.StartsWith("lnl:", StringComparison.Ordinal);

    /// <summary>The text without rich-text tags (every &lt;...&gt; span).</summary>
    public static string StripTags(string? text) => Tags.Replace(text ?? "", "");

    public static string MenuName(string? gameName, string connect)
    {
        var text = StripTags(gameName);
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
            if (char.IsControl(chars[i])) chars[i] = ' ';
        text = Spaces.Replace(new string(chars), " ").Trim();

        if (text.Length == 0) text = ConnectionText.HostOf(connect) ?? connect;
        if (text.Length > MaxNameLength) text = text.Substring(0, MaxNameLength - 3) + "...";
        return text;
    }

    public static bool OpensOnDirect(string? rejoinConnect) => !string.IsNullOrEmpty(rejoinConnect);
}

public static class RejoinTexts
{
    public static string MenuLabel(string name) => $"Join {name}";

    public static string Tooltip(string host) =>
        $"Joins {host} with your saved login. Hold Shift to open the login window.";
}

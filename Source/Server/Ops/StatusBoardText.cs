using System.Text;
using Multiplayer.Common;

namespace Multiplayer.Server.Ops;

/// <summary>One online player and the colony the server knows for the name, or null for none yet.</summary>
public sealed record StatusBoardPlayer(string Name, string? Colony);

/// <summary>What the status message says. Built on the server thread once a second, read by the ops thread.</summary>
public sealed record StatusBoardSnapshot(string ServerName, DateTime StartedUtc, DateTime NowUtc, string Version,
    IReadOnlyList<StatusBoardPlayer> Players);

/// <summary>
/// The text of the Discord status message. A name loses its control characters and line breaks and is escaped with
/// <see cref="WebhookFormat.EscapeMarkdown"/>, and @ and : too, so it can make no link, heading, list or mention.
/// </summary>
public static class StatusBoardText
{
    public const int MaxLength = 1900, MaxPlayers = 20;

    /// <summary>A name for the message: no control or line characters, markdown, @ and : escaped.</summary>
    public static string Name(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            if (char.IsControl(c) || c is >= (char)0x2028 and <= (char)0x202E || c is >= (char)0x2066 and <= (char)0x2069 ||
                c is (char)0x061C or (char)0x200E or (char)0x200F)
            {
                sb.Append(' ');
                continue;
            }

            sb.Append(c);
        }

        return WebhookFormat.EscapeMarkdown(sb.ToString()).Replace("@", "\\@").Replace(":", "\\:");
    }

    /// <summary>
    /// The lines that say something: the state and the build, then who is online. The key that decides whether the
    /// message changed is these lines without the last "Updated" line.
    /// </summary>
    public static string Body(StatusBoardSnapshot s)
    {
        var sb = new StringBuilder();
        sb.Append("**").Append(Name(s.ServerName)).Append("**: up since ")
            .Append(HistoryText.Utc(s.StartedUtc)).Append(". Build ").Append(Name(s.Version))
            .Append('.');
        sb.Append('\n');
        if (s.Players.Count == 0)
            sb.Append("Nobody is online.");
        else
        {
            sb.Append("Online (").Append(s.Players.Count).Append("): ");
            var shown = s.Players.Take(MaxPlayers).Select(p =>
                Name(p.Name) + " (" + (p.Colony == null ? "no colony yet" : Name(p.Colony)) + ")");
            sb.Append(string.Join(", ", shown));
            if (s.Players.Count > MaxPlayers) sb.Append(" and ").Append(s.Players.Count - MaxPlayers).Append(" more");
            sb.Append('.');
        }

        return sb.ToString();
    }

    public static string Updated(DateTime utc) => "Updated " + HistoryText.Utc(utc) + ".";

    /// <summary>The whole message, cut to <see cref="MaxLength"/> at the end of a whole line.</summary>
    public static string Build(StatusBoardSnapshot s)
    {
        var text = Body(s) + "\n" + Updated(s.NowUtc);
        if (text.Length <= MaxLength) return text;

        var cut = text.LastIndexOf('\n', MaxLength - 1);
        return cut > 0 ? text.Substring(0, cut) : text.Substring(0, MaxLength);
    }

    public static string Stopped(string serverName, DateTime utc) =>
        "**" + Name(serverName) + "**: stopped at " + HistoryText.Utc(utc) + ".";

    /// <summary>The last edit of a message that will not be updated any more.</summary>
    public static string Retired(string? serverName) =>
        serverName == null ? "This message is no longer updated." : "**" + Name(serverName) + "**: this message is no longer updated.";
}

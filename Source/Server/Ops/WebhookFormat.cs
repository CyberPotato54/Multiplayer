using System.Text;
using System.Text.Json;
using Multiplayer.Common;

namespace Multiplayer.Server.Ops;

/// <summary>Builds the request bodies of the two webhook formats.</summary>
public static class WebhookFormat
{
    public const int DiscordMaxContent = 1900, MaxMentions = 10;

    private const string Special = "\\*_~`|><[]()#";

    public static string Body(WebhookMessage m, WebhookFormatKind format) =>
        format == WebhookFormatKind.Discord ? Discord(m) : Json(m);

    public static string Json(WebhookMessage m)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("schema", 1);
            w.WriteString("server", m.ServerName);
            w.WriteString("kind", m.Kind);
            w.WriteString("utc", EventText.Utc(m.Utc));
            w.WriteNumber("tick", m.Tick);
            if (m.Player == null) w.WriteNull("player");
            else w.WriteString("player", m.Player);
            w.WriteString("text", m.Text);
            w.WriteStartObject("data");
            foreach (var pair in m.Data) w.WriteString(pair.Key, pair.Value);
            w.WriteEndObject();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static string Discord(WebhookMessage m)
    {
        // Ids to ping: digits only, 17 to 20 of them, at most ten. They go after the text, so the cut below never splits one.
        var ids = new List<string>();
        if (m.MentionIds != null)
            foreach (var id in m.MentionIds)
                if (ids.Count < MaxMentions && id.Length is >= 17 and <= 20 && id.All(c => c is >= '0' and <= '9') &&
                    !ids.Contains(id))
                    ids.Add(id);

        var content = "**" + EscapeMarkdown(m.ServerName) + "** " + EscapeMarkdown(m.Text);
        var mentions = ids.Count == 0 ? "" : " " + string.Join(" ", ids.Select(id => "<@" + id + ">"));
        if (content.Length > DiscordMaxContent - mentions.Length)
        {
            var cut = DiscordMaxContent - mentions.Length;
            if (char.IsHighSurrogate(content[cut - 1])) cut--;
            var backslashes = 0;
            while (backslashes < cut && content[cut - 1 - backslashes] == '\\') backslashes++;
            if (backslashes % 2 == 1) cut--;
            content = content.Substring(0, cut);
        }

        content += mentions;

        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("content", content);
            w.WriteStartObject("allowed_mentions");
            w.WriteStartArray("parse");
            w.WriteEndArray();
            if (ids.Count > 0)
            {
                w.WriteStartArray("users");
                foreach (var id in ids) w.WriteStringValue(id);
                w.WriteEndArray();
            }

            w.WriteEndObject();
            w.WriteNumber("flags", 4);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>A backslash before each of \ * _ ~ ` | > &lt; [ ] ( ) #</summary>
    public static string EscapeMarkdown(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            if (Special.IndexOf(c) >= 0) sb.Append('\\');
            sb.Append(c);
        }

        return sb.ToString();
    }
}

using System.Text;
using System.Text.Json;
using Multiplayer.Common;

namespace Multiplayer.Server.Ops;

/// <summary>Builds the request bodies of the two webhook formats.</summary>
public static class WebhookFormat
{
    public const int DiscordMaxContent = 1900;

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
        var content = "**" + EscapeMarkdown(m.ServerName) + "** " + EscapeMarkdown(m.Text);
        if (content.Length > DiscordMaxContent)
        {
            var cut = DiscordMaxContent;
            if (char.IsHighSurrogate(content[cut - 1])) cut--;
            var backslashes = 0;
            while (backslashes < cut && content[cut - 1 - backslashes] == '\\') backslashes++;
            if (backslashes % 2 == 1) cut--;
            content = content.Substring(0, cut);
        }

        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("content", content);
            w.WriteStartObject("allowed_mentions");
            w.WriteStartArray("parse");
            w.WriteEndArray();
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

using System.Globalization;
using System.Text;

namespace Multiplayer.Harness.Shared;

public sealed record HarnessEvent(DateTime Utc, string Name, IReadOnlyList<KeyValuePair<string, string>> Fields)
{
    public string? Get(string key)
    {
        foreach (var f in Fields)
            if (f.Key == key)
                return f.Value;
        return null;
    }

    public int? GetInt(string key)
    {
        var v = Get(key);
        return v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    public static HarnessEvent Create(DateTime utc, string name, params (string Key, string Value)[] fields)
    {
        var list = new List<KeyValuePair<string, string>>(fields.Length);
        foreach (var f in fields)
            list.Add(new KeyValuePair<string, string>(f.Key, f.Value));
        return new HarnessEvent(utc, name, list);
    }
}

/// <summary>The events.log line of G26.</summary>
public static class EventLine
{
    public const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    public const string TextKey = "text";

    public static string Format(HarnessEvent e)
    {
        if (!ValidToken(e.Name))
            throw new ArgumentException($"event name '{e.Name}' is empty or holds whitespace", nameof(e));

        var sb = new StringBuilder();
        sb.Append(e.Utc.ToString(TimeFormat, CultureInfo.InvariantCulture)).Append(' ').Append(e.Name);

        string? text = null;
        foreach (var f in e.Fields)
        {
            if (!ValidKey(f.Key))
                throw new ArgumentException($"field key '{f.Key}' is not [A-Za-z0-9_.-]+", nameof(e));
            if (f.Key == TextKey)
            {
                // The text runs to the end of the line, so it is written last and its line breaks become spaces.
                text = f.Value.Replace('\r', ' ').Replace('\n', ' ');
                continue;
            }
            if (!ValidToken(f.Value))
                throw new ArgumentException($"field '{f.Key}' value '{f.Value}' is empty or holds whitespace", nameof(e));
            sb.Append(' ').Append(f.Key).Append('=').Append(f.Value);
        }
        if (text != null)
            sb.Append(' ').Append(TextKey).Append('=').Append(text);
        return sb.ToString();
    }

    public static bool TryParse(string line, out HarnessEvent e)
    {
        e = null!;
        var firstSpace = line.IndexOf(' ');
        if (firstSpace <= 0)
            return false;
        if (!DateTime.TryParseExact(line.Substring(0, firstSpace), TimeFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc))
            return false;
        utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);

        var pos = firstSpace + 1;
        var nameEnd = line.IndexOf(' ', pos);
        var name = nameEnd < 0 ? line.Substring(pos) : line.Substring(pos, nameEnd - pos);
        if (name.Length == 0)
            return false;

        var fields = new List<KeyValuePair<string, string>>();
        pos = nameEnd < 0 ? line.Length : nameEnd + 1;
        while (pos < line.Length)
        {
            var eq = line.IndexOf('=', pos);
            var sp = line.IndexOf(' ', pos);
            if (eq < 0 || (sp >= 0 && sp < eq))
                return false;
            var key = line.Substring(pos, eq - pos);
            if (!ValidKey(key))
                return false;
            if (key == TextKey)
            {
                fields.Add(new KeyValuePair<string, string>(key, line.Substring(eq + 1)));
                break;
            }
            var valueEnd = line.IndexOf(' ', eq + 1);
            var value = valueEnd < 0 ? line.Substring(eq + 1) : line.Substring(eq + 1, valueEnd - eq - 1);
            fields.Add(new KeyValuePair<string, string>(key, value));
            pos = valueEnd < 0 ? line.Length : valueEnd + 1;
        }

        e = new HarnessEvent(utc, name, fields);
        return true;
    }

    internal static bool ValidKey(string key)
    {
        if (key.Length == 0)
            return false;
        foreach (var c in key)
            if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_' || c == '.' || c == '-'))
                return false;
        return true;
    }

    internal static bool ValidToken(string s)
    {
        if (s.Length == 0)
            return false;
        foreach (var c in s)
            if (char.IsWhiteSpace(c))
                return false;
        return true;
    }
}

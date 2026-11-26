using System.Globalization;
using System.Text;

namespace Multiplayer.Harness.Shared;

public sealed record DigestRecord(bool Sampled, int Timer, IReadOnlyList<KeyValuePair<string, string>> Fields);

/// <summary>"[s ]t=&lt;timer&gt;[ &lt;key&gt;=&lt;value&gt;]...". The field set belongs to slice S1.</summary>
public static class DigestLine
{
    public static string Format(DigestRecord r)
    {
        var sb = new StringBuilder();
        if (r.Sampled)
            sb.Append("s ");
        sb.Append("t=").Append(r.Timer.ToString(CultureInfo.InvariantCulture));
        foreach (var f in r.Fields)
        {
            if (!EventLine.ValidKey(f.Key))
                throw new ArgumentException($"digest key '{f.Key}' is not [A-Za-z0-9_.-]+", nameof(r));
            if (!EventLine.ValidToken(f.Value))
                throw new ArgumentException($"digest value of '{f.Key}' is empty or holds whitespace", nameof(r));
            sb.Append(' ').Append(f.Key).Append('=').Append(f.Value);
        }
        return sb.ToString();
    }

    public static bool TryParse(string line, out DigestRecord r)
    {
        r = null!;
        var tokens = line.Split(' ');
        var i = 0;
        var sampled = false;
        if (tokens.Length > 0 && tokens[0] == "s")
        {
            sampled = true;
            i = 1;
        }
        if (i >= tokens.Length || !tokens[i].StartsWith("t=", StringComparison.Ordinal))
            return false;
        if (!int.TryParse(tokens[i].Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out var timer))
            return false;
        var fields = new List<KeyValuePair<string, string>>();
        for (i++; i < tokens.Length; i++)
        {
            var eq = tokens[i].IndexOf('=');
            if (eq <= 0 || eq == tokens[i].Length - 1)
                return false;
            var key = tokens[i].Substring(0, eq);
            if (!EventLine.ValidKey(key))
                return false;
            fields.Add(new KeyValuePair<string, string>(key, tokens[i].Substring(eq + 1)));
        }
        r = new DigestRecord(sampled, timer, fields);
        return true;
    }
}

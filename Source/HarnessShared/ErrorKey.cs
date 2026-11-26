using System.Text;

namespace Multiplayer.Harness.Shared;

/// <summary>The key of a logged error (G27): the first line with the instance's save data folder made a token.</summary>
public static class ErrorKey
{
    public const string DataToken = "<data>";

    public static string Normalize(string message, string dataDir)
    {
        var end = message.IndexOfAny(new[] { '\r', '\n' });
        var line = end < 0 ? message : message.Substring(0, end);
        if (string.IsNullOrEmpty(dataDir))
            return line;

        // Compare with one separator kind. Both strings keep their length, so indexes carry over.
        var flatLine = line.Replace('\\', '/');
        var flatDir = dataDir.Replace('\\', '/');
        var result = new StringBuilder();
        var pos = 0;
        while (true)
        {
            var at = flatLine.IndexOf(flatDir, pos, StringComparison.OrdinalIgnoreCase);
            if (at < 0)
                break;
            result.Append(line, pos, at - pos).Append(DataToken);
            pos = at + flatDir.Length;
        }
        result.Append(line, pos, line.Length - pos);
        return result.ToString();
    }

    public static ulong Of(string message, string dataDir) => Fnv64.Of(Normalize(message, dataDir));

    public static string Hex(ulong key) => key.ToString("x16");
}

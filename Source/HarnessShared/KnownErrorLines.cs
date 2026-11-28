using System.Text.RegularExpressions;

namespace Multiplayer.Harness.Shared;

/// <summary>The known errors as one instance sees them, for `expect-no-error unknown`. The rig writes the patterns of
/// known-errors.txt that cover the instance's mode (batch or windowed, and any) into <see cref="FileName"/> beside
/// the plan, one regex per line; the driver reads that file and leaves out every error it covers. The rule is the
/// verdict's (Harness/KnownErrors.Match): the pattern is matched against the error's first line with the save data
/// folder written as &lt;data&gt; (ErrorKey.Normalize), and a simulation text is never known.</summary>
public static class KnownErrorLines
{
    public const string FileName = "known-patterns.txt";

    /// <summary>The texts no known error may cover (G28), in that order.</summary>
    public static readonly IReadOnlyList<string> SimulationTexts =
        new[] { "Exception during ticking", "Map cmd exception", "World cmd exception", "!!! Tickable of" };

    public static bool IsSimulationText(string text)
    {
        foreach (var simulation in SimulationTexts)
            if (text.Contains(simulation))
                return true;
        return false;
    }

    /// <summary>The file's text: one pattern per line.</summary>
    public static string Format(IEnumerable<string> patterns) => string.Join("\n", patterns) + "\n";

    /// <summary>The patterns of the file's text; empty lines are skipped.</summary>
    public static List<Regex> Parse(string text)
    {
        var patterns = new List<Regex>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length > 0)
                patterns.Add(new Regex(line, RegexOptions.CultureInvariant));
        }
        return patterns;
    }

    /// <summary>Whether a pattern covers the normalized error text (ErrorKey.Normalize, so its first line).</summary>
    public static bool Covers(IReadOnlyList<Regex> patterns, string normalizedText)
    {
        if (IsSimulationText(normalizedText))
            return false;
        var newline = normalizedText.IndexOfAny(new[] { '\r', '\n' });
        var firstLine = newline < 0 ? normalizedText : normalizedText.Substring(0, newline);
        foreach (var pattern in patterns)
            if (pattern.IsMatch(firstLine))
                return true;
        return false;
    }
}

using System.Text.RegularExpressions;

namespace Multiplayer.Harness;

public enum ErrorScope { Batch, Windowed, Any, Server }

/// One reviewed line of known-errors.txt (G29).
/// OneSidedAllowed is the scope modifier "one-sided": the error may appear on one instance only (ruling A69).
public sealed record KnownError(ErrorScope Scope, string Why, Regex Pattern, int Line, bool OneSidedAllowed = false);

public sealed class KnownErrorsException(int line, string reason) : Exception($"known-errors.txt line {line}: {reason}")
{
    public int Line { get; } = line;
    public string Reason { get; } = reason;
}

/// The list of errors known to be harmless (spec 3.2 "Error rule", 3.12, 2.12). A simulation text is never known.
public sealed class KnownErrors
{
    public const string FileName = "known-errors.txt";

    /// G28, in that order. The driver's expect-no-error unknown keeps the same list (Shared/KnownErrorLines.cs).
    public static readonly IReadOnlyList<string> SimulationTexts = Shared.KnownErrorLines.SimulationTexts;

    private const string Separator = " | ";
    private const string OneSidedModifier = "one-sided";

    public IReadOnlyList<KnownError> Entries { get; }

    private KnownErrors(IReadOnlyList<KnownError> entries) => Entries = entries;

    public static KnownErrors Load(string path) => Parse(File.ReadAllText(path));

    public static KnownErrors Parse(string text)
    {
        var entries = new List<KnownError>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var number = i + 1;
            var line = lines[i].TrimEnd('\r');
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#'))
                continue;

            var first = line.IndexOf(Separator, StringComparison.Ordinal);
            var second = first < 0 ? -1 : line.IndexOf(Separator, first + Separator.Length - 1, StringComparison.Ordinal);
            if (first < 0 || second < 0)
                throw new KnownErrorsException(number, "expected '<scope> | <why> | <regex>'");

            var scopeField = line[..first];
            var scopeText = scopeField.Trim();
            var oneSided = false;
            var comma = scopeField.IndexOf(',');
            if (comma >= 0)
            {
                scopeText = scopeField[..comma].Trim();
                var modifier = scopeField[(comma + 1)..].Trim();
                if (modifier != OneSidedModifier)
                    throw new KnownErrorsException(number, $"unknown scope modifier '{modifier}'");
                oneSided = true;
            }

            var why = line[(first + Separator.Length)..second].Trim();
            var pattern = line[(second + Separator.Length)..];

            var scope = scopeText switch
            {
                "batch" => ErrorScope.Batch,
                "windowed" => ErrorScope.Windowed,
                "any" => ErrorScope.Any,
                "server" => ErrorScope.Server,
                _ => throw new KnownErrorsException(number, $"unknown scope '{scopeText}'")
            };
            if (why.Length == 0)
                throw new KnownErrorsException(number, "empty why");

            Regex regex;
            try
            {
                regex = new Regex(pattern, RegexOptions.CultureInvariant);
            }
            catch (ArgumentException e)
            {
                throw new KnownErrorsException(number, $"bad regex: {e.Message}");
            }

            foreach (var simulation in SimulationTexts)
                if (regex.IsMatch(simulation))
                    throw new KnownErrorsException(number, $"the pattern matches the simulation text '{simulation}'");

            entries.Add(new KnownError(scope, why, regex, number, oneSided));
        }

        return new KnownErrors(entries);
    }

    public static bool IsSimulationText(string text) =>
        SimulationTexts.Any(t => text.Contains(t, StringComparison.Ordinal));

    /// The patterns of the entries that cover this source (Batch or Windowed), in file order: what the rig writes beside
    /// an instance's plan for `expect-no-error unknown` (Shared/KnownErrorLines.cs).
    public IEnumerable<string> PatternsFor(ErrorScope source) =>
        Entries.Where(e => Covers(e, source)).Select(e => e.Pattern.ToString());

    private static bool Covers(KnownError entry, ErrorScope source) =>
        entry.Scope == ErrorScope.Any ? source is ErrorScope.Batch or ErrorScope.Windowed : entry.Scope == source;

    /// The first entry that covers the text for this source (Batch, Windowed or Server), or null. The pattern is
    /// matched against the first line of the text. A simulation text never matches.
    public KnownError? Match(string text, ErrorScope source)
    {
        if (IsSimulationText(text))
            return null;

        var newline = text.IndexOfAny(['\r', '\n']);
        var firstLine = newline < 0 ? text : text[..newline];
        foreach (var entry in Entries)
        {
            if (Covers(entry, source) && entry.Pattern.IsMatch(firstLine))
                return entry;
        }

        return null;
    }
}

/// <summary>Errors that are known for one row only. The row's own failed check is the verdict there: the line says the same
/// as the check, so it must not turn the run `inconclusive` (`error-unknown`) ahead of the failed check (R-SIT6: a missing
/// sitter guard is logged once as `Sitter guard ... is not applied: ...` and `sitter-guards - ok` reads the guard's name).
/// Every other row, the server and the replays treat the line as unknown.</summary>
public static class RowKnownErrors
{
    public static readonly IReadOnlyDictionary<string, Regex> ByScenario = new Dictionary<string, Regex>
    {
        [SitterScenarios.GuardsRow] = new(@"^Sitter guard .+ is not applied: ", RegexOptions.CultureInvariant),
    };

    /// <summary>Whether this scenario lists the error's first line as known for itself. A simulation text never is.</summary>
    public static bool Covers(string? scenario, string text)
    {
        if (scenario == null || !ByScenario.TryGetValue(scenario, out var pattern) || KnownErrors.IsSimulationText(text))
            return false;
        var newline = text.IndexOfAny([(char)13, (char)10]);
        return pattern.IsMatch(newline < 0 ? text : text[..newline]);
    }
}

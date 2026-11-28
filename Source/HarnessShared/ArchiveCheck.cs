using System.Globalization;
using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>The kind of an archive entry: a message, a letter or an archived dialog. Any in a check matches every
/// entry; Any in the facts of an entry is an entry of none of the three kinds, which only a check of kind any counts.
/// </summary>
public enum ArchiveKind { Message, Letter, Dialog, Any }

/// <summary>The target of an expect-archive check: caravan, map or thing with an id, or any with Id 0.</summary>
public sealed record ArchiveSelector(string Kind, int Id);

/// <summary>The arguments of expect-archive: the faction whose archive is read, the kind and the target of the entries
/// it counts, the least and the most count, and the game tick from which entries count. A null Max has no upper bound;
/// a null Since counts every entry. A LetterDef counts only letters of that def, and a LabelWord only entries whose
/// archived label holds that word in any case; both are set for the kind letter only.</summary>
public sealed record ArchiveCheckArgs(int FactionId, ArchiveKind Kind, ArchiveSelector Target, int Min, int? Max,
    int? Since = null, string? LetterDef = null, string? LabelWord = null);

/// <summary>What one archive entry names: its kind, the ids of the world objects its look targets hold, the ids of the
/// things they hold and the uniqueIDs of the maps they lie on, and the game tick it was created at
/// (IArchivable.CreatedTicksGame: a message's startingTick, a letter's arrivalTick, a dialog's createdTick), the def
/// name of a letter (null for another kind) and its archived label.</summary>
public sealed record ArchiveEntryFacts(ArchiveKind Kind, IReadOnlyList<int> WorldObjectIds,
    IReadOnlyList<int> ThingIds, IReadOnlyList<int> MapIds, int CreatedTick = 0, string? LetterDef = null,
    string? Label = null);

/// <summary>What expect-news reads: the History view (the entries the History tab lists) or this PC's letter stack.
/// </summary>
public enum NewsSource { View, Stack }

/// <summary>The match of an expect-news check: any; def with the letter def's name in Text; text with the word in
/// Text; id with the entry's id in Id. Text is empty and Id 0 where the form has none.</summary>
public sealed record NewsMatch(string Kind, string Text, int Id);

/// <summary>The arguments of expect-news: the source, the kind and the match of the entries it counts, and the least
/// and the most count. A null Max has no upper bound.</summary>
public sealed record NewsCheckArgs(NewsSource Source, ArchiveKind Kind, NewsMatch Match, int Min, int? Max);

/// <summary>What one entry of the History view or the letter stack holds: its kind, its id, the def name of a letter
/// (null for another kind) and its archived label.</summary>
public sealed record NewsEntryFacts(ArchiveKind Kind, int Id, string? LetterDef, string Label);

/// <summary>The pure half of expect-archive &lt;faction id&gt; &lt;kind&gt; &lt;target&gt; &lt;min&gt; [max]
/// [def:&lt;LetterDef&gt;] [label:&lt;word&gt;] [since:&lt;game tick&gt;] (world news design 8.2), the item of the f&lt;id&gt;.letters digest field, and the pure half of expect-news &lt;view|stack&gt;
/// &lt;kind&gt; &lt;match&gt; &lt;min&gt; [max] (design 6.8, row WM5). The driver reads the archive, the History view or
/// the letter stack and builds an ArchiveEntryFacts or a NewsEntryFacts per entry.</summary>
public static class ArchiveCheck
{
    private const string Verb = "expect-archive";

    private const string NewsVerb = "expect-news";

    private static readonly string[] Sources = ["view", "stack"];

    private static readonly string[] SourceTexts = ["history view", "letter stack"];

    private static readonly string[] Kinds = ["message", "letter", "dialog", "any"];

    private static readonly string[] Targets = ["caravan", "map", "thing"];

    private const string SincePrefix = "since:";

    private const string DefPrefix = "def:";

    private const string LabelPrefix = "label:";

    /// <summary>The parsed arguments; throws ArgumentException with the refusal text. After the least count come the
    /// optional most count and the optional parts def:&lt;LetterDef&gt;, label:&lt;word&gt; and since:&lt;game tick&gt;,
    /// in that order. def: and label: need the kind letter; since: bounds the count to the entries created at or after
    /// that tick.</summary>
    public static ArchiveCheckArgs Parse(IReadOnlyList<string> args)
    {
        if (args.Count < 4 || args.Count > 8)
            throw new ArgumentException($"{Verb} takes 4 to 8 arguments, got {args.Count}");

        // The optional parts are taken from the end of the list; what stays is the head and the most count.
        var rest = args.Skip(4).ToList();
        int? since = null;
        string? letterDef = null, labelWord = null;
        if (rest.Count > 0 && rest[rest.Count - 1].StartsWith(SincePrefix, StringComparison.Ordinal))
        {
            var last = rest[rest.Count - 1];
            if (!TryCount(last.Substring(SincePrefix.Length), out var tick))
                throw new ArgumentException($"{Verb}: the bound must be since:<game tick of 0 or more>, got '{last}'");
            since = tick;
            rest.RemoveAt(rest.Count - 1);
        }
        if (rest.Count > 0 && rest[rest.Count - 1].StartsWith(LabelPrefix, StringComparison.Ordinal))
        {
            var part = rest[rest.Count - 1];
            if (part.Length == LabelPrefix.Length)
                throw new ArgumentException($"{Verb}: the label must be label:<word>, got '{part}'");
            labelWord = part.Substring(LabelPrefix.Length);
            rest.RemoveAt(rest.Count - 1);
        }
        if (rest.Count > 0 && rest[rest.Count - 1].StartsWith(DefPrefix, StringComparison.Ordinal))
        {
            var part = rest[rest.Count - 1];
            if (part.Length == DefPrefix.Length)
                throw new ArgumentException($"{Verb}: the def must be def:<LetterDef>, got '{part}'");
            letterDef = part.Substring(DefPrefix.Length);
            rest.RemoveAt(rest.Count - 1);
        }
        var misplaced = rest.Count > 0 && (rest[rest.Count - 1].StartsWith(DefPrefix, StringComparison.Ordinal) ||
                                           rest[rest.Count - 1].StartsWith(LabelPrefix, StringComparison.Ordinal));
        if (rest.Count > 1 || misplaced)
        {
            var extra = rest[rest.Count - 1];
            throw new ArgumentException(
                extra.StartsWith(DefPrefix, StringComparison.Ordinal) || extra.StartsWith(LabelPrefix, StringComparison.Ordinal)
                    ? $"{Verb}: the parts must come in the order def:, label:, since:, got '{extra}'"
                    : $"{Verb}: the bound must be since:<game tick of 0 or more>, got '{extra}'");
        }
        if (args.Count > 4)
            args = args.Take(4).Concat(rest).ToList();

        if (!TryCount(args[0], out var faction))
            throw new ArgumentException($"{Verb}: the faction must be a faction id, got '{args[0]}'");

        var kindAt = Array.IndexOf(Kinds, args[1]);
        if (kindAt < 0)
            throw new ArgumentException($"{Verb}: the kind must be message, letter, dialog or any, got '{args[1]}'");

        var target = ParseTarget(args[2]) ?? throw new ArgumentException(
            $"{Verb}: the target must be caravan:<id>, map:<id>, thing:<id> or any, got '{args[2]}'");

        if (!TryCount(args[3], out var min))
            throw new ArgumentException($"{Verb}: the least count must be an integer of 0 or more, got '{args[3]}'");

        int? max = null;
        if (args.Count == 5)
        {
            if (!TryCount(args[4], out var most))
                throw new ArgumentException($"{Verb}: the most count must be an integer of 0 or more, got '{args[4]}'");
            if (most < min)
                throw new ArgumentException($"{Verb}: the most count {most} is below the least count {min}");
            max = most;
        }

        if (letterDef != null && (ArchiveKind)kindAt != ArchiveKind.Letter)
            throw new ArgumentException($"{Verb}: def: needs the kind letter, got '{args[1]}'");
        if (labelWord != null && (ArchiveKind)kindAt != ArchiveKind.Letter)
            throw new ArgumentException($"{Verb}: label: needs the kind letter, got '{args[1]}'");

        return new ArchiveCheckArgs(faction, (ArchiveKind)kindAt, target, min, max, since, letterDef, labelWord);
    }

    /// <summary>Whether the check counts the entry: the entry was created at or after the check's since tick (when it
    /// has one, the rule of archive-census), the kinds agree (or the check's is any) and the entry names the target (or
    /// the target is any).</summary>
    public static bool Matches(ArchiveCheckArgs check, ArchiveEntryFacts entry)
    {
        if (check.Since != null && entry.CreatedTick < check.Since.Value)
            return false;
        if (check.Kind != ArchiveKind.Any && entry.Kind != check.Kind)
            return false;
        var news = new NewsEntryFacts(entry.Kind, 0, entry.LetterDef, entry.Label ?? "");
        if (check.LetterDef != null && !NewsFits(new NewsMatch("def", check.LetterDef, 0), news))
            return false;
        if (check.LabelWord != null && !NewsFits(new NewsMatch("text", check.LabelWord, 0), news))
            return false;
        return check.Target.Kind switch
        {
            "any" => true,
            "caravan" => entry.WorldObjectIds.Contains(check.Target.Id),
            "map" => entry.MapIds.Contains(check.Target.Id),
            "thing" => entry.ThingIds.Contains(check.Target.Id),
            _ => false
        };
    }

    /// <summary>Whether the count lies in min to max; a null max has no upper bound.</summary>
    public static bool Holds(int count, int min, int? max) => count >= min && (max == null || count <= max.Value);

    /// <summary>The text of the check event, for example "faction 16 archive: expected 1 or more message naming
    /// caravan:13, found 0", with " since tick &lt;n&gt;" after the target when the check is bounded.</summary>
    public static string Text(ArchiveCheckArgs check, int count)
    {
        var range = check.Max == null ? Number(check.Min) + " or more" : Number(check.Min) + " to " + Number(check.Max.Value);
        var parts = (check.LetterDef == null ? "" : " def:" + check.LetterDef) +
                    (check.LabelWord == null ? "" : " label:" + check.LabelWord);
        var bound = check.Since == null ? "" : " since tick " + Number(check.Since.Value);
        return "faction " + Number(check.FactionId) + " archive: expected " + range + " " + Kinds[(int)check.Kind] +
               " naming " + TargetText(check.Target) + parts + bound + ", found " + Number(count);
    }

    /// <summary>The item of one letter in the f&lt;id&gt;.letters digest field: Fnv64.OfInts(letterId, defShortHash).
    /// </summary>
    public static ulong LetterItem(int letterId, int defShortHash) => Fnv64.OfInts(letterId, defShortHash);

    /// <summary>The parsed arguments of expect-news; throws ArgumentException with the refusal text. The stack holds
    /// letters only and def matches letters only, so both refuse the kinds message and dialog.</summary>
    public static NewsCheckArgs ParseNews(IReadOnlyList<string> args)
    {
        if (args.Count < 4 || args.Count > 5)
            throw new ArgumentException($"{NewsVerb} takes 4 to 5 arguments, got {args.Count}");

        var sourceAt = Array.IndexOf(Sources, args[0]);
        if (sourceAt < 0)
            throw new ArgumentException($"{NewsVerb}: the source must be view or stack, got '{args[0]}'");

        var kindAt = Array.IndexOf(Kinds, args[1]);
        if (kindAt < 0)
            throw new ArgumentException($"{NewsVerb}: the kind must be message, letter, dialog or any, got '{args[1]}'");
        var kind = (ArchiveKind)kindAt;

        var match = ParseMatch(args[2]) ?? throw new ArgumentException(
            $"{NewsVerb}: the match must be any, def:<letter def>, text:<word> or id:<n>, got '{args[2]}'");

        var source = (NewsSource)sourceAt;
        var lettersOnly = kind is ArchiveKind.Letter or ArchiveKind.Any;
        if (source == NewsSource.Stack && !lettersOnly)
            throw new ArgumentException(
                $"{NewsVerb}: the letter stack holds letters only, so the kind must be letter or any, got '{args[1]}'");
        if (match.Kind == "def" && !lettersOnly)
            throw new ArgumentException(
                $"{NewsVerb}: def:<letter def> matches letters only, so the kind must be letter or any, got '{args[1]}'");

        if (!TryCount(args[3], out var min))
            throw new ArgumentException($"{NewsVerb}: the least count must be an integer of 0 or more, got '{args[3]}'");

        int? max = null;
        if (args.Count == 5)
        {
            if (!TryCount(args[4], out var most))
                throw new ArgumentException($"{NewsVerb}: the most count must be an integer of 0 or more, got '{args[4]}'");
            if (most < min)
                throw new ArgumentException($"{NewsVerb}: the most count {most} is below the least count {min}");
            max = most;
        }

        return new NewsCheckArgs(source, kind, match, min, max);
    }

    /// <summary>Whether the check counts the entry: the kinds agree (or the check's is any) and the entry fits the
    /// match. def compares the letter def's name exactly, text looks for the word in the label in any case, id compares
    /// the entry's id.</summary>
    public static bool MatchesNews(NewsCheckArgs check, NewsEntryFacts entry)
    {
        if (check.Kind != ArchiveKind.Any && entry.Kind != check.Kind)
            return false;
        return NewsFits(check.Match, entry);
    }

    // The def and word comparison of expect-news, which the def: and label: parts of expect-archive reuse.
    private static bool NewsFits(NewsMatch match, NewsEntryFacts entry) => match.Kind switch
    {
        "any" => true,
        "def" => entry.Kind == ArchiveKind.Letter && entry.LetterDef == match.Text,
        "text" => entry.Label.IndexOf(match.Text, StringComparison.OrdinalIgnoreCase) >= 0,
        "id" => entry.Id == match.Id,
        _ => false
    };

    /// <summary>The text of the check event, for example "history view: expected 1 or more message matching
    /// text:aurora, found 0".</summary>
    public static string NewsText(NewsCheckArgs check, int count)
    {
        var range = check.Max == null ? Number(check.Min) + " or more" : Number(check.Min) + " to " + Number(check.Max.Value);
        return SourceTexts[(int)check.Source] + ": expected " + range + " " + Kinds[(int)check.Kind] + " matching " +
               MatchText(check.Match) + ", found " + Number(count);
    }

    private static NewsMatch? ParseMatch(string text)
    {
        if (text == "any")
            return new NewsMatch("any", "", 0);
        var colon = text.IndexOf(':');
        if (colon <= 0 || colon == text.Length - 1)
            return null;
        var value = text.Substring(colon + 1);
        switch (text.Substring(0, colon))
        {
            case "def":
                return new NewsMatch("def", value, 0);
            case "text":
                return new NewsMatch("text", value, 0);
            case "id":
                return TryCount(value, out var id) ? new NewsMatch("id", "", id) : null;
            default:
                return null;
        }
    }

    private static string MatchText(NewsMatch match) => match.Kind switch
    {
        "any" => "any",
        "id" => "id:" + Number(match.Id),
        _ => match.Kind + ":" + match.Text
    };

    private static ArchiveSelector? ParseTarget(string text)
    {
        if (text == "any")
            return new ArchiveSelector("any", 0);
        var colon = text.IndexOf(':');
        if (colon <= 0)
            return null;
        var kind = text.Substring(0, colon);
        if (Array.IndexOf(Targets, kind) < 0 || !TryCount(text.Substring(colon + 1), out var id))
            return null;
        return new ArchiveSelector(kind, id);
    }

    private static string TargetText(ArchiveSelector target) =>
        target.Kind == "any" ? "any" : target.Kind + ":" + Number(target.Id);

    // An integer of 0 or more, digits only.
    private static bool TryCount(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

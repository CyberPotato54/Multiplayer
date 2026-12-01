#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Exchange;

/// <summary>
/// The player texts of the gift by pod (S9). Languages/ is an upstream submodule that the fork cannot add keys to, so the
/// texts live here, in English; every client makes the letter text from them.
/// </summary>
public static class GiftTexts
{
    public const string WindowTitle = "Add a note to the gift?";

    /// <summary>{0} is the receiving colony.</summary>
    public const string Hint = "A few words for {0}";

    public const string SendWithNote = "Send with note";
    public const string SendWithoutNote = "Send without note";
    public const string Cancel = "Cancel";

    /// <summary>{0} is the sending colony.</summary>
    public const string LetterLabel = "A gift from {0}";

    /// <summary>{0} is the sending colony.</summary>
    public const string LetterIntro = "{0} sent you a gift by pod.";

    /// <summary>{0} is the contents list.</summary>
    public const string LetterContents = "Contents: {0}.";

    /// <summary>{0} is the cleaned note.</summary>
    public const string LetterNote = "Their note: \"{0}\"";

    public const string Nothing = "nothing you can see";

    /// <summary>{0} is the number of colonists.</summary>
    public const string Colonists = "{0} colonists";

    /// <summary>The kinds named in the contents list before it says how many more there are.</summary>
    public const int MaxKinds = 6;

    // The names and the note are typed by players and shown in a letter on every client: they go through GiftNoteRule so
    // no Unity tag in them is parsed.
    public static string Label(string sender) => string.Format(LetterLabel, GiftNoteRule.ColonyName(sender));

    /// <summary>The letter text: the intro, a blank line, the contents, and with a note a blank line and the note.</summary>
    public static string Text(string sender, string contents, string note)
    {
        var text = string.Format(LetterIntro, GiftNoteRule.ColonyName(sender)) + "\n\n" +
                   string.Format(LetterContents, contents);
        var cleanNote = GiftNoteRule.Clean(note);
        if (cleanNote.Length > 0)
            text += "\n\n" + string.Format(LetterNote, cleanNote);
        return text;
    }

    /// <summary>
    /// The contents list: the colonists first, then up to <see cref="MaxKinds"/> kinds as "count label" sorted by def name
    /// (ordinal), then "and N more kinds". The order of the given items does not matter. Nothing at all reads "nothing you
    /// can see".
    /// </summary>
    public static string Contents(IEnumerable<(string defName, string label, int count)> items, int colonists)
    {
        var kinds = items.Where(i => i.count > 0).OrderBy(i => i.defName, StringComparer.Ordinal).ToList();
        var parts = new List<string>();
        if (colonists > 0)
            parts.Add(string.Format(Colonists, colonists));
        foreach (var kind in kinds.Take(MaxKinds))
            parts.Add(kind.count + " " + kind.label);

        var more = kinds.Count - MaxKinds;
        if (more > 0)
            parts.Add(more == 1 ? "and 1 more kind" : "and " + more + " more kinds");

        return parts.Count == 0 ? Nothing : string.Join(", ", parts);
    }

    /// <summary>Every text, for the tests.</summary>
    public static readonly string[] All =
    {
        WindowTitle, Hint, SendWithNote, SendWithoutNote, Cancel, LetterLabel, LetterIntro, LetterContents, LetterNote,
        Nothing, Colonists,
    };
}

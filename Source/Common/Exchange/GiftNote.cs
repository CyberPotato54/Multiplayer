#nullable enable
namespace Multiplayer.Common.Exchange;

/// <summary>
/// The note of a gift by pod (S9). One pure function cleans it: the sender's window shows the cleaned text with a live
/// counter, and every client runs the same function on the command's payload, so an oversized or odd note from a modified
/// client is cut the same way everywhere and never refused.
/// </summary>
public static class GiftNoteRule
{
    public const int MaxLength = 120;

    /// <summary>The longest colony name a letter, a message or a window of this stream shows to another player.</summary>
    public const int MaxColonyNameLength = 60;

    // Two parsers read the text of a letter. Unity parses <color>, <size> and similar tags, so the angle brackets become
    // look-alike characters (U+2039, U+203A). RimWorld's ColoredText.Resolve parses the tags (*Name) and (*Name=arg) up to
    // (/Name) (ColoredText.cs, TagRegex and TagStartString), so a "(" that starts "(*" or "(/" becomes the fullwidth
    // parenthesis U+FF08; other parentheses stay. The player texts here are arguments of string.Format and are joined by
    // concatenation, so no "{0}" in them is parsed again. A plain character map: the same text on every client and in
    // every culture, one character for one, so the 120 character cap counts after cleaning.
    private const char LeftLookAlike = '‹', RightLookAlike = '›', FullwidthParen = '（';

    // Bidi controls and zero-width characters make a text read in another order or hide characters: they are dropped.
    private static bool IsInvisibleFormat(char c) =>
        (c >= '​' && c <= '‏') || (c >= '‪' && c <= '‮') || (c >= '⁦' && c <= '⁩') ||
        c == '﻿';

    // The cleaned text: control characters and white space become one space, runs collapse, the markup is defanged. The
    // end is trimmed. No length cap.
    private static string Normalize(string input)
    {
        // First pass: the invisible characters go, so that none can sit between the two characters of a tag start and hide
        // it from the second pass, which maps the markup. Two passes make the function idempotent.
        var kept = new System.Text.StringBuilder(input.Length);
        foreach (var c in input)
            if (!IsInvisibleFormat(c))
                kept.Append(c);
        var raw = kept.ToString();

        var sb = new System.Text.StringBuilder(raw.Length);
        var lastSpace = true;
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            char ch;
            if (char.IsControl(c) || char.IsWhiteSpace(c)) ch = ' ';
            else if (c == '<') ch = LeftLookAlike;
            else if (c == '>') ch = RightLookAlike;
            else if (c == '(' && i + 1 < raw.Length && (raw[i + 1] == '*' || raw[i + 1] == '/')) ch = FullwidthParen;
            else ch = c;

            if (ch == ' ')
            {
                if (lastSpace) continue;
                lastSpace = true;
            }
            else
            {
                lastSpace = false;
            }

            sb.Append(ch);
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// A colony name, or any other text a player typed, for a letter, a message or a window: control characters and line
    /// breaks become a space, runs of spaces collapse, the ends are trimmed and the markup of Unity and RimWorld is
    /// defanged. It has no length cap. Null gives "".
    /// </summary>
    public static string CleanName(string? raw) => string.IsNullOrEmpty(raw) ? "" : Normalize(raw!);

    /// <summary>
    /// <see cref="CleanName"/>, cut to <see cref="MaxLength"/> characters on a character boundary (never inside a
    /// surrogate pair). Null gives "".
    /// </summary>
    public static string Clean(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";

        var s = Normalize(raw!);
        if (s.Length <= MaxLength) return s;

        var cut = MaxLength;
        if (char.IsHighSurrogate(s[cut - 1])) cut--;
        return s.Substring(0, cut).TrimEnd();
    }

    /// <summary>
    /// A colony name for a text that another player reads: <see cref="CleanName"/> cut to
    /// <see cref="MaxColonyNameLength"/> characters without splitting a surrogate pair.
    /// </summary>
    public static string ColonyName(string? raw)
    {
        var s = CleanName(raw);
        if (s.Length <= MaxColonyNameLength) return s;

        var cut = MaxColonyNameLength;
        if (char.IsHighSurrogate(s[cut - 1])) cut--;
        return s.Substring(0, cut).TrimEnd();
    }
}

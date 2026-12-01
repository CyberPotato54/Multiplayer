using Multiplayer.Common.Exchange;

namespace Multiplayer.Common.Social;

/// <summary>
/// Text that a player typed and that other players read through the social features (a board line, a play date note, a knock,
/// a colony label in a distress call or a chronicle). One cleaner for all of them: <see cref="GiftNoteRule.CleanName"/>, so
/// control characters and zero-width characters go, runs of spaces collapse, and the markup of Unity (angle brackets) and of
/// RimWorld ("(*" and "(/") is defanged. The server cleans before it stores or relays, and every place that draws the text
/// cleans it again, which changes nothing (the function is idempotent).
/// </summary>
public static class PlayerText
{
    /// <summary>The cleaned text, cut to max characters on a character boundary. Null gives "".</summary>
    public static string Clean(string? raw, int max)
    {
        var text = GiftNoteRule.CleanName(raw);
        if (text.Length <= max) return text;
        var cut = max;
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1])) cut--;
        return text.Substring(0, cut).TrimEnd();
    }

    /// <summary>
    /// The name of a new colony, as the synced creation command stores it: <see cref="GiftNoteRule.ColonyName"/> (cleaned,
    /// at most 60 characters), or "Colony" when nothing is left. A pure function of the typed text, with no culture and no
    /// clock in it, so every client that runs the command stores the same name.
    /// </summary>
    public static string NewColonyName(string? typed)
    {
        var name = GiftNoteRule.ColonyName(typed);
        return name.Length == 0 ? "Colony" : name;
    }

    /// <summary>The cleaned text with no cap, for drawing.</summary>
    public static string Show(string? raw) => GiftNoteRule.CleanName(raw);
}

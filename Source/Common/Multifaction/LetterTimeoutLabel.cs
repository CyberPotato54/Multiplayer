using System;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The hours at the end of a timed letter's label (" (3h)"), moved from the clock the viewer is on to the clock the letter
/// is stamped on (v0.1.3, A596). Pure.
/// </summary>
public static class LetterTimeoutLabel
{
    /// <summary>
    /// The label with its trailing hours rewritten. The hours the game wrote are computed from viewTicksLeft with the same
    /// rounding as the game (ChoiceLetterBadgeText.LabelHours); when the label does not end with exactly that text
    /// (another mod changed it) the label is returned unchanged.
    /// </summary>
    public static string Rewrite(string label, int viewTicksLeft, int ownTicksLeft, string unit)
    {
        var oldHours = ChoiceLetterBadgeText.LabelHours(viewTicksLeft);
        var newHours = ChoiceLetterBadgeText.LabelHours(ownTicksLeft);
        if (oldHours == newHours) return label;

        var oldTail = " (" + oldHours + unit + ")";
        if (!label.EndsWith(oldTail, StringComparison.Ordinal)) return label;

        return label.Substring(0, label.Length - oldTail.Length) + " (" + newHours + unit + ")";
    }
}

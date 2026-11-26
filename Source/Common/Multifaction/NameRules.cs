namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The rule for names that players give to a faction or a colony: after trimming, 1 to 40 characters, no control
/// character and none of the characters in <see cref="ForbiddenCharacters"/>. It compares character values only, so
/// the answer is the same under every culture.
/// </summary>
public static class NameRules
{
    public const int MaxLength = 40;
    public const string ForbiddenCharacters = "<>:\"/\\|?*[]{}";

    /// <summary>
    /// Returns whether the name is acceptable. <paramref name="trimmed"/> is the trimmed name, or an empty string
    /// for null, in every case.
    /// </summary>
    public static bool Check(string? name, out string trimmed)
    {
        trimmed = name?.Trim() ?? "";

        if (name == null || trimmed.Length < 1 || trimmed.Length > MaxLength)
            return false;

        foreach (var c in trimmed)
        {
            if (c < ' ' || c == '\u007F' || ForbiddenCharacters.IndexOf(c) >= 0)
                return false;
        }

        return true;
    }
}

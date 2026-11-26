using System;

namespace Multiplayer.Common;

public enum PasswordCheck { Ok, TooShort, TooLong, ControlCharacter, SameAsName, SameAsServerPassword, Common }

public static class PasswordRules
{
    public const int MinLength = 12, MaxLength = 128;

    /// <summary>The first failing rule wins, in the order of <see cref="PasswordCheck"/>. serverPassword may be null.</summary>
    public static PasswordCheck Check(string? password, string name, string? serverPassword)
    {
        if (password == null || password.Length < MinLength) return PasswordCheck.TooShort;
        if (password.Length > MaxLength) return PasswordCheck.TooLong;
        foreach (var c in password)
            if (char.IsControl(c)) return PasswordCheck.ControlCharacter;
        if (string.Equals(password, name, StringComparison.OrdinalIgnoreCase)) return PasswordCheck.SameAsName;
        if (serverPassword != null && PasswordHash.FixedTimeEquals(password, serverPassword))
            return PasswordCheck.SameAsServerPassword;
        if (CommonPasswords.IsCommon(password)) return PasswordCheck.Common;
        return PasswordCheck.Ok;
    }
}

using System;

namespace Multiplayer.Common;

public enum SettingsProblemKind
{
    SyntaxError,
    UnknownKey,
    UnknownTable,
    WrongType,
    OutOfRange,
    ValueNotAllowed,
    TooLong,
    TooManyEntries,
    NameDoesNotMatchTable,
    HashDoesNotParse,
    AdminWithoutLogin,
    UnsupportedVersion,
    ServerPasswordTooLongForAccounts,
    FileNotFound,
    MissingTable,
    Unreadable,
    PlaceholderPassword,
    VerifierDoesNotParse,
    PasswordAndVerifier
}

/// <summary>
/// One problem in a settings file. It names the file, the line, the table and the key, and never a value, so it is safe
/// to log and to show.
/// </summary>
public sealed record SettingsProblem(string File, int? Line, string? Table, string? Key, SettingsProblemKind Kind)
{
    public string Render()
    {
        var text = File;
        if (Line != null && Key == null) text += ", line " + Line.Value;

        if (Table != null && Key != null) text += ", " + Table + "." + Key;
        else if (Table != null) text += ", " + Table;
        else if (Key != null) text += ", " + Key;

        return text + ": " + Phrase(Kind);
    }

    private static string Phrase(SettingsProblemKind kind) => kind switch
    {
        SettingsProblemKind.SyntaxError => "syntax error",
        SettingsProblemKind.UnknownKey => "unknown key",
        SettingsProblemKind.UnknownTable => "unknown table",
        SettingsProblemKind.WrongType => "wrong type",
        SettingsProblemKind.OutOfRange => "out of range",
        SettingsProblemKind.ValueNotAllowed => "value not allowed",
        SettingsProblemKind.TooLong => "too long",
        SettingsProblemKind.TooManyEntries => "too many entries",
        SettingsProblemKind.NameDoesNotMatchTable => "name does not match its table",
        SettingsProblemKind.HashDoesNotParse => "hash does not parse",
        SettingsProblemKind.AdminWithoutLogin => "admin without a login",
        SettingsProblemKind.UnsupportedVersion => "unsupported version",
        SettingsProblemKind.ServerPasswordTooLongForAccounts => "server password too long for accounts",
        SettingsProblemKind.FileNotFound => "file not found",
        SettingsProblemKind.MissingTable => "missing table",
        SettingsProblemKind.Unreadable => "unreadable",
        SettingsProblemKind.PlaceholderPassword => "still the example's placeholder",
        SettingsProblemKind.VerifierDoesNotParse => "verifier does not parse",
        SettingsProblemKind.PasswordAndVerifier => "password and passwordVerifier are both set",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class SettingsProblemTest
{
    private static readonly (SettingsProblemKind Kind, string Phrase)[] Phrases =
    [
        (SettingsProblemKind.SyntaxError, "syntax error"),
        (SettingsProblemKind.UnknownKey, "unknown key"),
        (SettingsProblemKind.UnknownTable, "unknown table"),
        (SettingsProblemKind.WrongType, "wrong type"),
        (SettingsProblemKind.OutOfRange, "out of range"),
        (SettingsProblemKind.ValueNotAllowed, "value not allowed"),
        (SettingsProblemKind.TooLong, "too long"),
        (SettingsProblemKind.TooManyEntries, "too many entries"),
        (SettingsProblemKind.NameDoesNotMatchTable, "name does not match its table"),
        (SettingsProblemKind.HashDoesNotParse, "hash does not parse"),
        (SettingsProblemKind.AdminWithoutLogin, "admin without a login"),
        (SettingsProblemKind.UnsupportedVersion, "unsupported version"),
        (SettingsProblemKind.ServerPasswordTooLongForAccounts, "server password too long for accounts"),
        (SettingsProblemKind.FileNotFound, "file not found"),
        (SettingsProblemKind.MissingTable, "missing table"),
        (SettingsProblemKind.Unreadable, "unreadable"),
        (SettingsProblemKind.PlaceholderPassword, "still the example's placeholder"),
        (SettingsProblemKind.VerifierDoesNotParse, "verifier does not parse"),
        (SettingsProblemKind.PasswordAndVerifier, "password and passwordVerifier are both set"),
    ];

    [Test]
    public void Render_GivesEachForm()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new SettingsProblem("settings.toml", 14, null, null, SettingsProblemKind.SyntaxError).Render(),
                Is.EqualTo("settings.toml, line 14: syntax error"));
            Assert.That(new SettingsProblem("players.toml", null, "players.bob", "admin",
                SettingsProblemKind.AdminWithoutLogin).Render(),
                Is.EqualTo("players.toml, players.bob.admin: admin without a login"));
            Assert.That(new SettingsProblem("settings.toml", 2, "identity", null, SettingsProblemKind.UnknownKey).Render(),
                Is.EqualTo("settings.toml, line 2, identity: unknown key"));
            Assert.That(new SettingsProblem("settings.toml", null, null, "password",
                SettingsProblemKind.ServerPasswordTooLongForAccounts).Render(),
                Is.EqualTo("settings.toml, password: server password too long for accounts"));
            Assert.That(new SettingsProblem("players.toml", null, null, null, SettingsProblemKind.FileNotFound).Render(),
                Is.EqualTo("players.toml: file not found"));
            Assert.That(new SettingsProblem("settings.toml", null, "identity", null, SettingsProblemKind.MissingTable).Render(),
                Is.EqualTo("settings.toml, identity: missing table"));
        });
    }

    [Test]
    public void EachKind_RendersItsPhrase()
    {
        Assert.That(Phrases, Has.Length.EqualTo(19));
        Assert.That(Enum.GetValues<SettingsProblemKind>(), Has.Length.EqualTo(19));
        foreach (var (kind, phrase) in Phrases)
            Assert.That(new SettingsProblem("f", null, null, null, kind).Render(), Is.EqualTo("f: " + phrase));
    }

    [Test]
    public void Render_WithALineAndAKey_PrintsNoLine()
    {
        Assert.That(new SettingsProblem("f", 3, "t", "k", SettingsProblemKind.OutOfRange).Render(),
            Is.EqualTo("f, t.k: out of range"));
    }
}

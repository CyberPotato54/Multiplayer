using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class AccountFileTest
{
    private static readonly string HashA = PasswordHash.Format(300000, new byte[16], new byte[32]);
    private static readonly string Device = Convert.ToBase64String(new byte[32]);

    private static readonly string SpecExample = $"""
        # players.toml: one entry per player. The server rewrites this file.
        # Hand edits: see "Editing players.toml" in docs/hosting-unraid.md.
        version = 1

        [players.dylan]
        name = "Dylan"
        hash = "{HashA}"
        passwordSet = "2026-11-20"
        devices = ["{Device}"]
        admin = true
        created = "2026-11-20"

        [players.alice]
        name = "Alice"
        hash = "{HashA}"
        passwordSet = "2026-11-21"
        created = "2026-11-21"

        [players.bob]
        name = "Bob"
        created = "2026-11-22"

        [players.mallory]
        name = "Mallory"
        banned = true
        banReason = "griefing"
        created = "2026-11-22"
        """.ReplaceLineEndings("\n");

    private static string Entry(string line5) =>
        "version = 1\n\n[players.bob]\nname = \"Bob\"\n" + line5 + "\n";

    private static SettingsProblem? Parse(string text) => AccountFile.Parse(text, out _);

    [Test]
    public void SpecExample_RoundTrips()
    {
        Assert.That(AccountFile.Parse(SpecExample, out var accounts), Is.Null);
        Assert.That(accounts.Select(a => a.Key), Is.EqualTo(new[] { "alice", "bob", "dylan", "mallory" }));
        var dylan = accounts.Single(a => a.Key == "dylan");
        Assert.That(dylan.Admin, Is.True);
        Assert.That(dylan.HasPassword, Is.True);
        Assert.That(dylan.Devices, Is.EqualTo(new[] { Device }));
        Assert.That(accounts.Single(a => a.Key == "bob").HasPassword, Is.False);
        var mallory = accounts.Single(a => a.Key == "mallory");
        Assert.That((mallory.Banned, mallory.BanReason), Is.EqualTo((true, "griefing")));

        Assert.That(AccountFile.Parse(AccountFile.Serialize(accounts), out var again), Is.Null);
        Assert.That(again, Has.Count.EqualTo(accounts.Count));
        for (var i = 0; i < accounts.Count; i++)
        {
            Assert.That(again[i].Devices, Is.EqualTo(accounts[i].Devices));
            Assert.That(again[i] with { DeviceHashes = null }, Is.EqualTo(accounts[i] with { DeviceHashes = null }));
        }
    }

    [Test]
    public void Rule_IsAProblemNamingTheEntry()
    {
        var nine = string.Join(", ", Enumerable.Repeat("\"" + Device + "\"", 9));
        var cases = new (string Line5, SettingsProblemKind Kind, int? Line, string? Table, string? Key, string? Render)[]
        {
            ("colour = \"x\"", SettingsProblemKind.UnknownKey, 5, "players.bob", null,
                "players.toml, line 5, players.bob: unknown key"),
            ("password = \"x\"", SettingsProblemKind.UnknownKey, 5, "players.bob", null, null),
            ("hash = \"nope\"", SettingsProblemKind.HashDoesNotParse, null, "players.bob", "hash", null),
            ("passwordSet = \"2026-11-20\"", SettingsProblemKind.ValueNotAllowed, null, "players.bob", "passwordSet", null),
            ("banReason = \"" + new string('x', 101) + "\"", SettingsProblemKind.TooLong, null, "players.bob", "banReason", null),
            ("banReason = \"a\\tb\"", SettingsProblemKind.ValueNotAllowed, null, "players.bob", "banReason", null),
            ("admin = true", SettingsProblemKind.AdminWithoutLogin, null, "players.bob", "admin",
                "players.toml, players.bob.admin: admin without a login"),
            ("admin = \"yes\"", SettingsProblemKind.WrongType, null, "players.bob", "admin", null),
            ("name = = 3", SettingsProblemKind.SyntaxError, 5, null, null, null),
            ("hash = \"" + HashA + "\"\ndevices = [\"not base64\"]", SettingsProblemKind.ValueNotAllowed, null,
                "players.bob", "devices", null),
            ("hash = \"" + HashA + "\"\ndevices = [" + nine + "]", SettingsProblemKind.TooManyEntries, null,
                "players.bob", "devices", null),
        };
        foreach (var c in cases)
        {
            var p = Parse(Entry(c.Line5));
            Assert.That(p, Is.Not.Null, c.Line5);
            Assert.That(p!.Kind, Is.EqualTo(c.Kind), c.Line5);
            if (c.Line != null) Assert.That(p.Line, Is.EqualTo(c.Line), c.Line5);
            if (c.Kind != SettingsProblemKind.SyntaxError)
            {
                Assert.That(p.Table, Is.EqualTo(c.Table), c.Line5);
                Assert.That(p.Key, Is.EqualTo(c.Key), c.Line5);
            }

            if (c.Render != null) Assert.That(p.Render(), Is.EqualTo(c.Render), c.Line5);
        }
    }

    private static string ScramText() =>
        ScramVerifier.FromSaltedPassword(300000, new byte[16], new byte[32]).Format();

    [Test]
    public void Parse_AcceptsAScramHash()
    {
        var text = ScramText();
        Assert.That(Parse(Entry($"hash = \"{text}\"")), Is.Null);
        AccountFile.Parse(Entry($"hash = \"{text}\""), out var accounts);
        Assert.That(accounts.Single().Hash, Is.EqualTo(text));
    }

    [Test]
    public void Parse_AcceptsAPbkdf2Hash()
    {
        Assert.That(Parse(Entry($"hash = \"{HashA}\"")), Is.Null);
    }

    [Test]
    public void Parse_RefusesABrokenScramHash()
    {
        var broken = ScramText().Replace("$300000$", "$12$");
        var problem = Parse(Entry($"hash = \"{broken}\""));
        Assert.That(problem?.Kind, Is.EqualTo(SettingsProblemKind.HashDoesNotParse));
        Assert.That(problem!.Key, Is.EqualTo("hash"));
    }

    [Test]
    public void Serialize_KeepsTheHashText()
    {
        var text = ScramText();
        var back = AccountFile.Serialize([new Account("bob", "Bob", text)]);
        Assert.That(back, Does.Contain($"hash = \"{text}\""));
        AccountFile.Parse(back, out var accounts);
        Assert.That(accounts.Single().Hash, Is.EqualTo(text));
    }

    [Test]
    public void NameThatDoesNotMatchItsTable_IsAProblem()
    {
        var p = Parse("version = 1\n\n[players.bob]\nname = \"Robert\"\n");
        Assert.That(p!.Kind, Is.EqualTo(SettingsProblemKind.NameDoesNotMatchTable));
        Assert.That(p.Key, Is.EqualTo("name"));
        Assert.That(p.Table, Is.EqualTo("players.bob"));
    }

    [Test]
    public void DevicesWithoutAHash_AreDropped()
    {
        var text = "version = 1\n\n[players.bob]\nname = \"Bob\"\ndevices = [\"" + Device + "\"]\n";
        Assert.That(AccountFile.Parse(text, out var accounts), Is.Null);
        Assert.That(accounts.Single().Devices, Is.Empty);
        Assert.That(AccountFile.Serialize(accounts), Does.Not.Contain("devices"));
    }

    [Test]
    public void FileLevelRules()
    {
        var v2 = Parse("version = 2\n");
        Assert.That((v2!.Kind, v2.Key), Is.EqualTo((SettingsProblemKind.UnsupportedVersion, "version")));
        Assert.That(Parse("version = \"1\"\n")!.Kind, Is.EqualTo(SettingsProblemKind.WrongType));

        var other = Parse("version = 1\n\n[other]\nx = 1\n");
        Assert.That((other!.Kind, other.Line), Is.EqualTo((SettingsProblemKind.UnknownTable, (int?)3)));

        var upper = Parse("version = 1\n\n[players.Bob]\nname = \"Bob\"\n");
        Assert.That((upper!.Kind, upper.Line, upper.Table),
            Is.EqualTo((SettingsProblemKind.NameDoesNotMatchTable, (int?)3, (string?)null)));
    }

    [Test]
    public void TableNameWithATrailingLineFeed_IsAProblem()
    {
        var p = Parse("version = 1\n\n[players.\"bob\\n\"]\nname = \"Bob\"\n");
        Assert.That(p!.Kind, Is.EqualTo(SettingsProblemKind.NameDoesNotMatchTable));
    }

    [Test]
    public void FileLevelRulesComeFirst()
    {
        var p = Parse("version = 2\n\n[players.bob]\nname = \"Bob\"\nadmin = \"yes\"\n");
        Assert.That(p!.Kind, Is.EqualTo(SettingsProblemKind.UnsupportedVersion));
    }

    [Test]
    public void MissingVersion_ReadsAsVersion1()
    {
        var text = SpecExample.Replace("version = 1\n", "");
        Assert.That(text, Does.Not.Contain("version"));
        Assert.That(AccountFile.Parse(text, out var accounts), Is.Null);
        Assert.That(accounts, Has.Count.EqualTo(4));
    }

    [Test]
    public void MissingName_UsesTheKey()
    {
        Assert.That(AccountFile.Parse("[players.bob]\ncreated = \"2026-11-22\"\n", out var accounts), Is.Null);
        Assert.That(accounts.Single().Name, Is.EqualTo("bob"));
    }

    [Test]
    public void TooManyEntries_IsAProblem()
    {
        static string File(int n) =>
            "version = 1\n" + string.Concat(Enumerable.Range(0, n).Select(i => $"\n[players.u{i:D4}]\n"));

        Assert.That(AccountFile.Parse(File(256), out var accounts), Is.Null);
        Assert.That(accounts, Has.Count.EqualTo(256));
        var p = Parse(File(257));
        Assert.That(p!.Kind, Is.EqualTo(SettingsProblemKind.TooManyEntries));
        Assert.That(p.Render(), Is.EqualTo("players.toml: too many entries"));
    }

    [Test]
    public void Rendering_HoldsNoValueFromTheFile()
    {
        var files = new[]
        {
            "version = 1\n\n[players.bob]\nname = \"Bob\"\npassword = \"MARKER7731\"\n",
            "version = 1\n\n[players.bob]\nname = \"Bob\"\nbanReason = \"MARKER7731\\t\"\n",
            "version = 1\n\n[players.bob]\nname = \"Bob\"\nMARKER7731 = 1\n",
        };
        foreach (var text in files)
        {
            var p = Parse(text);
            Assert.That(p, Is.Not.Null);
            Assert.That(p!.Render(), Does.Not.Contain("MARKER7731"));
        }
    }

    [Test]
    public void BanReason_WithQuotesBackslashesHashEqualsAndNonAscii_RoundTrips()
    {
        const string reason = "say \"hi\" \\ # = é";
        var account = new Account("mal", "Mal", Banned: true, BanReason: reason);
        Assert.That(AccountFile.Parse(AccountFile.Serialize(new[] { account }), out var back), Is.Null);
        Assert.That(back.Single().BanReason, Is.EqualTo(reason));
    }

    [Test]
    public void IsValidBanReason()
    {
        Assert.That(AccountFile.IsValidBanReason(null), Is.True);
        Assert.That(AccountFile.IsValidBanReason(new string('x', 100)), Is.True);
        Assert.That(AccountFile.IsValidBanReason(new string('x', 101)), Is.False);
        Assert.That(AccountFile.IsValidBanReason("a\nb"), Is.False);
    }

    [Test]
    public void Serialize_WritesTheHeaderAndKeyOrder()
    {
        var accounts = new[]
        {
            new Account("bob", "Bob"),
            new Account("alice", "Alice", HashA, "2026-11-21", DeviceHashes: new[] { Device }, Created: "2026-11-21"),
        };
        var text = AccountFile.Serialize(accounts);
        Assert.That(text, Does.StartWith(
            "# players.toml: one entry per player. The server rewrites this file.\n"
            + "# Hand edits: see \"Editing players.toml\" in docs/hosting-unraid.md.\n"
            + "version = 1\n"));
        Assert.That(text.IndexOf("[players.alice]", StringComparison.Ordinal),
            Is.LessThan(text.IndexOf("[players.bob]", StringComparison.Ordinal)));
        var hash = text.IndexOf("\nhash = ", StringComparison.Ordinal);
        var set = text.IndexOf("\npasswordSet = ", StringComparison.Ordinal);
        var devices = text.IndexOf("\ndevices = ", StringComparison.Ordinal);
        var created = text.IndexOf("\ncreated = ", StringComparison.Ordinal);
        Assert.That(hash, Is.LessThan(set));
        Assert.That(set, Is.LessThan(devices));
        Assert.That(devices, Is.LessThan(created));
        Assert.That(text, Does.EndWith("\n\n"));
    }

    [Test]
    public void CrlfFile_ReadsTheSameAccounts()
    {
        Assert.That(AccountFile.Parse(SpecExample, out var lf), Is.Null);
        Assert.That(AccountFile.Parse(SpecExample.Replace("\n", "\r\n"), out var crlf), Is.Null);
        static object Fields(Account a) => (a.Key, a.Name, a.Hash, a.PasswordSet, a.Admin, a.Banned, a.BanReason,
            a.Created, string.Join(",", a.Devices));
        Assert.That(crlf.Select(Fields), Is.EqualTo(lf.Select(Fields)));
    }

    [TestCase("players = 1", SettingsProblemKind.WrongType, "players", 1)]
    [TestCase("[players]\nbob = 1", SettingsProblemKind.WrongType, null, 2)]
    [TestCase("colour = 1", SettingsProblemKind.UnknownKey, null, 1)]
    [TestCase("[extra]", SettingsProblemKind.UnknownTable, null, 1)]
    public void FileLevelRules_AreProblems(string text, SettingsProblemKind kind, string? key, int line)
    {
        var problem = Parse(text);
        Assert.That(problem, Is.Not.Null);
        Assert.That(problem!.Kind, Is.EqualTo(kind));
        Assert.That(problem.Key, Is.EqualTo(key));
        if (key == null) Assert.That(problem.Line, Is.EqualTo(line));
    }
}

using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class IdentitySettingsTest
{
    [TearDown]
    public void TearDown()
    {
        MultiplayerServer.instance = null;
    }

    private static SettingsRead Read(string text) => SettingsFile.Read(text);

    [Test]
    public void NoTables_GivesDefaults()
    {
        var id = Read("gameName = \"T\"\n").Tables.Identity;

        Assert.That(id.Accounts, Is.False);
        Assert.That(id.TablePresent, Is.False);
        Assert.That(id.MaxAccounts, Is.EqualTo(32));
        Assert.That(id.Factions, Is.EqualTo(FactionMemoryMode.Off));
        Assert.That(id.JoinMessage, Is.Empty);
    }

    [Test]
    public void NoIdentityOrJoinTable_ReturnsTheDefaultInstance()
    {
        var read = Read("gameName = \"T\"\n");

        Assert.That(read.Tables.Identity, Is.SameAs(IdentitySettings.Default));
    }

    [Test]
    public void EachKey_IsRead()
    {
        var read = Read("[identity]\naccounts = true\nmaxAccounts = 16\nfactions = \"owned\"\n\n[join]\nmessage = [\"a\", \"b\"]\n");

        Assert.That(read.Problem, Is.Null);
        var id = read.Tables.Identity;
        Assert.That(id.Accounts, Is.True);
        Assert.That(id.MaxAccounts, Is.EqualTo(16));
        Assert.That(id.Factions, Is.EqualTo(FactionMemoryMode.Owned));
        Assert.That(id.JoinMessage, Is.EqualTo(new[] { "a", "b" }));
        Assert.That(id.TablePresent, Is.True);
    }

    [Test]
    public void UnknownKey_IsAProblemNamingTheTable()
    {
        var problem = Read("[identity]\ncolour = 1\n").Problem;

        Assert.That(problem, Is.Not.Null);
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.UnknownKey));
        Assert.That(problem.Table, Is.EqualTo("identity"));
        Assert.That(problem.Line, Is.EqualTo(2));
        Assert.That(problem.Key, Is.Null);
        Assert.That(problem.Render(), Is.EqualTo("settings.toml, line 2, identity: unknown key"));
    }

    [Test]
    public void BadEnumName_IsAProblemNamingTheTable()
    {
        var problem = Read("[identity]\nfactions = \"Mine\"\n").Problem;

        Assert.That(problem, Is.Not.Null);
        Assert.That(problem!.Table, Is.EqualTo("identity"));
        Assert.That(problem.Key, Is.EqualTo("factions"));
        Assert.That(problem.Render(), Does.Not.Contain("Mine"));
    }

    [TestCase(0)]
    [TestCase(257)]
    public void MaxAccountsOutOfRange_IsAProblem(int n)
    {
        var problem = Read($"[identity]\nmaxAccounts = {n}\n").Problem;

        Assert.That(problem, Is.Not.Null);
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.OutOfRange));
        Assert.That(problem.Key, Is.EqualTo("maxAccounts"));
    }

    [Test]
    public void SixMessageLines_IsAProblem()
    {
        var problem = Read("[join]\nmessage = [\"1\", \"2\", \"3\", \"4\", \"5\", \"6\"]\n").Problem;

        Assert.That(problem, Is.Not.Null);
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.TooManyEntries));
        Assert.That(problem.Table, Is.EqualTo("join"));
    }

    [Test]
    public void MessageLineOf201_IsAProblem()
    {
        var problem = Read($"[join]\nmessage = [\"{new string('x', 201)}\"]\n").Problem;

        Assert.That(problem, Is.Not.Null);
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.TooLong));
    }

    private static string PasswordText(int length, bool accounts, bool hasPassword = true) =>
        $"hasPassword = {(hasPassword ? "true" : "false")}\npassword = \"{new string('p', length)}\"\n" +
        $"[identity]\naccounts = {(accounts ? "true" : "false")}\n";

    [Test]
    public void ServerPasswordOf128_WithAccounts_IsAProblem()
    {
        var read = Read(PasswordText(128, true));

        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.Identity.CheckAgainst(read.Flat)!.Render(),
            Is.EqualTo("settings.toml, password: server password too long for accounts"));
    }

    [Test]
    public void ServerPasswordOf127_WithAccounts_Passes()
    {
        var read = Read(PasswordText(127, true));

        Assert.That(read.Tables.Identity.CheckAgainst(read.Flat), Is.Null);
    }

    [Test]
    public void NoServerPassword_WithAccounts_Passes()
    {
        var read = Read(PasswordText(200, true, hasPassword: false));

        Assert.That(read.Tables.Identity.CheckAgainst(read.Flat), Is.Null);
    }

    [Test]
    public void ServerPasswordOf128_WithoutAccounts_Passes()
    {
        var read = Read(PasswordText(128, false));

        Assert.That(read.Tables.Identity.CheckAgainst(read.Flat), Is.Null);
    }

    [Test]
    public void OwnedWithoutAccounts_IsDetected()
    {
        var off = Read("[identity]\nfactions = \"Owned\"\n").Tables.Identity;
        var on = Read("[identity]\naccounts = true\nfactions = \"Owned\"\n").Tables.Identity;

        Assert.That(off.OwnedWithoutAccounts, Is.True);
        Assert.That(on.OwnedWithoutAccounts, Is.False);
    }

    [Test]
    public void JoinTableAlone_IsNoIdentityTable()
    {
        var id = Read("[join]\nmessage = [\"hi\"]").Tables.Identity;

        Assert.That(id.TablePresent, Is.False);
        Assert.That(id.JoinMessage, Is.EqualTo(new[] { "hi" }));
    }

    [Test]
    public void IdentityTableAlone_HasNoJoinMessage()
    {
        var id = Read("[identity]\naccounts = true").Tables.Identity;

        Assert.That(id.TablePresent, Is.True);
        Assert.That(id.JoinMessage, Is.Empty);
    }
}

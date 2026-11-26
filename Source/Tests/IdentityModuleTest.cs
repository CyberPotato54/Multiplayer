using System.Security.Cryptography;
using System.Text;
using Multiplayer.Common;
using Multiplayer.Server.Accounts;
using Multiplayer.Server.Modules;

namespace Tests;

[TestFixture]
public class IdentityModuleTest
{
    private const string Alice = "alice-password-1";

    private TempDataDir dir = null!;
    private List<string> info = null!;
    private List<string> error = null!;
    private Action<string>? oldRestrict;
    private string aliceHash = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        error = [];
        ServerLog.info = info.Add;
        ServerLog.error = error.Add;
        oldRestrict = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => { };
        dir = new TempDataDir();
        aliceHash = PasswordHash.Create(Alice, 50000);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        AtomicFile.RestrictToOwner = oldRestrict;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private string Players(params string[] lines) => string.Join("\n", lines) + "\n";

    private void WritePlayers(string text) => File.WriteAllText(dir.File("players.toml"), text);

    private string OneAccountFile() => Players("version = 1", "", "[players.alice]", "name = \"Alice\"",
        $"hash = \"{aliceHash}\"");

    private MultiplayerServer Run(string settingsText, out ServerHost host)
    {
        var server = TestServers.Standalone(dir.Path);
        var read = SettingsFile.Read(settingsText);
        Assert.That(read.Problem, Is.Null);
        server.settings = read.Flat;
        server.standaloneSettings = read.Tables;
        host = new ServerHost(server, dir.Path, []);
        return server;
    }

    private MultiplayerServer RunAfterLoad(string settingsText)
    {
        var server = Run(settingsText, out var host);
        IdentityModule.AfterLoad(host);
        return server;
    }

    [Test]
    public void AccountsOn_AttachesTheRegistry()
    {
        WritePlayers(Players("version = 1", "", "[players.alice]", "name = \"Alice\""));
        var server = RunAfterLoad("[identity]\naccounts = true\n");

        Assert.That(server.accounts, Is.Not.Null);
        Assert.That(server.accounts!.Count, Is.EqualTo(1));
        Assert.That(info, Does.Contain("Accounts: on, 1 accounts (0 admins, 0 banned, 1 without a password)."));
    }

    [Test]
    public void NoTables_AttachesNoRegistry()
    {
        var server = RunAfterLoad("gameName = \"T\"\n");

        Assert.That(server.accounts, Is.Null);
        Assert.That(info, Does.Contain("Accounts: off."));
    }

    [Test]
    public void MissingPlayersToml_StartsWithNoAccounts()
    {
        var server = RunAfterLoad("[identity]\naccounts = true\n");

        Assert.That(server.accounts!.Count, Is.EqualTo(0));
        Assert.That(info, Has.Some.StartsWith("players.toml not found."));
    }

    [Test]
    public void InvalidPlayersToml_StopsTheStart()
    {
        WritePlayers(Players("version = 1", "", "[players.bob]", "name = \"Bob\"", "admin = true"));

        var e = Assert.Throws<ServerStartException>(() => RunAfterLoad("[identity]\naccounts = true\n"))!;

        Assert.That(e.Message, Is.EqualTo("players.toml is invalid: players.toml, players.bob.admin: admin without a login. " +
                                          "The server does not start with a bad account file."));
    }

    [Test]
    public void ServerPasswordOf128_WithAccounts_StopsTheStart()
    {
        var text = $"hasPassword = true\npassword = \"{new string('p', 128)}\"\n[identity]\naccounts = true\n";

        var e = Assert.Throws<ServerStartException>(() => RunAfterLoad(text))!;

        Assert.That(e.Message, Does.StartWith("settings.toml is invalid: "));
    }

    [Test]
    public void OverMaxAccounts_Starts()
    {
        WritePlayers(Players("version = 1", "", "[players.alice]", "name = \"Alice\"", "", "[players.bob]", "name = \"Bob\""));
        var server = RunAfterLoad("[identity]\naccounts = true\nmaxAccounts = 1\n");

        Assert.That(server.accounts, Is.Not.Null);
        Assert.That(error, Has.Some.StartsWith("players.toml holds 2 accounts and maxAccounts is 1."));
    }

    [Test]
    public void EverySecond_ReachesTheLimiter()
    {
        WritePlayers(OneAccountFile());
        var server = RunAfterLoad("[identity]\naccounts = true\n");
        var gate = server.accounts!.Logins;

        // Distinct names, so that no name reaches its failure lock.
        var n = 0;
        for (var i = 0; i < LoginLimiter.BudgetTokens; i++)
            Assert.That(gate.Decide("zed" + n++, "x", null, false).Text, Is.Null);
        Assert.That(gate.Decide("zed" + n++, "x", null, false).Text, Is.EqualTo(AccountTexts.OverBudget));

        server.RaiseEverySecond();

        Assert.That(gate.Decide("zed" + n++, "x", null, false).Text, Is.Null);
        Assert.That(gate.Decide("zed" + n++, "x", null, false).Text, Is.EqualTo(AccountTexts.OverBudget));
    }

    [Test]
    public void Accounts_UseTheNativeHasher()
    {
        WritePlayers(Players("version = 1", "", "[players.bob]", "name = \"Bob\""));
        var server = RunAfterLoad("[identity]\naccounts = true\n");

        Assert.That(server.accounts!.SetPassword("bob", "Bob", "bob has a phrase", null, null),
            Is.EqualTo(SetPasswordStatus.Stored));

        var hash = server.accounts.Find("bob")!.Hash!;
        Assert.That(PasswordHash.TryParse(hash, out var iterations, out var salt, out var key), Is.True);
        Assert.That(iterations, Is.EqualTo(300000));
        var expected = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes("bob has a phrase"), salt, 300000,
            HashAlgorithmName.SHA256, 32);
        Assert.That(key, Is.EqualTo(expected));
    }

    [Test]
    public void AccountsOff_WithHashesOnDisk_LogsL141()
    {
        WritePlayers(OneAccountFile());
        var events = new List<ServerEvent>();
        var server = Run("[identity]\naccounts = false\n", out var host);
        server.events.Raised += events.Add;

        IdentityModule.AfterLoad(host);

        Assert.That(error, Does.Contain("Accounts are off, but players.toml holds 1 passwords. " +
                                        "Every name is open to anyone with the server password."));
        Assert.That(events.Count(e => e.Kind == "accounts.off_with_passwords"), Is.EqualTo(1));
        Assert.That(server.accounts, Is.Null);
    }

    [Test]
    public void MissingIdentityTable_WithHashesOnDisk_StopsTheStart()
    {
        WritePlayers(OneAccountFile());

        var e = Assert.Throws<ServerStartException>(() => RunAfterLoad("gameName = \"T\"\n"))!;

        Assert.That(e.Message, Is.EqualTo("settings.toml is invalid: settings.toml, identity: missing table. " +
                                          "The server does not start with a bad settings file."));
    }

    [Test]
    public void MissingIdentityTable_WithoutHashes_Starts()
    {
        WritePlayers(Players("version = 1", "", "[players.bob]", "name = \"Bob\""));
        var server = RunAfterLoad("gameName = \"T\"\n");

        Assert.That(server.accounts, Is.Null);
        Assert.That(info, Does.Contain("Accounts: off."));
        Assert.That(error, Is.Empty);
    }

    [Test]
    public void EmptyPlayersToml_StartsWithNoAccounts_AndRefusesEveryLogin()
    {
        WritePlayers("");
        var server = RunAfterLoad("[identity]\naccounts = true\n");

        Assert.That(server.accounts!.Count, Is.EqualTo(0));
        var gate = server.accounts.Logins;
        Assert.That(gate.Decide("alice", "wrong", "invite-password-123", false).Reason,
            Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(gate.Decide("alice", "invite-password-123", "invite-password-123", false).Text,
            Is.EqualTo(AccountTexts.NotListed));
    }

    [Test]
    public void OwnedWithoutAccounts_LogsL142()
    {
        RunAfterLoad("[identity]\nfactions = \"Owned\"\n");

        Assert.That(info, Does.Contain("Warning: factions = \"Owned\" with accounts off. A colony follows the name that " +
                                       "is typed at the join, and anyone with the server password can type any name."));
    }

    [Test]
    public void AccountsOff_WithNoPlayersFile_WritesNothing()
    {
        RunAfterLoad("gameName = \"T\"\n");

        Assert.That(Directory.GetFileSystemEntries(dir.Path), Is.Empty);
    }

    private string FactionsPath => Path.Combine(dir.Path, "Saved", "factions.toml");

    [Test]
    public void FactionsOwned_WithAWorld_AttachesTheMemory()
    {
        var server = RunAfterLoad("multifaction = true\n[identity]\nfactions = \"Owned\"\n");

        Assert.That(server.factionMemory, Is.Not.Null);
        Assert.That(server.factionMemory!.Mode, Is.EqualTo(FactionMemoryMode.Owned));
        Assert.That(info, Does.Contain("Faction memory: Owned, 0 colonies, 0 players."));
        Assert.That(error, Has.Some.StartsWith("Faction memory: Owned, and no colony has a member."));
    }

    [Test]
    public void FactionsOff_LogsOff()
    {
        var server = RunAfterLoad("multifaction = true\n[identity]\nfactions = \"Off\"\n");

        Assert.That(server.factionMemory, Is.Null);
        Assert.That(info, Does.Contain("Faction memory: off."));
    }

    [Test]
    public void MultifactionOff_LogsWhy()
    {
        var server = RunAfterLoad("[identity]\nfactions = \"Owned\"\n");

        Assert.That(server.factionMemory, Is.Null);
        Assert.That(info, Does.Contain("Faction memory: off, because multifaction is off."));
    }

    [Test]
    public void BootstrapMode_AttachesNoMemory_AndLogsNoMemoryLine()
    {
        var server = Run("multifaction = true\n[identity]\nfactions = \"Owned\"\n", out var host);
        server.BootstrapMode = true;
        IdentityModule.AfterLoad(host);

        Assert.That(server.factionMemory, Is.Null);
        Assert.That(info, Has.None.StartsWith("Faction memory:"));
    }

    [Test]
    public void MemoryLoad_UsesTheLoadedTick()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FactionsPath)!);
        File.WriteAllText(FactionsPath, "version = 1\n\n[factions.12]\nsince = 2000\nmembers = [\"bob\"]\n");
        var server = Run("multifaction = true\n[identity]\nfactions = \"Remember\"\n", out var host);
        server.startingTimer = 1000;
        IdentityModule.AfterLoad(host);

        Assert.That(info, Has.Some.EqualTo("Faction memory: dropped faction 12, recorded at tick 2000, after the loaded tick 1000."));
    }

    [Test]
    public void Standalone_AlwaysAttachesTheReloader()
    {
        Assert.That(RunAfterLoad("gameName = \"T\"\n").settingsReloader, Is.Not.Null);
        Assert.That(RunAfterLoad("[identity]\nfactions = \"Remember\"\n").settingsReloader, Is.Not.Null);
    }

    [Test]
    public void BootstrapWithoutSettings_AttachesTheReloader()
    {
        var server = TestServers.Standalone(dir.Path);
        server.BootstrapMode = true;
        var host = new ServerHost(server, dir.Path, []);

        Assert.DoesNotThrow(() => IdentityModule.AfterLoad(host));

        Assert.That(server.settingsReloader, Is.Not.Null);
        Assert.That(server.settingsReloader!.AtStart.maxPlayers, Is.EqualTo(server.settings.maxPlayers));
    }

    [Test]
    public void EverySecond_ReachesTheMemory()
    {
        var server = RunAfterLoad("multifaction = true\n[identity]\nfactions = \"Remember\"\n");
        server.factionMemory!.SetHome("bob", 7);
        for (var i = 0; i < 10; i++) server.RaiseEverySecond();

        Assert.That(File.ReadAllText(FactionsPath), Does.Contain("bob = 7"));
    }

    [Test]
    public void Stopped_FlushesTheHomes()
    {
        var server = Run("multifaction = true\n[identity]\nfactions = \"Remember\"\n", out var host);
        IdentityModule.AfterLoad(host);
        server.factionMemory!.SetHome("bob", 7);
        IdentityModule.Stopped(host);

        Assert.That(File.ReadAllText(FactionsPath), Does.Contain("bob = 7"));
    }
}

using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Final sweep M-2 (A266 lane B): the dev-only and admin-only command lists in the server's init data come from the
// joiner that supplies the mod reference. With pin On that is a verified admin or modpin.bin (ModPinTest). With pin Off
// and accounts on, a server that has an admin takes the reference only from a verified admin's join, so a friend's
// modified client cannot empty the lists.
[TestFixture]
public class SyncListTrustTest
{
    private TempDataDir dir = null!;
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ModPin pin = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        logs = [];
        ServerLog.info = l => { if (l.StartsWith("Mods:")) logs.Add(l); };
        ServerLog.error = l => { if (l.StartsWith("Mods:")) logs.Add(l); };
        server = TestServers.Standalone(dir.Path);
        HistoryTestSettings.Change(server, s => s with { Mods = s.Mods with { Pin = PinMode.Off } });
        pin = server.modPin = new ModPin(server, dir.Path);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    // players.toml with dylan (an admin with a password, unless admin is false) and alice, then the registry.
    private void Accounts(bool admin = true, bool adminBanned = false)
    {
        File.WriteAllText(dir.File("players.toml"), AccountFile.Serialize(
        [
            new Account("dylan", "Dylan", PasswordHash.Create("dylan-password-0000", 50000), "2026-11-20",
                Admin: admin, Banned: adminBanned, Created: "2026-11-20"),
            new Account("alice", "Alice", Created: "2026-11-20"),
        ]));
        var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
        Assert.That(registry.LoadAtStart(), Is.Null);
        server.accounts = registry;
    }

    private ServerPlayer Add(string name, bool verified, bool admin) =>
        TestServers.AddPlayingPlayer(server, name, verified, admin);

    private static ClientInitDataPacket Packet(int[] debugOnly, int[] hostOnly)
    {
        var packet = new ClientInitDataPacket
        {
            rwVersion = "1.6.4633",
            debugOnlySyncCmds = debugOnly,
            hostOnlySyncCmds = hostOnly,
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = [new KeyedDefInfo { name = "Def0", count = 1, hash = 1 }],
            includeConfigs = false,
            rawMods = []
        };
        packet.Mods = [];
        return packet;
    }

    [Test]
    public void PinOffWithAnAdminAccount_NoReference_RefusesAFriend_WithTheNoReferenceText()
    {
        Accounts();

        Assert.That(pin.Decide(Add("alice", true, false)), Is.EqualTo(JoinDecision.Refuse));
        Assert.That(pin.RefusalText, Is.EqualTo(ModPin.NoReferenceText));
        Assert.That(logs, Is.EqualTo(new[]
        {
            "Mods: refused alice: the server has no mod reference and alice is not a verified admin."
        }));
    }

    [Test]
    public void PinOffWithAnAdminAccount_NoReference_AVerifiedAdminProceeds_AndAnUnverifiedAdminNameIsRefused()
    {
        Accounts();

        Assert.That(pin.Decide(Add("dylan", true, true)), Is.EqualTo(JoinDecision.Proceed));
        Assert.That(pin.Decide(Add("dylan2", false, true)), Is.EqualTo(JoinDecision.Refuse));
    }

    [Test]
    public void PinOffWithAnAdminAccount_AfterTheAdminSupplied_FriendsProceed_AndTheAdminsListsStay()
    {
        Accounts();
        var dylan = Add("dylan", true, true);
        Assert.That(pin.Decide(dylan), Is.EqualTo(JoinDecision.Proceed));
        server.SetInitData(ModPin.InitDataOf(Packet([1, 2], [3])));
        pin.OnSupplied(dylan, Packet([1, 2], [3]));

        Assert.That(pin.Decide(Add("alice", true, false)), Is.EqualTo(JoinDecision.Proceed));
        Assert.That(server.InitData!.DebugOnlySyncCmds, Is.EquivalentTo(new[] { 1, 2 }));
        Assert.That(server.InitData.HostOnlySyncCmds, Is.EquivalentTo(new[] { 3 }));
        Assert.That(File.Exists(pin.FilePath), Is.False, "pin Off writes nothing");
    }

    // No admin yet (the steps of "Turning accounts on"), or the only admin is banned: nobody is a verified admin, so
    // the server keeps taking the first joiner's reference, as before.
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void PinOffWithoutAUsableAdmin_AFriendProceeds(bool admin, bool banned)
    {
        Accounts(admin, banned);

        Assert.That(pin.Decide(Add("alice", true, false)), Is.EqualTo(JoinDecision.Proceed));
        Assert.That(logs, Is.Empty);
    }

    // Review of lane B: the steps of "Turning accounts on" let a player supply the reference before anyone is an admin.
    // A reload that adds the first admin keeps that reference until the next start, so the reload names its supplier
    // and asks for a restart.
    [Test]
    public void PinOff_AReferenceFromBeforeTheFirstAdmin_IsNamedAtTheReload()
    {
        Accounts(admin: false);
        var alice = Add("alice", true, false);
        Assert.That(pin.Decide(alice), Is.EqualTo(JoinDecision.Proceed));
        server.SetInitData(ModPin.InitDataOf(Packet([], [])));
        pin.OnSupplied(alice, Packet([], []));
        logs.Clear();

        Accounts(admin: true);
        pin.LogNeedsAccounts();

        Assert.That(logs, Is.EqualTo(new[]
        {
            "Mods: the mod reference in memory, with its dev-only and admin-only command lists, came from alice, " +
            "who was not a verified admin. Restart the server, so that an admin's join supplies it."
        }));
    }

    [Test]
    public void PinOff_AnAdminsReference_IsNotNamedAtTheReload()
    {
        Accounts();
        var dylan = Add("dylan", true, true);
        server.SetInitData(ModPin.InitDataOf(Packet([1], [2])));
        pin.OnSupplied(dylan, Packet([1], [2]));
        logs.Clear();

        pin.LogNeedsAccounts();

        Assert.That(logs, Is.Empty);
    }

    [Test]
    public void PinOffWithAccountsOff_AFriendProceeds()
    {
        Assert.That(pin.Decide(Add("alice", false, false)), Is.EqualTo(JoinDecision.Proceed));
        Assert.That(logs, Is.Empty);
    }

    [Test]
    public void PinOffWithAnAdminAccount_InBootstrapMode_AFriendProceeds()
    {
        Accounts();
        server.BootstrapMode = true;

        Assert.That(pin.Decide(Add("alice", true, false)), Is.EqualTo(JoinDecision.Proceed));
    }

    [Test]
    public void PinOffWithAccountsOn_LogsWhoSuppliesTheReference_AtStartAndReload()
    {
        server.standaloneSettings = new StandaloneSettings
        {
            Identity = new IdentitySettings { Accounts = true, TablePresent = true },
            History = server.standaloneSettings.History,
            Ops = server.standaloneSettings.Ops,
            Lag = server.standaloneSettings.Lag
        };

        pin.LogNeedsAccounts();

        Assert.That(logs, Is.EqualTo(new[]
        {
            "Mods: pin is \"Off\" with accounts on. Once an account is an admin, the first join after each start must " +
            "be a verified admin's, because that join supplies the mod reference with its dev-only and admin-only " +
            "command lists. pin = \"On\" keeps the reference across restarts."
        }));
    }
}

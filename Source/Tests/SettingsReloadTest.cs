using System.Reflection;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class SettingsReloadTest
{
    private const string AccountsOn = "[identity]\naccounts = true\n";
    private const string FirstSentence = "Accounts are off: every name is open to anyone with the server password.";
    private const string L141 =
        "Accounts are off, but players.toml holds 2 passwords. Every name is open to anyone with the server password.";

    private TempDataDir dir = null!;
    private string settingsPath = null!;
    private string playersPath = null!;
    private MultiplayerServer server = null!;
    private PrivateRecordingChatSource console = null!;
    private EventRecorder events = null!;
    private List<string> info = null!;
    private List<string> error = null!;
    private Action<string>? oldRestrict;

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
        settingsPath = dir.File("settings.toml");
        playersPath = dir.File("players.toml");
        console = new PrivateRecordingChatSource();
        Build(Text("", AccountsOn));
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

    private static string Text(string flat, string tables) => "lan = false\n" + flat + "\n" + tables;

    private static readonly List<Account> Base =
    [
        new Account("alice", "Alice", TestLogin.Verifier("alice-password-0000").Format(), "2026-11-01",
            Created: "2026-11-01"),
        new Account("dylan", "Dylan", TestLogin.Verifier("dylan-password-0000").Format(), "2026-11-20", Admin: true,
            Created: "2026-11-01"),
    ];

    private static List<Account> TwoAccounts() => new(Base);

    private void WritePlayers(List<Account> accounts) => File.WriteAllText(playersPath, AccountFile.Serialize(accounts));

    private void Build(string settingsText, bool loadAccounts = true)
    {
        File.WriteAllText(settingsPath, settingsText);
        WritePlayers(TwoAccounts());
        server = TestServers.Standalone(dir.Path);
        server.loginSecret = LoginSecret.CreateRandom();
        var read = SettingsFile.Read(settingsText);
        Assert.That(read.Problem, Is.Null);
        server.settings = read.Flat;
        server.standaloneSettings = read.Tables;
        events = new EventRecorder(server);
        if (loadAccounts)
        {
            var registry = new AccountRegistry(server, dir.Path, TestServers.TestSecret);
            Assert.That(registry.LoadAtStart(), Is.Null);
            server.accounts = registry;
        }

        server.settingsReloader = new SettingsReloader(server, dir.Path, TestLogin.Hasher);
        info.Clear();
        error.Clear();
    }

    private void Write(string settingsText) => File.WriteAllText(settingsPath, settingsText);

    private void Reload(IChatSource? from = null) => server.HandleChatCommand(from ?? console, "reload");

    private int Count(string kind) => events.Events.Count(e => e.Kind == kind);

    private IEnumerable<string> AllOutput() => info.Concat(error)
        .Concat(console.Messages)
        .Concat(events.Events.Select(e => e.Text))
        .Concat(events.Events.SelectMany(e => e.Data.Values))
        .Concat(events.Events.SelectMany(e => e.Data.Keys));

    private static string? Closed(ServerPlayer player) => AccountTestPlayers.Conn(player).CloseText;

    // Plan M task 5: a reload reads modlist-planned.xml again.
    [Test]
    public void Reload_ReadsThePlannedListAgain()
    {
        server.plannedMods = new PlannedModList(server, dir.Path);
        server.plannedMods.Load();
        Assert.That(server.plannedMods.Present, Is.False);
        File.WriteAllText(dir.File(PlannedModListFile.FileName),
            "<ModsConfigData><activeMods><li>ludeon.rimworld</li><li>example.alpha</li></activeMods></ModsConfigData>");
        Write(Text("", AccountsOn));

        Reload();

        Assert.That(server.plannedMods.Entries.Select(e => e.PackageId),
            Is.EqualTo(new[] { "ludeon.rimworld", "example.alpha" }));
        Assert.That(info, Does.Contain("Mods: read modlist-planned.xml: 2 mods, 0 with a Workshop id."));
    }

    [Test]
    public void ReloadToPinOnWithAccountsOff_LogsTheNeedsAccountsLineOnce()
    {
        server.modPin = new ModPin(server, dir.Path);
        Write(Text("", "[identity]\naccounts = false\n[mods]\npin = \"On\"\n"));

        Reload();

        Assert.That(info.Count(l => l.StartsWith("Mods: pin = \"On\" needs accounts.")), Is.EqualTo(1));

        info.Clear();
        Write(Text("", AccountsOn + "[mods]\npin = \"On\"\n"));
        Reload();
        Assert.That(info, Has.None.StartsWith("Mods:"));
    }

    private static Multiplayer.Common.Networking.Packet.ClientInitDataPacket PinPacket(int seed)
    {
        var packet = new Multiplayer.Common.Networking.Packet.ClientInitDataPacket
        {
            rwVersion = GameLine.Name + ".4633",
            debugOnlySyncCmds = [1],
            hostOnlySyncCmds = [2],
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = [new Multiplayer.Common.Networking.Packet.KeyedDefInfo { name = "Def0", count = 10, hash = seed }],
            includeConfigs = false,
            rawMods = []
        };
        packet.Mods = [];
        return packet;
    }

    // What ServerJoiningState does for a joiner the pin lets through: when no reference is in memory, it asks the joiner
    // for its list and the list becomes the reference (RequestInitData, then ModPin.OnSupplied).
    private void Join(ServerPlayer joiner, Multiplayer.Common.Networking.Packet.ClientInitDataPacket packet)
    {
        Assert.That(server.modPin!.Decide(joiner), Is.EqualTo(JoinDecision.Proceed));
        if (server.InitDataState != InitDataState.Waiting) return;
        server.StartInitData().SetResult(ModPin.InitDataOf(packet));
        server.modPin.OnSupplied(joiner, packet);
    }

    // modpin.bin and a modpin.build of this build that holds its hash, as the server writes them, so a load reads it.
    private void WriteVouchedPin(byte[] file)
    {
        File.WriteAllBytes(server.modPin!.FilePath, file);
        File.WriteAllText(server.modPin.BuildFilePath, MpVersion.Version + "\n" + HistoryText.Sha256Hex(file) + "\n");
    }

    // N5 of review-final.md. pin goes from Off to On by reload while modpin.bin is on disk and no reference is in
    // memory. The reload loads the file (M1) as a start with pin On does, so a first admin who joins later finds a
    // reference and supplies no list that could replace the pinned one. r1-m6 of track-a-verify-code-r1.md: the admin
    // joins with another list, so the last check fails without the load (the join stores that list over the file).
    [Test]
    public void ReloadToPinOn_WithAPinFileAndNoReference_LoadsTheFile()
    {
        server.modPin = new ModPin(server, dir.Path);
        var packet = PinPacket(7);
        var file = ModPin.Encode(ModPin.PayloadOf(packet), "dylan", new DateTime(2026, 11, 14, 19, 2, 11, DateTimeKind.Utc));
        WriteVouchedPin(file);
        server.modPin.LoadAtStart();
        Assert.That(server.InitData, Is.Null, "pin Off loads nothing");

        Write(Text("", AccountsOn + "[mods]\npin = \"On\"\n"));
        Reload();
        Join(TestServers.AddPlayingPlayer(server, "dylan", true, true), PinPacket(8));

        Assert.Multiple(() =>
        {
            Assert.That(server.modPin.Pinned, Is.True);
            Assert.That(server.InitData?.ModsHash, Is.EqualTo(ModPin.HashOf(packet)));
            Assert.That(info, Has.Some.StartsWith($"Mods: loaded the pinned mod reference (RimWorld {GameLine.Name}.4633, 1 def types, pinned by dylan"));
            Assert.That(File.ReadAllBytes(server.modPin.FilePath), Is.EqualTo(file), "modpin.bin after the admin joined");
        });
    }

    // r1-m4 of track-a-verify-code-r1.md. A joiner's list is already on its way (StartInitData ran, the packet has not
    // arrived) when a reload turns pin On and loads modpin.bin. The joiner passed the pin while it was Off, so it need
    // not be an admin. When its list arrived, OnSupplied stored it over modpin.bin, so the file and the reference in
    // memory disagreed and the next start pinned the joiner's list. The loaded reference now stays, on disk and in
    // memory.
    [Test]
    public void SupplyInFlight_WhenAReloadLoadsThePinFile_DoesNotReplaceIt()
    {
        server.modPin = new ModPin(server, dir.Path);
        var packet = PinPacket(7);
        var file = ModPin.Encode(ModPin.PayloadOf(packet), "dylan", new DateTime(2026, 11, 14, 19, 2, 11, DateTimeKind.Utc));
        WriteVouchedPin(file);
        var joiner = TestServers.AddPlayingPlayer(server, "alice", false, false);
        // With pin Off and an admin account, a non-admin waits for an admin's reference (final sweep M-2). The joiner
        // passed the pin while accounts were off; the registry is back before the reload.
        var accounts = server.accounts;
        server.accounts = null;
        Assert.That(server.modPin.Decide(joiner), Is.EqualTo(JoinDecision.Proceed), "pin Off, accounts off");
        server.accounts = accounts;
        var request = server.StartInitData();

        Write(Text("", AccountsOn + "[mods]\npin = \"On\"\n"));
        Reload();
        Assert.That(server.modPin.Pinned, Is.True, "the reload loads modpin.bin");

        var late = PinPacket(8);
        request.SetResult(ModPin.InitDataOf(late));
        server.modPin.OnSupplied(joiner, late);

        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllBytes(server.modPin.FilePath), Is.EqualTo(file), "modpin.bin");
            Assert.That(server.modPin.PinnedBy, Is.EqualTo("dylan"));
            Assert.That(server.InitData?.ModsHash, Is.EqualTo(ModPin.HashOf(packet)));
            Assert.That(info, Does.Contain(
                "Mods: modpin.bin was loaded while alice was sending a mod list, so that list is not used. The pinned reference stays."));
            Assert.That(events.Events.Where(e => e.Kind == "mods.pinned"), Is.Empty);
        });
    }

    // F-2 of the round 1 final review (r4-m2; HardAProbeR4ModPin.P1 and P5). The same window as r1-m4 when the reload
    // to On loads no modpin.bin: there is none, it is damaged and set aside (M2), or the server's user cannot read it
    // and it is set aside. The joiner passed the pin while it was Off and is no admin, so spec 3.6 and 3.14 do not let
    // it supply a pinned reference. OnSupplied stored and pinned its list, and every later start loaded it as "pinned
    // by alice". The list now stays in memory unpinned, as a first joiner's reference after a reload from Off to On
    // (spec 3.8).
    [TestCase("nofile")]
    [TestCase("badfile")]
    [TestCase("unreadable")]
    public void SupplyInFlight_WhenAReloadToPinOnLoadsNoFile_IsNotPinned(string file)
    {
        server.modPin = new ModPin(server, dir.Path);
        var path = server.modPin.FilePath;
        // Both files carry a modpin.build of this build with their hash, so the reload reads them and sets them aside.
        if (file == "badfile") WriteVouchedPin([1, 2, 3, 4, 5, 6, 7, 8]);
        if (file == "unreadable")
        {
            // A good file pinned by dylan that the server's user cannot read (the owner copied it in as root).
            WriteVouchedPin(
                ModPin.Encode(ModPin.PayloadOf(PinPacket(7)), "dylan", new DateTime(2026, 11, 14, 19, 2, 11, DateTimeKind.Utc)));
            if (OperatingSystem.IsWindows()) Assert.Ignore("needs Linux file modes");
            else File.SetUnixFileMode(path, UnixFileMode.None);
            try
            {
                File.ReadAllBytes(path);
                Assert.Ignore("the process reads a mode 000 file (root)");
            }
            catch (UnauthorizedAccessException) { }
        }
        var joiner = TestServers.AddPlayingPlayer(server, "alice", true, false);
        // With pin Off and an admin account, a non-admin waits for an admin's reference (final sweep M-2). The joiner
        // passed the pin while accounts were off; the registry is back before the reload.
        var accounts = server.accounts;
        server.accounts = null;
        Assert.That(server.modPin.Decide(joiner), Is.EqualTo(JoinDecision.Proceed), "pin Off, accounts off");
        server.accounts = accounts;
        var request = server.StartInitData();

        Write(Text("", AccountsOn + "[mods]\npin = \"On\"\n"));
        Reload();
        Assert.That(server.modPin.Pinned, Is.False, "the reload loads no pin file");
        Assert.That(File.Exists(path), Is.False, "no modpin.bin, or the reload set it aside");

        var late = PinPacket(8);
        request.SetResult(ModPin.InitDataOf(late));
        server.modPin.OnSupplied(joiner, late);

        var later = TestServers.Standalone(dir.Path);
        later.standaloneSettings = server.standaloneSettings;
        later.modPin = new ModPin(later, dir.Path);
        later.modPin.LoadAtStart();
        MultiplayerServer.instance = server;

        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(path), Is.False, "modpin.bin after the list arrived");
            Assert.That(server.modPin.Pinned, Is.False, "pinned");
            Assert.That(server.modPin.SuppliedBy, Is.EqualTo("alice"));
            Assert.That(server.InitData?.ModsHash, Is.EqualTo(ModPin.HashOf(late)), "the reference in memory");
            Assert.That(info, Does.Contain($"Mods: alice supplied the mod reference (RimWorld {GameLine.Name}.4633, 1 def types, hash " +
                                           $"{ModPin.HashOf(late)[..8]}). It is not pinned, because alice is neither a verified " +
                                           "admin nor the armed account's verified login."));
            Assert.That(info, Has.None.EndsWith("It is pinned."));
            Assert.That(events.Events.Where(e => e.Kind == "mods.pinned"), Is.Empty);
            Assert.That(later.modPin.PinnedBy, Is.Null, "what a later start with pin On loads");
        });
    }

    // Spec 3.8: with a reference from a first joiner in memory the reload to On loads nothing; that reference stays.
    [Test]
    public void ReloadToPinOn_WithAReferenceInMemory_KeepsIt()
    {
        server.modPin = new ModPin(server, dir.Path);
        File.WriteAllBytes(server.modPin.FilePath,
            ModPin.Encode(ModPin.PayloadOf(PinPacket(7)), "dylan", new DateTime(2026, 11, 14, 19, 2, 11, DateTimeKind.Utc)));
        var first = PinPacket(8);
        server.SetInitData(ModPin.InitDataOf(first));

        Write(Text("", AccountsOn + "[mods]\npin = \"On\"\n"));
        Reload();

        Assert.That(server.modPin.Pinned, Is.False);
        Assert.That(server.InitData!.ModsHash, Is.EqualTo(ModPin.HashOf(first)));
        Assert.That(info, Has.None.StartsWith("Mods: loaded"));
    }

    [Test]
    public void ChangedLiveKey_Applies()
    {
        Write(Text("maxPlayers = 4", AccountsOn));
        Reload();

        Assert.That(server.settings.maxPlayers, Is.EqualTo(4));
        Assert.That(info, Does.Contain("Reload by console: settings.toml and players.toml applied, 2 accounts."));
        Assert.That(console.Messages[0], Is.EqualTo("Reloaded settings.toml and players.toml: 2 accounts."));
    }

    [Test]
    public void ChangedAllowUnsafeActions_AppliesAtOnce()
    {
        Write(Text("allowUnsafeActions = true", AccountsOn));
        Reload();

        Assert.That(server.settings.allowUnsafeActions, Is.True);
        Assert.That(console.Messages[0], Is.EqualTo("Reloaded settings.toml and players.toml: 2 accounts."));
        Assert.That(info, Has.None.Contains("allowUnsafeActions changed in settings.toml and needs a restart."));
    }

    // Final sweep L-8.
    [Test]
    public void ReloadToTheExamplePlaceholderPassword_ChangesNothing()
    {
        Write(Text("hasPassword = true\npassword = \"own-password\"", AccountsOn));
        Reload();
        Assert.That(server.settings.password, Is.EqualTo("own-password"));

        Write(Text("hasPassword = true\npassword = \"SET_ON_THE_SERVER\"\nmaxPlayers = 4", AccountsOn));
        Reload();

        Assert.That(server.settings.password, Is.EqualTo("own-password"));
        Assert.That(server.settings.maxPlayers, Is.Not.EqualTo(4));
        Assert.That(error, Does.Contain(
            "Reload by console failed: settings.toml, password: still the example's placeholder. Nothing was changed."));
    }

    private static string VerifierText(string password) =>
        ScramVerifier.Create(Pbkdf2Hasher.Instance, password, ScramVerifier.NewSalt(), 50000).Format();

    [Test]
    public void Reload_WithBothKeys_FailsAndChangesNothing()
    {
        Write(Text($"hasPassword = true\npassword = \"own-password\"\npasswordVerifier = \"{VerifierText("other password")}\"\nmaxPlayers = 4",
            AccountsOn));
        Reload();

        Assert.That(server.settings.maxPlayers, Is.Not.EqualTo(4));
        Assert.That(server.settings.passwordVerifier, Is.Empty);
        Assert.That(server.serverVerifier, Is.Null);
        Assert.That(error, Does.Contain(
            "Reload by console failed: settings.toml, passwordVerifier: password and passwordVerifier are both set. Nothing was changed."));
    }

    [Test]
    public void Reload_WithABrokenVerifier_FailsAndChangesNothing()
    {
        Write(Text("hasPassword = true\npasswordVerifier = \"scram-sha256$bad\"\nmaxPlayers = 4", AccountsOn));
        Reload();

        Assert.That(server.settings.maxPlayers, Is.Not.EqualTo(4));
        Assert.That(error, Does.Contain(
            "Reload by console failed: settings.toml, passwordVerifier: verifier does not parse. Nothing was changed."));
    }

    [Test]
    public void Reload_ToAVerifier_SetsServerVerifier()
    {
        var text = VerifierText("correct horse battery");
        Write(Text($"hasPassword = true\npasswordVerifier = \"{text}\"", AccountsOn));
        Reload();

        Assert.That(server.settings.passwordVerifier, Is.EqualTo(text));
        Assert.That(server.serverVerifier!.Format(), Is.EqualTo(text));
        Assert.That(info, Has.None.Contains(ServerPasswordSetting.PlainTextLine));
    }

    [Test]
    public void Reload_FromPlainToVerifier_ReplacesTheVerifier()
    {
        Write(Text("hasPassword = true\npassword = \"correct horse battery\"", AccountsOn));
        Reload();
        var plain = server.serverVerifier;
        Assert.That(plain, Is.Not.Null);
        Assert.That(plain!.Salt, Is.EqualTo(server.loginSecret!.PlainPasswordSalt()));

        var text = VerifierText("another phrase here");
        Write(Text($"hasPassword = true\npasswordVerifier = \"{text}\"", AccountsOn));
        Reload();

        Assert.That(server.serverVerifier!.Format(), Is.EqualTo(text));
        Assert.That(server.settings.password, Is.Empty);
    }

    [Test]
    public void Reload_WithPasswordOff_ClearsTheVerifier()
    {
        Write(Text($"hasPassword = true\npasswordVerifier = \"{VerifierText("correct horse battery")}\"", AccountsOn));
        Reload();
        Assert.That(server.serverVerifier, Is.Not.Null);

        Write(Text("hasPassword = false", AccountsOn));
        Reload();

        Assert.That(server.serverVerifier, Is.Null);
    }

    [Test]
    public void PasswordVerifier_IsALiveKey() =>
        Assert.That(SettingsReloader.LiveKeys, Does.Contain("passwordVerifier"));

    [Test]
    public void Reload_ThatChangesThePlainPassword_LogsTheStartLines()
    {
        Write(Text("hasPassword = true\npassword = \"short-pw\"", AccountsOn));
        Reload();

        string[] lines = [ServerPasswordSetting.PlainTextLine, ServerPasswordSetting.WeakLine];
        Assert.That(info, Does.Contain(lines[0]));
        Assert.That(info, Does.Contain(lines[1]));
        Assert.That(console.Messages, Does.Contain(lines[0]));
        Assert.That(console.Messages, Does.Contain(lines[1]));

        info.Clear();
        console.Messages.Clear();
        Write(Text("hasPassword = true\npassword = \"short-pw\"\nmaxPlayers = 3", AccountsOn));
        Reload();

        Assert.That(info, Has.None.Contains(ServerPasswordSetting.PlainTextLine));
        Assert.That(console.Messages, Has.None.Contains(ServerPasswordSetting.PlainTextLine));
    }

    // Fix wave item 1: a reload that leaves hasPassword on with neither key, with accounts off, says that every login
    // is refused. With accounts on the pair means no server password and gives no note.
    [TestCase(false)]
    [TestCase(true)]
    public void Reload_HasPasswordWithoutAKey_NotesTheRefusalOnlyWithAccountsOff(bool accounts)
    {
        Write(Text("hasPassword = true", accounts ? AccountsOn : "[identity]\naccounts = false\n"));
        Reload();

        var expected = accounts ? 0 : 1;
        Assert.That(error.Count(l => l == ServerPasswordSetting.NoKeyLine), Is.EqualTo(expected));
        Assert.That(console.Messages.Count(m => m == ServerPasswordSetting.NoKeyLine), Is.EqualTo(expected));
        Assert.That(server.serverVerifier, Is.Null);
    }

    [Test]
    public void AllowUnsafeActions_IsALiveKey() =>
        Assert.That(SettingsReloader.LiveKeys, Does.Contain("allowUnsafeActions"));

    [Test]
    public void ChangedRestartKey_IsReportedAtEachReload()
    {
        Write(Text("directAddress = \"0.0.0.0:30599\"", AccountsOn));
        Reload();
        Reload();

        Assert.That(server.settings.directAddress, Is.Not.EqualTo("0.0.0.0:30599"));
        const string note = "directAddress changed in settings.toml and needs a restart.";
        Assert.That(console.Messages.Count(m => m == note), Is.EqualTo(2));
        Assert.That(info.Count(l => l == "Reload: " + note), Is.EqualTo(2));
    }

    // Item 8a: [history] autosaveMinutes is live. autosaveInterval is a restart key, so a reload that turns the server's
    // autosave on while the clients still autosave says so.
    [Test]
    public void ReloadThatTurnsTheServerAutosaveOn_AppliesIt_AndWarnsWhileTheClientsAutosave()
    {
        Assert.That(server.settings.autosaveInterval, Is.EqualTo(1f));
        Write(Text("", AccountsOn + "[history]\nautosaveMinutes = 10\n"));

        Reload();

        Assert.That(HistorySettings.Of(server).History.AutosaveMinutes, Is.EqualTo(10));
        var warning = HistorySettings.Of(server).AutosaveWarning(1f);
        Assert.That(warning, Is.Not.Null);
        Assert.That(console.Messages, Does.Contain(warning));
        Assert.That(info, Does.Contain("Reload: " + warning));
    }

    [Test]
    public void ReloadThatTurnsTheServerAutosaveOn_WithTheClientsOff_DoesNotWarn()
    {
        Build(Text("autosaveInterval = 0.0", AccountsOn));
        Write(Text("autosaveInterval = 0.0", AccountsOn + "[history]\nautosaveMinutes = 10\n"));

        Reload();

        Assert.That(HistorySettings.Of(server).History.AutosaveMinutes, Is.EqualTo(10));
        Assert.That(console.Messages.Concat(info), Has.None.Contain("Two autosaves are on"));
    }

    [Test]
    public void ChangedWorldKey_IsReportedWithItsText()
    {
        Write(Text("timeControl = \"HostOnly\"", AccountsOn));
        Reload();

        Assert.That(console.Messages, Does.Contain(
            "timeControl changed in settings.toml. A restart applies it to the server's checks only; the value saved in the world does not change."));
        Assert.That(server.settings.timeControl, Is.Not.EqualTo(TimeControl.HostOnly));
    }

    private void AssertNothingChanged(StandaloneSettings tables, AccountRegistry? accounts, int maxPlayers)
    {
        Assert.That(console.Failures, Has.Count.EqualTo(1));
        Assert.That(server.settings.maxPlayers, Is.EqualTo(maxPlayers));
        Assert.That(server.standaloneSettings, Is.SameAs(tables));
        Assert.That(server.accounts, Is.SameAs(accounts));
        Assert.That(Count("settings.reload_failed"), Is.EqualTo(1));
        Assert.That(Count("settings.reloaded"), Is.EqualTo(0));
    }

    [Test]
    public void SyntaxError_ChangesNothing()
    {
        var tables = server.standaloneSettings;
        var accounts = server.accounts;
        Write("lan = false\nmaxPlayers = \n");
        Reload();

        AssertNothingChanged(tables, accounts, 8);
        Assert.That(console.Failures[0], Is.EqualTo("Reload failed: settings.toml, line 2: syntax error. Nothing was changed."));
        Assert.That(error, Does.Contain("Reload by console failed: settings.toml, line 2: syntax error. Nothing was changed."));
    }

    [Test]
    public void UnknownKey_ChangesNothing()
    {
        var tables = server.standaloneSettings;
        var accounts = server.accounts;
        Write(Text("", AccountsOn + "bogus = 1\n"));
        Reload();

        AssertNothingChanged(tables, accounts, 8);
        Assert.That(console.Failures[0], Does.StartWith("Reload failed: settings.toml"));
        Assert.That(console.Failures[0], Does.EndWith("Nothing was changed."));
    }

    [Test]
    public void InvalidPlayersToml_ChangesNothing()
    {
        var tables = server.standaloneSettings;
        var accounts = server.accounts;
        File.WriteAllText(playersPath, "version = 2\n");
        Reload();

        AssertNothingChanged(tables, accounts, 8);
        Assert.That(console.Failures[0], Is.EqualTo(
            "Reload failed: players.toml, version: unsupported version. Nothing was changed. The server will not start with this file."));
        Assert.That(error, Does.Contain(
            "Reload by console failed: players.toml, version: unsupported version. Nothing was changed. The server will not start with this file."));
    }

    [Test]
    public void SyntaxErrorOnThePasswordLine_LeavesNoFileTextAnywhere()
    {
        var admin = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        Write("lan = false\nmaxPlayers = 8\nhasPassword = true\n\n\n\npassword = \"MARKER-PW-0042\n");
        Reload(admin);

        var chat = AccountTestPlayers.Conn(admin).ChatMessages;
        Assert.That(chat, Is.Not.Empty);
        Assert.That(chat.Any(m => m.Contains("line 7")), Is.True);
        Assert.That(chat.Concat(AllOutput()).Any(m => m.Contains("MARKER-PW-0042")), Is.False);
        Assert.That(Count("settings.reload_failed"), Is.EqualTo(1));
    }

    [TestCase("timeControl = \"MARKER-ENUM\"\n\n" + AccountsOn)]
    [TestCase("\n" + AccountsOn + "MARKER_KEY = 1\n")]
    [TestCase("\n" + AccountsOn + "[webhook]\nurl = \"MARKER-URL\n")]
    public void MarkerValues_AreNotEchoed(string text)
    {
        Write("lan = false\n" + text);
        Reload();

        Assert.That(console.Failures, Has.Count.EqualTo(1));
        Assert.That(AllOutput().Any(m => m.Contains("MARKER")), Is.False);
    }

    [Test]
    public void ThrowingReader_GivesUnreadable()
    {
        File.Delete(playersPath);
        Directory.CreateDirectory(playersPath);
        Reload();

        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "Reload failed: players.toml: unreadable. Nothing was changed. The server will not start with this file."
        }));
        Assert.That(info.Concat(error).Count(l =>
            System.Text.RegularExpressions.Regex.IsMatch(l, @"^Reload by console: \w+Exception while reading players\.toml\.$")),
            Is.EqualTo(1));
        Assert.That(info.Concat(error).Any(l => l.Contains(dir.Path)), Is.False);
    }

    [Test]
    public void ServerPasswordOf128_WithAccounts_FailsTheReload()
    {
        Write(Text("hasPassword = true\npassword = \"" + new string('a', 128) + "\"", AccountsOn));
        Reload();

        Assert.That(console.Failures[0], Does.Contain("settings.toml, password: server password too long for accounts"));
    }

    [Test]
    public void VanishedPlayersToml_FailsAndKeepsTheAccounts()
    {
        File.Delete(playersPath);
        Reload();

        Assert.That(console.Failures[0], Does.Contain("players.toml: file not found"));
        Assert.That(console.Failures[0], Does.Not.Contain("will not start"));
        Assert.That(server.accounts!.Count, Is.EqualTo(2));
    }

    [Test]
    public void AccountsOffByReload_RepliesWithTheWarning()
    {
        Write(Text("", "[identity]\naccounts = false\n"));
        Reload();

        Assert.That(console.Failures, Is.Empty);
        Assert.That(console.Messages, Does.Contain(FirstSentence));
        Assert.That(console.Messages.IndexOf(FirstSentence), Is.EqualTo(1));
        Assert.That(error.Count(l => l == L141), Is.EqualTo(1));
        Assert.That(Count("accounts.off_with_passwords"), Is.EqualTo(1));
    }

    [Test]
    public void MissingIdentityTable_WithHashesOnDisk_FailsTheReload()
    {
        var accounts = server.accounts;
        Write(Text("", ""));
        Reload();

        Assert.That(console.Failures, Is.EqualTo(new[]
        {
            "Reload failed: settings.toml, identity: missing table. Nothing was changed."
        }));
        Assert.That(server.accounts, Is.SameAs(accounts));
    }

    [Test]
    public void MissingIdentityTable_WithoutHashes_Reloads()
    {
        WritePlayers([new Account("bob", "Bob", Created: "2026-11-01")]);
        Write(Text("", ""));
        Reload();

        Assert.That(console.Failures, Is.Empty);
        Assert.That(error.Any(l => l.StartsWith("Accounts are off, but")), Is.False);
        Assert.That(Count("accounts.off_with_passwords"), Is.EqualTo(0));
    }

    [Test]
    public void OwnedWithoutAccounts_LogsL142AtEachReload()
    {
        Write(Text("", "[identity]\naccounts = false\nfactions = \"Owned\"\n"));
        Reload();
        Reload();

        const string l142 = "Warning: factions = \"Owned\" with accounts off. A colony follows the name that is typed at the join, and anyone with the server password can type any name.";
        Assert.That(info.Count(l => l == l142), Is.EqualTo(2));
    }

    [Test]
    public void EveryServerSettingsField_IsInExactlyOneGroup()
    {
        var all = typeof(ServerSettings).GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.Name)
            .OrderBy(n => n, StringComparer.Ordinal).ToList();
        var union = SettingsReloader.LiveKeys.Concat(SettingsReloader.RestartKeys).Concat(SettingsReloader.WorldKeys)
            .OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.That(union, Is.EqualTo(all));
        Assert.That(union.Distinct().Count(), Is.EqualTo(union.Count));
    }

    [Test]
    public void NewBan_DisconnectsTheOnlinePlayer()
    {
        var alice = AccountTestPlayers.AddPlaying(server, "Alice");
        var accounts = TwoAccounts();
        accounts[0] = accounts[0] with { Banned = true };
        WritePlayers(accounts);
        Reload();

        Assert.That(Closed(alice), Is.EqualTo(AccountTexts.Banned));
    }

    [Test]
    public void RemovedPassword_DisconnectsWithT12()
    {
        var alice = AccountTestPlayers.AddPlaying(server, "Alice");
        var accounts = TwoAccounts();
        accounts[0] = accounts[0] with { Hash = null, PasswordSet = null };
        WritePlayers(accounts);
        Reload();

        Assert.That(Closed(alice), Is.EqualTo(AccountTexts.LoginReset));
    }

    [Test]
    public void RemovedAdminFlag_AppliesAtOnce()
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        Assert.That(dylan.IsAdmin, Is.True);
        var accounts = TwoAccounts();
        accounts[1] = accounts[1] with { Admin = false };
        WritePlayers(accounts);
        Reload();

        Assert.That(dylan.IsAdmin, Is.False);
        Assert.That(Closed(dylan), Is.Null);
    }

    [Test]
    public void AccountsOff_MakesOnlineIdentitiesUnverified()
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        Write(Text("", "[identity]\naccounts = false\n"));
        Reload();

        Assert.That(server.accounts, Is.Null);
        Assert.That(Closed(dylan), Is.Null);
        Assert.That(dylan.Identity!.Verified, Is.False);
        Assert.That(dylan.Identity.Admin, Is.False);
        Assert.That(dylan.IsAdmin, Is.False);
    }

    [Test]
    public void AccountsOn_LeavesOnlinePlayersUnverified()
    {
        Build(Text("", "[identity]\naccounts = false\n"), loadAccounts: false);
        var alice = AccountTestPlayers.AddPlaying(server, "Alice", verified: false);
        Write(Text("", AccountsOn));
        Reload();

        Assert.That(server.accounts, Is.Not.Null);
        Assert.That(Closed(alice), Is.Null);
        Assert.That(alice.Identity!.Verified, Is.False);
    }

    [Test]
    public void AccountsOffThenOn_DisconnectsNobody()
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "Dylan", admin: true);
        var alice = AccountTestPlayers.AddPlaying(server, "Alice");
        Write(Text("", "[identity]\naccounts = false\n"));
        Reload();
        Write(Text("", AccountsOn));
        Reload();

        Assert.That(Closed(dylan), Is.Null);
        Assert.That(Closed(alice), Is.Null);
        Assert.That(info.Any(l => l.StartsWith("Disconnected ")), Is.False);
        Assert.That(dylan.Identity!.Verified, Is.False);
        Assert.That(alice.Identity!.Verified, Is.False);
    }

    private static string FactionTables(string mode) =>
        $"[identity]\naccounts = true\nfactions = \"{mode}\"\n";

    [Test]
    public void FactionsOn_AttachesTheMemory()
    {
        server.settings.multifaction = true;
        Write(Text("", FactionTables("Remember")));
        Reload();

        Assert.That(server.factionMemory, Is.Not.Null);
        Assert.That(server.factionMemory!.Mode, Is.EqualTo(FactionMemoryMode.Remember));

        Write(Text("", FactionTables("Owned")));
        Reload();
        Assert.That(server.factionMemory!.Mode, Is.EqualTo(FactionMemoryMode.Owned));
    }

    [Test]
    public void FactionsOff_DetachesAndFlushes()
    {
        server.settings.multifaction = true;
        var memory = new FactionMemory(server, server.persistence!.SavedDir, FactionMemoryMode.Remember);
        memory.Load(0);
        server.factionMemory = memory;
        memory.AddMember("alice", "Alice", 12, "console");
        memory.SetHome("alice", 12);
        var file = Path.Combine(server.persistence.SavedDir, "factions.toml");
        Assert.That(File.ReadAllText(file), Does.Not.Contain("alice = 12"));

        Write(Text("", FactionTables("Off")));
        Reload();

        Assert.That(server.factionMemory, Is.Null);
        Assert.That(File.ReadAllText(file), Does.Contain("alice = 12"));
    }

    [Test]
    public void OwnedWithoutMembers_LogsL137()
    {
        server.settings.multifaction = true;
        Write(Text("", FactionTables("Owned")));
        Reload();

        Assert.That(error.Any(l => l.StartsWith("Faction memory: Owned, and no colony has a member.")), Is.True);
    }

    [Test]
    public void FactionsOffThenOn_KeepsThisSessionsColonies()
    {
        server.settings.multifaction = true;
        server.gameTimer = 100;
        var memory = new FactionMemory(server, server.persistence!.SavedDir, FactionMemoryMode.Remember);
        memory.Load(100);
        server.factionMemory = memory;
        server.gameTimer = 500;
        memory.RecordSelfMove("alice", "Alice", 40, SelfMoveVerdict.Claim);
        info.Clear();

        Write(Text("", FactionTables("Off")));
        Reload();
        Write(Text("", FactionTables("Remember")));
        Reload();

        Assert.That(server.factionMemory!.ClaimedBy(40), Is.EqualTo("alice"));
        Assert.That(info.Any(l => l.StartsWith("Faction memory: dropped faction")), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(server.persistence.SavedDir, "factions.toml")),
            Does.Contain("[factions.40]"));
    }

    [Test]
    public void WorldWithoutMultifaction_KeepsTheMemoryOff()
    {
        server.settings.multifaction = false;
        Write(Text("multifaction = true", FactionTables("Remember")));
        Reload();

        Assert.That(server.factionMemory, Is.Null);
        Assert.That(console.Messages, Does.Contain(
            "multifaction changed in settings.toml. A restart applies it to the server's checks only; the value saved in the world does not change."));
    }

    [Test]
    public void SettingsReloaded_IsRaisedOnce()
    {
        Reload();
        Assert.That(Count("settings.reloaded"), Is.EqualTo(1));
    }

    [Test]
    public void Signal_ReloadsWithTheSourceSignal()
    {
        var result = server.settingsReloader!.Reload("signal");
        Assert.That(result.Ok, Is.True);
        Assert.That(info, Does.Contain("Reload by signal: settings.toml and players.toml applied, 2 accounts."));
    }

    // Review fix 3: the server loads its login secret at start. A reload without one fails and changes nothing; it
    // makes no secret of its own.
    [Test]
    public void Reload_WithoutALoginSecret_FailsAndChangesNothing()
    {
        server.loginSecret = null;
        var before = server.settings.maxPlayers;
        var accounts = server.accounts;
        Write(Text($"maxPlayers = {before + 3}", AccountsOn));

        var result = server.settingsReloader!.Reload("console");

        Assert.That(result.Ok, Is.False);
        Assert.That(result.Reply, Is.EqualTo("Reload failed: the server has no login secret. Nothing was changed."));
        Assert.That(error, Does.Contain("Reload by console failed: the server has no login secret. Nothing was changed."));
        Assert.That(server.loginSecret, Is.Null);
        Assert.That(server.settings.maxPlayers, Is.EqualTo(before));
        Assert.That(server.accounts, Is.SameAs(accounts));
    }

    [Test]
    public void MissingSettingsFileAtConstruction_CopiesTheServerSettings()
    {
        File.Delete(settingsPath);
        SettingsReloader? reloader = null;
        Assert.DoesNotThrow(() => reloader = new SettingsReloader(server, dir.Path, TestLogin.Hasher));
        Assert.That(reloader!.AtStart.maxPlayers, Is.EqualTo(server.settings.maxPlayers));

        var result = reloader.Reload("console");
        Assert.That(result.Ok, Is.False);
        Assert.That(result.Reply, Does.Contain("settings.toml: file not found"));
    }

    [Test]
    public void Hosted_ReloadIsNotUsable()
    {
        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        Assert.That(hosted.chatCmdManager.TryGetCommandInfo("reload", out var found), Is.True);
        Assert.That(found.CanUse(host), Is.False);
    }

    [Test]
    public void Reload_AppliesAPresetChange()
    {
        Assert.That(server.standaloneSettings.Lag.WaitSeconds, Is.EqualTo(0));
        Write(Text("preset = \"dropin\"", AccountsOn));

        Reload();

        Assert.That(server.standaloneSettings.Lag.WaitSeconds, Is.EqualTo(20));
        Assert.That(server.settings.preset, Is.EqualTo("dropin"));
        Assert.That(console.Messages, Has.Some.Contains("asyncTime changed in settings.toml"));
    }

    [Test]
    public void Reload_OfAnUnknownPreset_KeepsTheOldSettings()
    {
        Write(Text("preset = \"rivals\"", AccountsOn));

        Reload();

        Assert.That(server.settings.preset, Is.EqualTo(""));
        Assert.That(server.standaloneSettings.Lag.WaitSeconds, Is.EqualTo(0));
        Assert.That(AllOutput(), Has.None.Contains("rivals"));
    }

    [Test]
    public void Reload_AppliesAChangedEventsAdd_AndKeepsTheOldListOnABadOne()
    {
        Assert.That(server.standaloneSettings.Ops.WebhookEvents, Is.SameAs(OpsSettings.DefaultWebhookEvents));
        Write(Text("", AccountsOn + "[webhook]\neventsAdd = [\"map.*\"]\n"));

        Reload();

        Assert.That(server.standaloneSettings.Ops.WebhookEvents, Does.Contain("map.*"));
        Assert.That(server.standaloneSettings.Ops.WantsEvent("map.disputed"), Is.True);

        console.Messages.Clear();
        Write(Text("", AccountsOn + "[webhook]\neventsAdd = [\"Bad Entry\"]\n"));

        Reload();

        Assert.That(server.standaloneSettings.Ops.WebhookEvents, Does.Contain("map.*"));
        Assert.That(server.standaloneSettings.Ops.WebhookEvents, Has.None.EqualTo("Bad Entry"));
        Assert.That(console.Messages, Has.Some.Contains("webhook.eventsAdd"));
    }
}

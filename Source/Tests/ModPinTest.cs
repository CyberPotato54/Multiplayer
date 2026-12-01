using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Task 12: modpin.bin, the arming, who may supply or replace the reference, and the mismatch report limit.
[TestFixture]
public class ModPinTest
{
    private static readonly DateTime Pinned = new(2026, 11, 14, 19, 2, 11, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private List<string> logs = null!;
    private List<string> errors = null!;
    private MultiplayerServer server = null!;
    private ModPin pin = null!;
    private EventRecorder events = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        logs = [];
        errors = [];
        // Only the lines of this module: connecting and disconnecting players log lines of their own.
        ServerLog.info = l => { if (l.StartsWith("Mods:")) logs.Add(l); };
        ServerLog.error = l => { if (l.StartsWith("Mods:")) errors.Add(l); };
        server = TestServers.Standalone(dir.Path);
        server.UtcNow = () => Pinned;
        SetPin(PinMode.On);
        pin = server.modPin = new ModPin(server, dir.Path);
        events = new EventRecorder(server);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void SetPin(PinMode mode) =>
        HistoryTestSettings.Change(server, s => s with { Mods = s.Mods with { Pin = mode } });

    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));

    private static ClientInitDataPacket Packet(string version = GameLine.Name + ".4633", int defTypes = 2, int seed = 1)
    {
        var packet = new ClientInitDataPacket
        {
            rwVersion = version,
            debugOnlySyncCmds = [1, 2],
            hostOnlySyncCmds = [3],
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = Enumerable.Range(0, defTypes)
                .Select(i => new KeyedDefInfo { name = $"Def{i}", count = 10 + i, hash = seed * 100 + i }).ToArray(),
            includeConfigs = false,
            rawMods = []
        };
        packet.Mods = [];
        return packet;
    }

    // modpin.bin alone, as a build before Task 9 left it, or with a modpin.build that a test writes after it.
    private string WriteFile(ClientInitDataPacket packet, string by = "dylan")
    {
        File.WriteAllBytes(pin.FilePath, ModPin.Encode(ModPin.PayloadOf(packet), by, Pinned));
        return pin.FilePath;
    }

    // modpin.bin and the modpin.build this build writes for it, so a start loads the pin.
    private string WritePin(ClientInitDataPacket packet, string by = "dylan")
    {
        WriteFile(packet, by);
        WriteBuildFor(MpVersion.Version);
        return pin.FilePath;
    }

    // Any bytes as modpin.bin, with a modpin.build of this build that holds their hash, so a start reads them.
    private void WriteVouched(byte[] bytes)
    {
        File.WriteAllBytes(pin.FilePath, bytes);
        WriteBuildFor(MpVersion.Version);
    }

    private bool Logged(string text) => logs.Contains(text) || errors.Contains(text);

    private ServerPlayer Add(string name, bool verified, bool admin) =>
        TestServers.AddPlayingPlayer(server, name, verified, admin);

    private static string Short(ClientInitDataPacket packet) => ModPin.HashOf(packet).Substring(0, 8);

    [Test]
    public void File_RoundTrips()
    {
        var packet = Packet();
        var bytes = ModPin.Encode(ModPin.PayloadOf(packet), "dylan", Pinned);

        var file = ModPin.Decode(bytes);

        Assert.That(file.PinnedBy, Is.EqualTo("dylan"));
        Assert.That(file.PinnedUtc, Is.EqualTo(Pinned));
        Assert.That(file.Payload, Is.EqualTo(ModPin.PayloadOf(packet)));
        Assert.That(file.Packet.rwVersion, Is.EqualTo(GameLine.Name + ".4633"));
        Assert.That(file.Packet.defInfos.Length, Is.EqualTo(2));
    }

    [Test]
    public void File_HeaderMatchesTheSpecExample()
    {
        var bytes = ModPin.Encode(new byte[41907], "dylan",
            DateTimeOffset.FromUnixTimeSeconds(1794682931).UtcDateTime);
        Assert.That(bytes.Length, Is.EqualTo(41972));
        Assert.That(bytes[..33],
            Is.EqualTo(Hex("4d504d4f4450494e 01000000 33b0f86a00000000 05000000 64796c616e b3a30000")));
        Assert.That(bytes[^32..], Is.EqualTo(SHA256.HashData(bytes[..^32])));
    }

    private static byte[] Damaged(string damage, byte[] good)
    {
        var bytes = (byte[])good.Clone();
        switch (damage)
        {
            case "magic": bytes[0] = (byte)'X'; return bytes;
            case "format":
                bytes[8] = 2;
                return Resealed(bytes);
            case "hash": bytes[^1] ^= 0xFF; return bytes;
            case "cut": return bytes[..30];
            case "large": return new byte[(8 << 20) + 1];
            case "payload": return ModPin.Encode([1, 2, 3], "dylan", Pinned);
            default: throw new ArgumentException(damage);
        }
    }

    // Recomputes the trailing hash so that only the named damage is left.
    private static byte[] Resealed(byte[] bytes)
    {
        var body = bytes[..^32];
        return body.Concat(SHA256.HashData(body)).ToArray();
    }

    [TestCase("magic", "the magic is wrong")]
    [TestCase("format", "format 2 is not 1")]
    [TestCase("hash", "the hash does not match")]
    [TestCase("cut", "it is cut short")]
    [TestCase("large", "it is over 8 MiB")]
    [TestCase("payload", "the payload does not bind")]
    public void BadFile_IsKeptAsBad_AndTheServerHasNoReference(string damage, string reason)
    {
        var good = ModPin.Encode(ModPin.PayloadOf(Packet()), "dylan", Pinned);
        WriteVouched(Damaged(damage, good));

        pin.LoadAtStart();

        Assert.That(File.Exists(pin.FilePath), Is.False);
        Assert.That(File.Exists(Path.Combine(dir.Path, ModPin.BadFileName)), Is.True);
        Assert.That(server.InitData, Is.Null);
        Assert.That(pin.Pinned, Is.False);
        Assert.That(errors, Is.EqualTo(new[]
        {
            $"Mods: modpin.bin is unreadable ({reason}). It is kept as modpin.bin.bad and the server has no mod reference."
        }));
    }

    [Test]
    public void LoadAtStart_SetsTheInitData()
    {
        var packet = Packet();
        WritePin(packet);

        pin.LoadAtStart();

        Assert.That(logs, Is.EqualTo(new[]
        {
            $"Mods: loaded the pinned mod reference (RimWorld {GameLine.Name}.4633, 2 def types, pinned by dylan on 2026-11-14 19:02 UTC, hash {Short(packet)})."
        }));
        Assert.That(server.InitData!.ModsHash, Is.EqualTo(ModPin.HashOf(packet)));
        Assert.That(server.InitData.ModsHash, Is.EqualTo(ModPin.HashOf(packet)));
        Assert.That(pin.Pinned, Is.True);
        Assert.That(pin.PinnedBy, Is.EqualTo("dylan"));
        Assert.That(pin.PinnedUtc, Is.EqualTo(Pinned));
        Assert.That(server.InitData.RwVersion, Is.EqualTo(GameLine.Name + ".4633"));
    }

    [Test]
    public void PinOff_NeitherLoadsNorWrites()
    {
        SetPin(PinMode.Off);
        var good = WriteFile(Packet());
        var before = File.ReadAllBytes(good);

        pin.LoadAtStart();
        Assert.That(server.InitData, Is.Null);
        Assert.That(pin.Pinned, Is.False);
        Assert.That(logs, Is.Empty);

        var supplier = Add("anna", true, true);
        pin.OnSupplied(supplier, Packet(seed: 2));

        Assert.That(File.ReadAllBytes(good), Is.EqualTo(before));
        Assert.That(pin.Pinned, Is.False);
        Assert.That(pin.SuppliedBy, Is.EqualTo("anna"));
        Assert.That(pin.Decide(Add("bob", false, false)), Is.EqualTo(JoinDecision.Proceed));
    }

    [Test]
    public void PinOn_NoReference_RefusesANonAdminAndAnUnverifiedAdminName()
    {
        var anna = Add("anna", false, false);
        var dylan = Add("dylan", false, true);

        Assert.That(pin.Decide(anna), Is.EqualTo(JoinDecision.Refuse));
        Assert.That(pin.Decide(dylan), Is.EqualTo(JoinDecision.Refuse));

        Assert.That(logs, Is.EqualTo(new[]
        {
            "Mods: refused anna: the server has no mod reference and anna is not a verified admin."
        }));

        for (var i = 0; i < 59; i++) pin.OnSecond();
        pin.Decide(dylan);
        Assert.That(logs, Has.Count.EqualTo(1));

        pin.OnSecond();
        pin.Decide(dylan);
        Assert.That(logs, Has.Count.EqualTo(2));
        Assert.That(logs[1], Is.EqualTo(
            "Mods: refused dylan: the server has no mod reference and dylan is not a verified admin."));
    }

    [Test]
    public void PinOn_NoReference_AVerifiedAdminProceeds()
    {
        Assert.That(pin.Decide(Add("dylan", true, true)), Is.EqualTo(JoinDecision.Proceed));
        Assert.That(logs, Is.Empty);
    }

    // The supplier is an admin: with pin On only an admin or the armed account's verified login supplies a pinned
    // reference (spec 3.6, F-2 of the round 1 final review).
    [Test]
    public void OnSupplied_WithPinOn_WritesTheFile()
    {
        var packet = Packet();
        server.SetInitData(ModPin.InitDataOf(packet));

        pin.OnSupplied(Add("anna", true, true), packet);

        Assert.That(logs, Is.EqualTo(new[]
        {
            $"Mods: anna supplied the mod reference (RimWorld {GameLine.Name}.4633, 2 def types, hash {Short(packet)}). It is pinned."
        }));
        var file = ModPin.Decode(File.ReadAllBytes(pin.FilePath));
        Assert.That(file.PinnedBy, Is.EqualTo("anna"));
        Assert.That(file.Payload, Is.EqualTo(ModPin.PayloadOf(packet)));
        Assert.That(pin.Pinned, Is.True);
        var raised = events.Events.Single(e => e.Kind == "mods.pinned");
        Assert.That(raised.Text, Is.EqualTo("Mods: the mod reference was pinned by anna."));
        Assert.That(raised.Data["stored"], Is.EqualTo("true"));
        Assert.That(raised.Data["by"], Is.EqualTo("anna"));
        Assert.That(raised.Data["hash"], Is.EqualTo(ModPin.HashOf(packet)));
    }

    // Plan M task 5: a stored pin tells the planned list, which logs a line when the two lists match. A pin that could
    // not be stored tells it nothing.
    [TestCase(true)]
    [TestCase(false)]
    public void OnSupplied_ThatStores_CallsOnPinned(bool stores)
    {
        const string match = "Mods: the pinned list matches the planned list in modlist-planned.xml.";
        File.WriteAllText(Path.Combine(dir.Path, PlannedModListFile.FileName),
            "<ModsConfigData><activeMods><li>ludeon.rimworld</li><li>example.alpha</li></activeMods></ModsConfigData>");
        server.plannedMods = new PlannedModList(server, dir.Path);
        server.plannedMods.Load();
        if (!stores) Directory.CreateDirectory(pin.FilePath);
        var packet = Packet();
        packet.Mods =
        [
            new ClientInitDataPacket.ModData { packageIdNonUnique = "Ludeon.RimWorld", name = "Core", files = [] },
            new ClientInitDataPacket.ModData
                { packageIdNonUnique = "example.alpha", name = "Alpha", publishedFileId = 1001, files = [] }
        ];
        server.SetInitData(ModPin.InitDataOf(packet));
        logs.Clear();

        pin.OnSupplied(Add("anna", true, true), packet);

        Assert.That(pin.Pinned, Is.EqualTo(stores));
        Assert.That(logs.Count(l => l == match), Is.EqualTo(stores ? 1 : 0));
        if (stores)
            Assert.That(logs.IndexOf(match), Is.GreaterThan(logs.FindIndex(l => l.StartsWith("Mods: anna supplied"))));
    }

    // F-2 of the round 1 final review: with pin On, OnSupplied pins the list only for a supplier that Decide lets
    // supply the reference with pin On: an admin, or the verified login of the armed account. Any other supplier (one
    // that passed the pin while it was Off) leaves its list in memory unpinned, with no mods.pinned event, and an
    // arming stays. V-3 of hardening round 2's code review: the line names the verified login, since an armed
    // supplier that is not verified is the armed account.
    [TestCase("admin", true)]
    [TestCase("armed", true)]
    [TestCase("armedUnverified", false)]
    [TestCase("player", false)]
    public void OnSupplied_WithPinOn_PinsOnlyForAnAdminOrTheArmedAccount(string who, bool pinned)
    {
        var packet = Packet();
        server.SetInitData(ModPin.InitDataOf(packet));
        if (who.StartsWith("armed")) pin.Arm("anna", "console");
        logs.Clear();
        var anna = Add("anna", who != "armedUnverified", who == "admin");

        pin.OnSupplied(anna, packet);

        Assert.Multiple(() =>
        {
            Assert.That(pin.Pinned, Is.EqualTo(pinned));
            Assert.That(File.Exists(pin.FilePath), Is.EqualTo(pinned));
            Assert.That(pin.SuppliedBy, Is.EqualTo("anna"));
            Assert.That(events.Events.Any(e => e.Kind == "mods.pinned"), Is.EqualTo(pinned));
            Assert.That(logs.Single(), Is.EqualTo(
                $"Mods: anna supplied the mod reference (RimWorld {GameLine.Name}.4633, 2 def types, hash {Short(packet)})." +
                (pinned
                    ? " It is pinned."
                    : " It is not pinned, because anna is neither a verified admin nor the armed account's verified login.")));
            Assert.That(pin.ArmedName, Is.EqualTo(who == "armedUnverified" ? "anna" : null), "the arming");
        });
    }

    [Test]
    public void PinOnWithAccountsOff_LogsM11_OncePerStartAndReload()
    {
        const string line =
            "Mods: pin = \"On\" needs accounts. Without accounts nobody is a verified admin and every joiner is refused.";

        pin.LogNeedsAccounts();
        Assert.That(logs, Is.EqualTo(new[] { line }));
        pin.LogNeedsAccounts();
        Assert.That(logs, Is.EqualTo(new[] { line, line }));

        logs.Clear();
        SetPin(PinMode.Off);
        pin.LogNeedsAccounts();
        Assert.That(logs, Is.Empty);

        SetPin(PinMode.On);
        server.standaloneSettings = new StandaloneSettings
        {
            Identity = new IdentitySettings { Accounts = true },
            History = server.standaloneSettings.History,
            Ops = server.standaloneSettings.Ops,
            Lag = server.standaloneSettings.Lag
        };
        pin.LogNeedsAccounts();
        Assert.That(logs, Is.Empty);
    }

    [Test]
    public void LoadAtStart_ModListThatDoesNotDecode_IsSetAside()
    {
        var packet = Packet();
        packet.rawMods = new byte[64];
        new Random(5).NextBytes(packet.rawMods);
        WriteVouched(ModPin.Encode(ModPin.PayloadOf(packet), "dylan", Pinned));

        Assert.DoesNotThrow(() => pin.LoadAtStart());

        Assert.That(errors, Is.EqualTo(new[]
        {
            "Mods: modpin.bin is unreadable (the mod list does not decode). It is kept as modpin.bin.bad and the server has no mod reference."
        }));
        Assert.That(File.Exists(Path.Combine(dir.Path, ModPin.BadFileName)), Is.True);
        Assert.That(File.Exists(pin.FilePath), Is.False);
        Assert.That(server.InitData, Is.Null);
    }

    [Test]
    public void NoFiles_AreCreatedBeforeTheFirstWrite()
    {
        pin.LoadAtStart();
        pin.Decide(Add("anna", false, false));
        pin.Decide(Add("dylan", true, true));
        pin.OnSecond();

        Assert.That(Directory.GetFileSystemEntries(dir.Path), Is.Empty);
    }

    [Test]
    public void OnSupplied_FailedWrite_KeepsTheReferenceInMemory()
    {
        Directory.CreateDirectory(pin.FilePath);
        var packet = Packet();
        server.SetInitData(ModPin.InitDataOf(packet));

        pin.OnSupplied(Add("anna", true, true), packet);

        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Match(@"^Mods: could not write modpin\.bin: \w+\.$"));
        Assert.That(events.Events.Single(e => e.Kind == "mods.pinned").Data["stored"], Is.EqualTo("false"));
        Assert.That(pin.Pinned, Is.False);
        Assert.That(server.InitData, Is.Not.Null);
        Assert.That(logs.Single(), Does.Not.Contain("It is pinned."));
    }

    [Test]
    public void BootstrapMode_NeitherLoadsNorWritesNorRefuses()
    {
        var packet = Packet();
        WriteFile(packet);
        var before = File.ReadAllBytes(pin.FilePath);
        server.BootstrapMode = true;

        pin.LoadAtStart();
        Assert.That(server.InitData, Is.Null);
        Assert.That(logs, Is.Empty);
        Assert.That(pin.Decide(Add("anna", false, false)), Is.EqualTo(JoinDecision.Proceed));

        pin.OnSupplied(Add("dylan", true, true), Packet(seed: 3));

        Assert.That(File.ReadAllBytes(pin.FilePath), Is.EqualTo(before));
        Assert.That(logs.Single(), Does.StartWith("Mods: dylan supplied the mod reference"));
        Assert.That(logs.Single(), Does.Not.Contain("It is pinned."));
        Assert.That(events.Events.Single(e => e.Kind == "mods.pinned").Data["stored"], Is.EqualTo("false"));
        Assert.That(pin.Replace(Add("bob", true, true), Packet(seed: 4)), Is.False);
        Assert.That(File.ReadAllBytes(pin.FilePath), Is.EqualTo(before));
    }

    [Test]
    public void Arming_IsUsedOnlyByAVerifiedLogin_WhoeverArmedIt()
    {
        server.SetInitData(ModPin.InitDataOf(Packet()));
        pin.Arm("dylan", "anna");
        pin.Arm("dylan", "console");
        Assert.That(logs.Last(), Is.EqualTo(
            "Mods: armed by console. The next verified login of dylan within 10 minutes replaces the mod reference."));

        Assert.That(pin.Decide(Add("dylan", true, false)), Is.EqualTo(JoinDecision.Replace));

        logs.Clear();
        var unverified = Add("Dylan", false, false);
        Assert.That(pin.Decide(unverified), Is.EqualTo(JoinDecision.Proceed));
        Assert.That(pin.Decide(unverified), Is.EqualTo(JoinDecision.Proceed));
        Assert.That(logs, Is.EqualTo(new[]
        {
            "Mods: Dylan logged in while armed and is not verified. The arming stays."
        }));
        Assert.That(pin.ArmedName, Is.EqualTo("dylan"));
        Assert.That(events.Events.Count(e => e.Kind == "mods.armed"), Is.EqualTo(2));
    }

    [Test]
    public void Arming_ReplaceDecisionFollowsTheTable()
    {
        // With no reference, the armed verified key proceeds and supplying uses up the arming.
        pin.Arm("dylan", "console");
        var dylan = Add("dylan", true, false);
        Assert.That(pin.Decide(dylan), Is.EqualTo(JoinDecision.Proceed));
        var packet = Packet();
        server.SetInitData(ModPin.InitDataOf(packet));
        pin.OnSupplied(dylan, packet);
        Assert.That(pin.ArmedName, Is.Null);

        // With a reference, anyone not armed proceeds.
        Assert.That(pin.Decide(Add("bob", true, false)), Is.EqualTo(JoinDecision.Proceed));
    }

    [Test]
    public void Arming_EndsAfterArmMinutes()
    {
        pin.Arm("dylan", "console");
        Assert.That(pin.ArmedSecondsLeft, Is.EqualTo(600));

        for (var i = 0; i < 599; i++) pin.OnSecond();
        Assert.That(pin.ArmedName, Is.EqualTo("dylan"));
        Assert.That(pin.ArmedSecondsLeft, Is.EqualTo(1));

        logs.Clear();
        pin.OnSecond();

        Assert.That(logs, Is.EqualTo(new[] { "Mods: the arming for dylan ended unused." }));
        Assert.That(pin.ArmedName, Is.Null);
    }

    [Test]
    public void Replace_WritesTheFile_SwapsTheReference_DisconnectsTheOthers()
    {
        var old = Packet(seed: 1);
        server.SetInitData(ModPin.InitDataOf(old));
        var anna = AccountTestPlayers.AddPlaying(server, "anna");
        var bob = AccountTestPlayers.AddPlaying(server, "bob");
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan");
        pin.Arm("dylan", "console");
        var fresh = Packet(version: GameLine.Name + ".4700", defTypes: 3, seed: 9);

        Assert.That(pin.Replace(dylan, fresh), Is.True);

        Assert.That(ModPin.Decode(File.ReadAllBytes(pin.FilePath)).PinnedBy, Is.EqualTo("dylan"));
        Assert.That(server.InitData!.ModsHash, Is.EqualTo(ModPin.HashOf(fresh)));
        Assert.That(server.InitData.RwVersion, Is.EqualTo(GameLine.Name + ".4700"));
        const string text = "The server's mod list changed. Restart the game with the new mods and join again.";
        Assert.That(AccountTestPlayers.Conn(anna).CloseText, Is.EqualTo(text));
        Assert.That(AccountTestPlayers.Conn(bob).CloseText, Is.EqualTo(text));
        Assert.That(AccountTestPlayers.Conn(dylan).CloseText, Is.Null);
        Assert.That(logs.Last(), Is.EqualTo(
            $"Mods: dylan replaced the mod reference (RimWorld {GameLine.Name}.4700, 3 def types, hash {Short(fresh)}). Disconnected 2 other players."));
        Assert.That(pin.ArmedName, Is.Null);
        var raised = events.Events.Single(e => e.Kind == "mods.pinned");
        Assert.That(raised.Text, Is.EqualTo("Mods: the mod reference was pinned by dylan."));
        Assert.That(raised.Data["stored"], Is.EqualTo("true"));
        Assert.That(raised.Data.Values.Any(v => v.Contains(GameLine.Name + ".4700")), Is.False);
    }

    // B3 of hard2-run/verify-probe-r1.md (Hard2ProbeR1Pin.ArmedReplacementInFlight_TheArmingChanges) and V-2 of
    // verify-code-r1.md. Replace checked the arming only at Decide. A replacement on its way when the owner armed
    // another name, when the arming ran out, or when a reload left the login unverified still wrote modpin.bin, and its
    // disarm ended the newer arming. Replace now asks MaySupplyWithPinOn again when the list arrives, as OnSupplied
    // does: for a supplier that may no longer supply with pin On, the list replaces the reference in memory only,
    // unpinned, with no mods.pinned event, and the arming (a newer one, or the supplier's own) stays.
    [TestCase("rearm")]
    [TestCase("expire")]
    [TestCase("unverified")]
    public void Replace_WhenTheArmingChangedOnTheWay_KeepsTheListInMemoryUnpinned(string change)
    {
        var old = Packet(seed: 1);
        WritePin(old);
        var before = File.ReadAllBytes(pin.FilePath);
        pin.LoadAtStart();
        var anna = AccountTestPlayers.AddPlaying(server, "anna");
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan");
        pin.Arm("dylan", "console");
        Assert.That(pin.Decide(dylan), Is.EqualTo(JoinDecision.Replace));
        switch (change)
        {
            case "rearm":
                pin.Arm("bob", "console");
                break;
            case "expire":
                for (var i = 0; i < 600; i++) pin.OnSecond();
                break;
            default:
                pin.IsVerified = _ => false;
                break;
        }
        logs.Clear();
        var fresh = Packet(version: GameLine.Name + ".4700", defTypes: 3, seed: 9);

        Assert.That(pin.Replace(dylan, fresh), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllBytes(pin.FilePath), Is.EqualTo(before), "modpin.bin");
            Assert.That(pin.Pinned, Is.False, "Pinned");
            Assert.That(pin.SuppliedBy, Is.EqualTo("dylan"));
            Assert.That(server.InitData!.ModsHash, Is.EqualTo(ModPin.HashOf(fresh)), "the reference in memory");
            Assert.That(AccountTestPlayers.Conn(anna).CloseText,
                Is.EqualTo("The server's mod list changed. Restart the game with the new mods and join again."));
            Assert.That(AccountTestPlayers.Conn(dylan).CloseText, Is.Null);
            Assert.That(logs, Is.EqualTo(new[]
            {
                $"Mods: dylan replaced the mod reference (RimWorld {GameLine.Name}.4700, 3 def types, hash {Short(fresh)}). It is not " +
                "pinned, because dylan is neither a verified admin nor the armed account's verified login. Disconnected 1 " +
                "other players."
            }));
            Assert.That(events.Events.Any(e => e.Kind == "mods.pinned"), Is.False, "mods.pinned");
            Assert.That(pin.ArmedName, Is.EqualTo(change switch { "rearm" => "bob", "unverified" => "dylan", _ => null }),
                "the arming");
        });
    }

    // The same check lets an admin through, since an admin may supply the reference with pin On: an armed admin's
    // replacement is pinned when the arming moved on its way, and the arming of the other name stays.
    [Test]
    public void Replace_ByAnAdmin_AfterTheArmingMoved_IsPinned_AndTheNewArmingStays()
    {
        WritePin(Packet(seed: 1));
        pin.LoadAtStart();
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan", admin: true);
        pin.Arm("dylan", "console");
        Assert.That(pin.Decide(dylan), Is.EqualTo(JoinDecision.Replace));
        pin.Arm("bob", "console");
        var fresh = Packet(seed: 9);

        Assert.That(pin.Replace(dylan, fresh), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(ModPin.Decode(File.ReadAllBytes(pin.FilePath)).Payload, Is.EqualTo(ModPin.PayloadOf(fresh)));
            Assert.That(pin.Pinned, Is.True);
            Assert.That(pin.ArmedName, Is.EqualTo("bob"), "the arming");
            Assert.That(events.Events.Single(e => e.Kind == "mods.pinned").Data["stored"], Is.EqualTo("true"));
        });
    }

    [Test]
    public void Replace_KeepsTheNewestGenerationAsAutoPin_BeforeTheNewReferenceIsPinned()
    {
        server.SetInitData(ModPin.InitDataOf(Packet(seed: 1)));
        Generations.Write(dir.Path, 1, Pinned.AddMinutes(-5), tick: 10);
        Generations.Write(dir.Path, 2, Pinned.AddMinutes(-4), tick: 20);
        server.history = Generations.History(server, dir.Path);
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan");
        pin.Arm("dylan", "console");

        Assert.That(pin.Replace(dylan, Packet(version: GameLine.Name + ".4700", defTypes: 3, seed: 9)), Is.True);

        Assert.That(server.history.ResolveLabel("auto-pin")!.Seq, Is.EqualTo(2));
        Assert.That(events.Events.Count(e => e.Kind == "rollback.kept"), Is.EqualTo(1));
    }

    [Test]
    public void Replace_WithNoHistory_WorksAsBefore()
    {
        server.SetInitData(ModPin.InitDataOf(Packet(seed: 1)));
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan");
        pin.Arm("dylan", "console");

        Assert.That(server.history, Is.Null);
        Assert.That(pin.Replace(dylan, Packet(seed: 9)), Is.True);
    }

    [Test]
    public void Replace_ARefusedWrite_StillWorksWhenTheKeepFails()
    {
        server.SetInitData(ModPin.InitDataOf(Packet(seed: 1)));
        Generations.Write(dir.Path, 1, Pinned.AddMinutes(-5), tick: 10);
        server.history = Generations.History(server, dir.Path);
        server.history.Files.FailName = "keeps.toml";
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan");
        pin.Arm("dylan", "console");

        Assert.That(pin.Replace(dylan, Packet(seed: 9)), Is.True);
        Assert.That(server.history.ResolveLabel("auto-pin"), Is.Null);
    }

    [Test]
    public void Replace_WhenNotPinned_KeepsNothing()
    {
        server.SetInitData(ModPin.InitDataOf(Packet(seed: 1)));
        Generations.Write(dir.Path, 1, Pinned.AddMinutes(-5), tick: 10);
        server.history = Generations.History(server, dir.Path);
        var anna = AccountTestPlayers.AddPlaying(server, "anna");

        pin.Replace(anna, Packet(seed: 9));

        Assert.That(server.history.ResolveLabel("auto-pin"), Is.Null);
    }

    [Test]
    public void Replace_FailedWrite_KeepsTheOldReferenceAndTheArming()
    {
        var old = Packet(seed: 1);
        server.SetInitData(ModPin.InitDataOf(old));
        Directory.CreateDirectory(pin.FilePath);
        var anna = AccountTestPlayers.AddPlaying(server, "anna");
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan");
        pin.Arm("dylan", "console");

        Assert.That(pin.Replace(dylan, Packet(seed: 9)), Is.False);

        Assert.That(errors.Single(), Does.Match(@"^Mods: could not write modpin\.bin: \w+\.$"));
        Assert.That(server.InitData!.ModsHash, Is.EqualTo(ModPin.HashOf(old)));
        Assert.That(pin.ArmedName, Is.EqualTo("dylan"));
        Assert.That(AccountTestPlayers.Conn(anna).CloseText, Is.Null);
        Assert.That(events.Events.Any(e => e.Kind == "mods.pinned"), Is.False);
    }

    [Test]
    public void Replace_ModListThatDoesNotDecode_WritesNothing()
    {
        var old = Packet(seed: 1);
        server.SetInitData(ModPin.InitDataOf(old));
        var anna = AccountTestPlayers.AddPlaying(server, "anna");
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan");
        pin.Arm("dylan", "console");
        var bad = Packet(seed: 9);
        bad.rawMods = [1, 2, 3, 4, 5];

        Assert.That(pin.Replace(dylan, bad), Is.False);

        Assert.That(File.Exists(pin.FilePath), Is.False);
        Assert.That(server.InitData!.ModsHash, Is.EqualTo(ModPin.HashOf(old)));
        Assert.That(pin.ArmedName, Is.EqualTo("dylan"));
        Assert.That(AccountTestPlayers.Conn(anna).CloseText, Is.Null);
        Assert.That(events.Events.Any(e => e.Kind == "mods.pinned"), Is.False);
    }

    [Test]
    public void Replace_DuplicateDefName_WritesNothing()
    {
        var old = Packet(seed: 1);
        server.SetInitData(ModPin.InitDataOf(old));
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan");
        pin.Arm("dylan", "console");
        var bad = Packet(seed: 9);
        bad.defInfos = [bad.defInfos[0], bad.defInfos[0]];

        Assert.That(pin.Replace(dylan, bad), Is.False);

        Assert.That(File.Exists(pin.FilePath), Is.False);
        Assert.That(server.InitData!.ModsHash, Is.EqualTo(ModPin.HashOf(old)));
        Assert.That(pin.ArmedName, Is.EqualTo("dylan"));
    }

    [Test]
    public void ReloadFromOffToOn_WritesNothing()
    {
        SetPin(PinMode.Off);
        var packet = Packet();
        server.SetInitData(ModPin.InitDataOf(packet));
        pin.OnSupplied(Add("anna", true, false), packet);

        SetPin(PinMode.On);

        Assert.That(File.Exists(pin.FilePath), Is.False);
        Assert.That(pin.Pinned, Is.False);
        Assert.That(pin.SuppliedBy, Is.EqualTo("anna"));
    }

    [Test]
    public void Arming_DoesNotAffectAPlayerAlreadyOnline()
    {
        var packet = Packet();
        server.SetInitData(ModPin.InitDataOf(packet));
        var anna = AccountTestPlayers.AddPlaying(server, "anna");

        pin.Arm("anna", "console");

        Assert.That(AccountTestPlayers.Conn(anna).CloseText, Is.Null);
        Assert.That(server.playerManager.Players, Does.Contain(anna));
        Assert.That(server.InitData!.ModsHash, Is.EqualTo(ModPin.HashOf(packet)));
    }

    [Test]
    public void MismatchReport_OncePerAccountInTenMinutes()
    {
        var anna = Add("Anna", false, false);
        var bob = Add("bob", false, false);

        Assert.That(pin.ShouldReportMismatch(anna), Is.True);
        Assert.That(pin.ShouldReportMismatch(bob), Is.True);
        for (var i = 0; i < 599; i++) pin.OnSecond();
        Assert.That(pin.ShouldReportMismatch(anna), Is.False);
        pin.OnSecond();
        Assert.That(pin.MismatchTableCount, Is.EqualTo(0));
        Assert.That(pin.ShouldReportMismatch(anna), Is.True);
        Assert.That(pin.MismatchTableCount, Is.EqualTo(1));
    }

    [Test]
    public void SetInitData_ReplacesTheReference()
    {
        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Waiting));
        var first = ModPin.InitDataOf(Packet(seed: 1));
        server.SetInitData(first);
        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Complete));
        Assert.That(server.InitData, Is.SameAs(first));

        var second = ModPin.InitDataOf(Packet(seed: 2));
        server.SetInitData(second);

        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Complete));
        Assert.That(server.InitData, Is.SameAs(second));
        Assert.That(server.InitDataTask().Result, Is.SameAs(second));
    }

    // Spec 6.5b: modpin.build holds the build that made the pin and the SHA-256 of that modpin.bin. A start on another
    // build holds no reference, keeps modpin.bin and waits for the first verified admin, who pins again.
    private void WriteBuild(string text) => File.WriteAllText(pin.BuildFilePath, text);

    // modpin.build as the server writes it for the modpin.bin on disk.
    private void WriteBuildFor(string build) =>
        WriteBuild(build + "\n" + HistoryText.Sha256Hex(File.ReadAllBytes(pin.FilePath)) + "\n");

    private static string BuildTextOf(byte[] modpinBin) =>
        MpVersion.Version + "\n" + HistoryText.Sha256Hex(modpinBin) + "\n";

    private const string PinsAgain = ", so the first verified admin login pins the mod reference again.";

    // A start on another build: the old pin is on disk with its modpin.build, and the server holds no reference.
    private byte[] StartOnAnotherBuild()
    {
        var before = File.ReadAllBytes(WriteFile(Packet()));
        WriteBuildFor("0.11.5+0000000");
        pin.LoadAtStart();
        Assert.That(pin.BuildChanged, Is.True);
        return before;
    }

    // RequestInitData sets the reference in memory, then hands the list to OnSupplied.
    private void Supply(ServerPlayer supplier, ClientInitDataPacket packet)
    {
        server.SetInitData(ModPin.InitDataOf(packet));
        pin.OnSupplied(supplier, packet);
    }

    [Test]
    public void LoadAtStart_WithTheServersBuild_LoadsThePin()
    {
        WriteFile(Packet());
        WriteBuildFor(MpVersion.Version);

        pin.LoadAtStart();

        Assert.That(pin.Pinned, Is.True);
        Assert.That(server.InitData, Is.Not.Null);
        Assert.That(pin.BuildChanged, Is.False);
    }

    [Test]
    public void LoadAtStart_WithAnotherBuild_HoldsNoReference_KeepsTheFile_AndSaysSo()
    {
        var before = File.ReadAllBytes(WriteFile(Packet()));
        WriteBuildFor("0.11.5+0000000");

        pin.LoadAtStart();

        Assert.That(server.InitData, Is.Null);
        Assert.That(pin.Pinned, Is.False);
        Assert.That(pin.BuildChanged, Is.True);
        Assert.That(File.ReadAllBytes(pin.FilePath), Is.EqualTo(before));
        Assert.That(logs, Is.EqualTo(new[]
        {
            "Mods: modpin.bin was pinned on build 0.11.5+0000000. This server runs " + MpVersion.Version + PinsAgain
        }));
    }

    // M-4 of the Task 9 review: a modpin.build of this build beside another modpin.bin (a crash between the two writes,
    // a restored modpin.bin, or a re-pin by an older build) does not vouch for that file.
    [Test]
    public void LoadAtStart_WithTheHashOfAnotherModpinBin_CountsAsAnotherBuild()
    {
        WriteFile(Packet(seed: 1));
        WriteBuildFor(MpVersion.Version);
        var before = File.ReadAllBytes(WriteFile(Packet(seed: 2)));

        pin.LoadAtStart();

        Assert.That(server.InitData, Is.Null);
        Assert.That(pin.BuildChanged, Is.True);
        Assert.That(File.ReadAllBytes(pin.FilePath), Is.EqualTo(before));
        Assert.That(File.Exists(Path.Combine(dir.Path, ModPin.BadFileName)), Is.False);
        Assert.That(logs, Is.EqualTo(new[] { "Mods: modpin.build describes another modpin.bin" + PinsAgain }));
    }

    // The one-line modpin.build of the branch's first commit names the build only. No released build wrote it.
    [Test]
    public void LoadAtStart_WithAModpinBuildThatHasNoHash_CountsAsAnotherBuild()
    {
        WriteFile(Packet());
        WriteBuild(MpVersion.Version + "\n");

        pin.LoadAtStart();

        Assert.That(server.InitData, Is.Null);
        Assert.That(pin.BuildChanged, Is.True);
        Assert.That(logs, Is.EqualTo(new[] { "Mods: modpin.build holds no hash of modpin.bin" + PinsAgain }));
    }

    // M-8 of the Task 9 review.
    [Test]
    public void LoadAtStart_WithAnEmptyModpinBuild_CountsAsAnotherBuild_AndSaysItIsEmpty()
    {
        WriteFile(Packet());
        WriteBuild("\n");

        pin.LoadAtStart();

        Assert.That(server.InitData, Is.Null);
        Assert.That(pin.BuildChanged, Is.True);
        Assert.That(logs, Is.EqualTo(new[] { "Mods: modpin.build is empty" + PinsAgain }));
    }

    [Test]
    public void AfterAnotherBuild_ANonAdminIsRefusedWithTheNewBuildText_AndAVerifiedAdminProceeds()
    {
        StartOnAnotherBuild();

        Assert.That(pin.Decide(Add("anna", true, false)), Is.EqualTo(JoinDecision.Refuse));
        Assert.That(pin.RefusalText, Is.EqualTo(ModPin.NewBuildText));
        Assert.That(pin.Decide(Add("dylan", true, true)), Is.EqualTo(JoinDecision.Proceed));
    }

    // A server with no modpin.bin at all has no build change: it waits for its first admin with today's text.
    [Test]
    public void WithoutAPinFile_TheRefusalTextIsToday()
    {
        pin.LoadAtStart();

        Assert.That(pin.BuildChanged, Is.False);
        Assert.That(pin.Decide(Add("anna", true, false)), Is.EqualTo(JoinDecision.Refuse));
        Assert.That(pin.RefusalText, Is.EqualTo(ModPin.NoReferenceText));
    }

    // I-1 of the whole-branch review: a pin without modpin.build (every pin made before Task 9, such as the live 5706
    // pin, whose list names the upstream id) counts as another build. The server keeps the file, holds no reference
    // and waits for the first verified admin, so no friend joins against the old list before the owner.
    [Test]
    public void LoadAtStart_WithoutModpinBuild_CountsAsAnotherBuild_KeepsTheFile_AndSaysSo()
    {
        var before = File.ReadAllBytes(WriteFile(Packet()));

        pin.LoadAtStart();

        Assert.Multiple(() =>
        {
            Assert.That(server.InitData, Is.Null);
            Assert.That(pin.Pinned, Is.False);
            Assert.That(pin.BuildChanged, Is.True);
            Assert.That(pin.WaitsForAdmin, Is.True);
            Assert.That(File.ReadAllBytes(pin.FilePath), Is.EqualTo(before));
            Assert.That(File.Exists(pin.BuildFilePath), Is.False, "the start writes no modpin.build");
            Assert.That(File.Exists(Path.Combine(dir.Path, ModPin.BadFileName)), Is.False);
            Assert.That(logs, Is.EqualTo(new[] { "Mods: modpin.bin has no modpin.build beside it" + PinsAgain }));
            Assert.That(errors, Is.Empty);
        });
    }

    // The start does not read a modpin.bin that modpin.build does not vouch for, so a damaged one without modpin.build
    // stays where it is, as one from another build does.
    [Test]
    public void LoadAtStart_ADamagedPinWithoutModpinBuild_CountsAsAnotherBuild_AndIsNotSetAside()
    {
        File.WriteAllBytes(pin.FilePath, [1, 2, 3, 4, 5, 6, 7, 8]);

        pin.LoadAtStart();

        Assert.That(pin.BuildChanged, Is.True);
        Assert.That(File.Exists(pin.FilePath), Is.True);
        Assert.That(File.Exists(Path.Combine(dir.Path, ModPin.BadFileName)), Is.False);
        Assert.That(errors, Is.Empty);
    }

    // The switch release needs no mods pin: a friend is refused with the new build text, and the owner's first join
    // pins their list on this build, keeps the old pin as modpin.bin.prev and writes modpin.build.
    [Test]
    public void WithoutModpinBuild_OthersAreRefused_AndTheFirstAdminRepinsAtTheWorldRequest()
    {
        var before = File.ReadAllBytes(WriteFile(Packet()));
        pin.LoadAtStart();

        Assert.That(pin.Decide(Add("anna", true, false)), Is.EqualTo(JoinDecision.Refuse));
        Assert.That(pin.RefusalText, Is.EqualTo(ModPin.NewBuildText));
        var dylan = Add("dylan", true, true);
        Assert.That(pin.Decide(dylan), Is.EqualTo(JoinDecision.Proceed));
        var packet = Packet(seed: 2);
        Supply(dylan, packet);
        Assert.That(File.ReadAllBytes(pin.FilePath), Is.EqualTo(before), "nothing is stored before the world request");
        Assert.That(pin.Decide(Add("bert", true, true)), Is.EqualTo(JoinDecision.Refuse));

        pin.OnWorldRequest(dylan);

        var stored = File.ReadAllBytes(pin.FilePath);
        Assert.Multiple(() =>
        {
            Assert.That(ModPin.Decode(stored).Payload, Is.EqualTo(ModPin.PayloadOf(packet)));
            Assert.That(File.ReadAllText(pin.BuildFilePath), Is.EqualTo(BuildTextOf(stored)));
            Assert.That(File.ReadAllBytes(pin.PrevFilePath), Is.EqualTo(before));
            Assert.That(pin.Pinned, Is.True);
            Assert.That(pin.BuildChanged, Is.False);
            Assert.That(pin.Decide(Add("carl", true, false)), Is.EqualTo(JoinDecision.Proceed));
        });
    }

    // I-1 of the Task 9 review: the server cannot see a joiner's build, so the list of the first admin after a build
    // change is kept in memory and stored only when their join reaches Client_WorldRequest. A client of another build
    // stops at the join data and never gets there.
    [Test]
    public void AfterAnotherBuild_TheAdminsList_IsStoredOnlyWhenHisJoinReachesTheWorldRequest()
    {
        var before = StartOnAnotherBuild();
        var buildBefore = File.ReadAllText(pin.BuildFilePath);
        var dylan = Add("dylan", true, true);
        var packet = Packet(seed: 2);

        Supply(dylan, packet);

        Assert.That(File.ReadAllBytes(pin.FilePath), Is.EqualTo(before));
        Assert.That(File.ReadAllText(pin.BuildFilePath), Is.EqualTo(buildBefore));
        Assert.That(pin.Pinned, Is.False);
        Assert.That(pin.BuildChanged, Is.True);
        Assert.That(pin.PendingBy, Is.EqualTo("dylan"));
        Assert.That(events.Events.Any(e => e.Kind == "mods.pinned"), Is.False);
        Assert.That(logs, Does.Contain($"Mods: dylan supplied the mod reference (RimWorld {GameLine.Name}.4633, 2 def types, hash " +
                                       $"{Short(packet)}). It is pinned when dylan finishes joining on this build."));

        // Other joiners, admins too, keep getting the new build text until the store.
        Assert.That(pin.Decide(Add("anna", true, true)), Is.EqualTo(JoinDecision.Refuse));
        Assert.That(pin.RefusalText, Is.EqualTo(ModPin.NewBuildText));

        pin.OnWorldRequest(dylan);

        var stored = File.ReadAllBytes(pin.FilePath);
        Assert.That(ModPin.Decode(stored).Payload, Is.EqualTo(ModPin.PayloadOf(packet)));
        Assert.That(File.ReadAllText(pin.BuildFilePath), Is.EqualTo(BuildTextOf(stored)));
        Assert.That(pin.Pinned, Is.True);
        Assert.That(pin.BuildChanged, Is.False);
        Assert.That(pin.PendingBy, Is.Null);
        Assert.That(events.Events.Single(e => e.Kind == "mods.pinned").Data!["stored"], Is.EqualTo("true"));
        Assert.That(logs, Does.Contain("Mods: dylan joined on this build. The mod reference is pinned."));
        Assert.That(pin.Decide(Add("bert", true, false)), Is.EqualTo(JoinDecision.Proceed));
    }

    [Test]
    public void AfterAnotherBuild_AnAdminWhoLeavesBeforeTheWorldRequest_StoresNothing_AndTheServerWaitsAgain()
    {
        var before = StartOnAnotherBuild();
        var buildBefore = File.ReadAllText(pin.BuildFilePath);
        var dylan = Add("dylan", true, true);
        Supply(dylan, Packet(seed: 2));

        dylan.Disconnect("left");

        Assert.That(File.ReadAllBytes(pin.FilePath), Is.EqualTo(before));
        Assert.That(File.ReadAllText(pin.BuildFilePath), Is.EqualTo(buildBefore));
        Assert.That(File.Exists(Path.Combine(dir.Path, ModPin.PrevFileName)), Is.False);
        Assert.That(server.InitData, Is.Null);
        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Waiting));
        Assert.That(pin.Pinned, Is.False);
        Assert.That(pin.BuildChanged, Is.True);
        Assert.That(pin.PendingBy, Is.Null);
        Assert.That(events.Events.Any(e => e.Kind == "mods.pinned"), Is.False);
        Assert.That(logs, Does.Contain("Mods: dylan left before the join finished on this build. Nothing was pinned, " +
                                       "and the server waits for an admin again."));
        Assert.That(pin.Decide(Add("anna", true, false)), Is.EqualTo(JoinDecision.Refuse));
        Assert.That(pin.RefusalText, Is.EqualTo(ModPin.NewBuildText));
        Assert.That(pin.Decide(Add("bert", true, true)), Is.EqualTo(JoinDecision.Proceed));
    }

    // A second admin who passed Decide before the list arrived checks their defs against that list. When the supplier
    // leaves, the list is dropped, so that admin leaves too and joins again on the next list.
    [Test]
    public void AfterAnotherBuild_WhenTheSupplierLeaves_OthersOnHisListAreDisconnected()
    {
        StartOnAnotherBuild();
        var dylan = Add("dylan", true, true);
        var anna = Add("anna", true, true);
        Supply(dylan, Packet(seed: 2));

        dylan.Disconnect("left");

        Assert.That(server.playerManager.Players, Does.Not.Contain(anna));
        Assert.That(server.InitData, Is.Null);
    }

    // A store that fails at the world request leaves the list in memory unpinned, as a failed store did before. The
    // server then holds a reference, so it no longer says that it waits for an admin.
    [Test]
    public void AfterAnotherBuild_AFailedStore_KeepsTheListUnpinned_AndTheServerNoLongerWaits()
    {
        StartOnAnotherBuild();
        var dylan = Add("dylan", true, true);
        Supply(dylan, Packet(seed: 2));
        Directory.CreateDirectory(pin.FilePath + ".tmp");

        pin.OnWorldRequest(dylan);

        Assert.That(errors, Has.Some.Match(@"^Mods: could not write modpin\.bin: \w+\.$"));
        Assert.That(pin.Pinned, Is.False);
        Assert.That(server.InitData, Is.Not.Null);
        Assert.That(pin.WaitsForAdmin, Is.False);
        Assert.That(pin.Decide(Add("bert", true, false)), Is.EqualTo(JoinDecision.Proceed));
    }

    private int ArmSeconds => HistorySettings.Of(server).Mods.ArmMinutes * 60;

    private void Seconds(int n)
    {
        for (var i = 0; i < n; i++) pin.OnSecond();
    }

    // N-1 of the Task 9 re-review: the right to pin is checked again at the world request. An arming that ran out
    // while the player sat at a dialog before it stores nothing, and the list stays in memory unpinned.
    [Test]
    public void AfterAnotherBuild_AnArmingThatRunsOutBeforeTheWorldRequest_StoresNothing()
    {
        var before = StartOnAnotherBuild();
        var buildBefore = File.ReadAllText(pin.BuildFilePath);
        pin.IsVerified = p => p.Username == "anna";
        pin.Arm("anna", "console");
        Seconds(ArmSeconds / 2);
        var anna = Add("anna", true, false);
        Assert.That(pin.Decide(anna), Is.EqualTo(JoinDecision.Proceed));
        Supply(anna, Packet(seed: 3));
        Seconds(ArmSeconds - ArmSeconds / 2);
        Assert.That(pin.ArmedName, Is.Null);
        Assert.That(pin.PendingBy, Is.EqualTo("anna"));

        pin.OnWorldRequest(anna);

        Assert.That(File.ReadAllBytes(pin.FilePath), Is.EqualTo(before));
        Assert.That(File.ReadAllText(pin.BuildFilePath), Is.EqualTo(buildBefore));
        Assert.That(File.Exists(pin.PrevFilePath), Is.False);
        Assert.That(pin.Pinned, Is.False);
        Assert.That(pin.BuildChanged, Is.True);
        Assert.That(pin.PendingBy, Is.Null);
        Assert.That(server.InitData, Is.Not.Null);
        Assert.That(events.Events.Any(e => e.Kind == "mods.pinned"), Is.False);
        Assert.That(logs, Does.Contain("Mods: anna joined on this build. It is not pinned, because anna is neither a " +
                                       "verified admin nor the armed account's verified login."));
    }

    // N-2 of the Task 9 re-review: with pin Off nobody waits, so mods status must not say the server waits.
    [Test]
    public void AfterAnotherBuild_AReloadToPinOff_EndsTheWait()
    {
        StartOnAnotherBuild();
        Assert.That(pin.WaitsForAdmin, Is.True);

        SetPin(PinMode.Off);
        pin.AfterReload();

        Assert.That(pin.WaitsForAdmin, Is.False);
        Assert.That(pin.Decide(Add("anna", true, false)), Is.EqualTo(JoinDecision.Proceed));
    }

    // N-4 of the Task 9 re-review: a supplier who never reaches the world request blocks every other joiner. After
    // armMinutes the server drops their list, disconnects them and the others on that list, and waits again.
    [Test]
    public void AfterAnotherBuild_ASupplierWhoDoesNotFinishWithinArmMinutes_IsDisconnected_AndTheServerWaitsAgain()
    {
        var before = StartOnAnotherBuild();
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan", true, true);
        var anna = AccountTestPlayers.AddPlaying(server, "anna", true, true);
        Supply(dylan, Packet(seed: 2));

        Seconds(ArmSeconds - 1);
        Assert.That(pin.PendingBy, Is.EqualTo("dylan"));
        Assert.That(server.playerManager.Players, Does.Contain(dylan));

        pin.OnSecond();

        Assert.That(pin.PendingBy, Is.Null);
        Assert.That(server.playerManager.Players, Does.Not.Contain(dylan).And.Not.Contain(anna));
        Assert.That(AccountTestPlayers.Conn(dylan).CloseText, Is.EqualTo(ModPin.JoinTooSlowText));
        Assert.That(AccountTestPlayers.Conn(anna).CloseText, Is.EqualTo(ModPin.NewBuildText));
        Assert.That(server.InitData, Is.Null);
        Assert.That(server.InitDataState, Is.EqualTo(InitDataState.Waiting));
        Assert.That(File.ReadAllBytes(pin.FilePath), Is.EqualTo(before));
        Assert.That(pin.Pinned, Is.False);
        Assert.That(pin.BuildChanged, Is.True);
        Assert.That(pin.WaitsForAdmin, Is.True);
        Assert.That(events.Events.Any(e => e.Kind == "mods.pinned"), Is.False);
        Assert.That(logs, Does.Contain($"Mods: dylan did not finish joining within {ArmSeconds / 60} minutes. Nothing " +
                                       "was pinned, and the server waits for an admin again."));
        Assert.That(logs.Count(l => l.Contains("left before the join finished")), Is.EqualTo(0));
        Assert.That(pin.Decide(Add("bert", true, true)), Is.EqualTo(JoinDecision.Proceed));
    }

    // A supplier who reaches the world request in time pins, and the time limit is gone after that.
    [Test]
    public void AfterAnotherBuild_ASupplierWhoFinishesInTime_IsNotDisconnectedLater()
    {
        StartOnAnotherBuild();
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan", true, true);
        Supply(dylan, Packet(seed: 2));
        Seconds(ArmSeconds - 1);

        pin.OnWorldRequest(dylan);
        Seconds(ArmSeconds * 2);

        Assert.That(pin.Pinned, Is.True);
        Assert.That(server.playerManager.Players, Does.Contain(dylan));
    }

    // M-5 of the Task 9 review: the automatic re-pin keeps the previous modpin.bin as modpin.bin.prev, one copy.
    [Test]
    public void AfterAnotherBuild_TheRepin_KeepsThePreviousModpinBinAsPrev()
    {
        var before = StartOnAnotherBuild();
        var prev = Path.Combine(dir.Path, ModPin.PrevFileName);
        File.WriteAllText(prev, "an older copy");
        var dylan = Add("dylan", true, true);
        Supply(dylan, Packet(seed: 2));

        Assert.That(File.ReadAllText(prev), Is.EqualTo("an older copy"));

        pin.OnWorldRequest(dylan);

        Assert.That(File.ReadAllBytes(prev), Is.EqualTo(before));
        Assert.That(pin.PrevFilePath, Is.EqualTo(prev));
    }

    // M-7 of the Task 9 review: the armed account's verified login may re-pin while the server waits.
    [Test]
    public void AfterAnotherBuild_TheArmedVerifiedNonAdmin_RepinsAtTheWorldRequest()
    {
        StartOnAnotherBuild();
        pin.IsVerified = p => p.Username == "anna";
        pin.Arm("anna", "console");
        var anna = Add("anna", true, false);

        Assert.That(pin.Decide(anna), Is.EqualTo(JoinDecision.Proceed));
        Supply(anna, Packet(seed: 3));
        Assert.That(pin.ArmedName, Is.EqualTo("anna"));
        pin.OnWorldRequest(anna);

        var stored = File.ReadAllBytes(pin.FilePath);
        Assert.That(ModPin.Decode(stored).PinnedBy, Is.EqualTo("anna"));
        Assert.That(File.ReadAllText(pin.BuildFilePath), Is.EqualTo(BuildTextOf(stored)));
        Assert.That(pin.BuildChanged, Is.False);
        Assert.That(pin.ArmedName, Is.Null);
    }

    // M-7 of the Task 9 review: a reload that turns pin On reads modpin.build as a start does.
    [Test]
    public void ReloadToPinOn_WithAPinFromAnotherBuild_LoadsNothing_AndSaysSo()
    {
        SetPin(PinMode.Off);
        var before = File.ReadAllBytes(WriteFile(Packet()));
        WriteBuildFor("0.11.5+0000000");
        pin.LoadAtStart();
        Assert.That(pin.BuildChanged, Is.False);

        SetPin(PinMode.On);
        pin.AfterReload();

        Assert.That(server.InitData, Is.Null);
        Assert.That(pin.Pinned, Is.False);
        Assert.That(pin.BuildChanged, Is.True);
        Assert.That(File.ReadAllBytes(pin.FilePath), Is.EqualTo(before));
        Assert.That(logs, Is.EqualTo(new[]
        {
            "Mods: modpin.bin was pinned on build 0.11.5+0000000. This server runs " + MpVersion.Version + PinsAgain
        }));
    }

    [Test]
    public void OnSupplied_WithoutABuildChange_WritesTheBuildFileAtOnce()
    {
        pin.LoadAtStart();

        Supply(Add("dylan", true, true), Packet(seed: 2));

        Assert.That(File.ReadAllText(pin.BuildFilePath), Is.EqualTo(BuildTextOf(File.ReadAllBytes(pin.FilePath))));
        Assert.That(pin.BuildChanged, Is.False);
        Assert.That(pin.Pinned, Is.True);
        Assert.That(File.Exists(pin.PrevFilePath), Is.False);
    }

    [Test]
    public void Replace_WritesTheBuildFile()
    {
        server.SetInitData(ModPin.InitDataOf(Packet(seed: 1)));
        AccountTestPlayers.AddPlaying(server, "anna");
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan");
        pin.Arm("dylan", "console");

        Assert.That(pin.Replace(dylan, Packet(version: GameLine.Name + ".4700", defTypes: 3, seed: 9)), Is.True);

        Assert.That(File.ReadAllText(pin.BuildFilePath), Is.EqualTo(BuildTextOf(File.ReadAllBytes(pin.FilePath))));
    }

    // A later start of this server on the same data folder, with the same settings.
    private ModPin NextStart()
    {
        var later = TestServers.Standalone(dir.Path);
        later.standaloneSettings = server.standaloneSettings;
        var next = later.modPin = new ModPin(later, dir.Path);
        next.LoadAtStart();
        MultiplayerServer.instance = server;
        return next;
    }

    // The pin stands in memory when only modpin.build cannot be written. M-5 of the whole-branch review: the next start
    // finds no modpin.build that vouches for the new modpin.bin, so it waits for an admin again (fail closed).
    [Test]
    public void OnSupplied_FailedBuildWrite_LogsIt_StillPins_AndTheNextStartWaits()
    {
        Directory.CreateDirectory(pin.BuildFilePath);

        pin.OnSupplied(Add("dylan", true, true), Packet());

        Assert.That(errors.Single(), Does.Match(@"^Mods: could not write modpin\.build: \w+\.$"));
        Assert.That(pin.Pinned, Is.True);
        Assert.That(File.Exists(pin.FilePath), Is.True);

        var next = NextStart();
        Assert.That(next.Pinned, Is.False);
        Assert.That(next.BuildChanged, Is.True);
        Assert.That(next.WaitsForAdmin, Is.True);
    }

    // The same when the write of modpin.build fails beside the older modpin.build of a re-pin: that file names the old
    // build and the hash of the old modpin.bin, so it vouches for nothing on disk.
    [Test]
    public void Repin_FailedBuildWrite_BesideTheOlderModpinBuild_TheNextStartWaits()
    {
        StartOnAnotherBuild();
        var dylan = Add("dylan", true, true);
        Supply(dylan, Packet(seed: 2));
        Directory.CreateDirectory(pin.BuildFilePath + ".tmp");

        pin.OnWorldRequest(dylan);

        Assert.That(errors, Has.Some.Match(@"^Mods: could not write modpin\.build: \w+\.$"));
        Assert.That(ModPin.Decode(File.ReadAllBytes(pin.FilePath)).Payload,
            Is.EqualTo(ModPin.PayloadOf(Packet(seed: 2))));
        var next = NextStart();
        Assert.That(next.Pinned, Is.False);
        Assert.That(next.BuildChanged, Is.True);
    }

    // I-2 of the Task 9 review: a modpin.build the server cannot read does not vouch for modpin.bin, so the start
    // counts it as another build's and waits for an admin.
    [Test]
    public void LoadAtStart_UnreadableBuildFile_LogsIt_AndCountsAsAnotherBuild()
    {
        var before = File.ReadAllBytes(WriteFile(Packet()));
        WriteBuildFor(MpVersion.Version);

        using (new FileStream(pin.BuildFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            pin.LoadAtStart();

        Assert.That(errors.Single(), Does.Match(@"^Mods: could not read modpin\.build: \w+" + Regex.Escape(PinsAgain) + "$"));
        Assert.That(pin.Pinned, Is.False);
        Assert.That(server.InitData, Is.Null);
        Assert.That(pin.BuildChanged, Is.True);
        Assert.That(File.ReadAllBytes(pin.FilePath), Is.EqualTo(before));
    }

    [Test]
    public void HostedServer_HasNoModPin()
    {
        var hosted = TestServers.Hosted("host");
        Assert.That(hosted.modPin, Is.Null);
    }
}

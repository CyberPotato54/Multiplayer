using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Task 14: the mods command, its listing as before and the status and pin subcommands.
[TestFixture]
public class ModsCommandTest
{
    private static readonly DateTime Pinned = new(2026, 11, 14, 19, 2, 11, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private ModPin pin = null!;
    private EventRecorder events = null!;
    private PrivateRecordingChatSource console = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        logs = [];
        ServerLog.info = l => { if (l.StartsWith("Mods:")) logs.Add(l); };
        ServerLog.error = _ => { };
        server = TestServers.Standalone(dir.Path);
        server.UtcNow = () => Pinned;
        SetPin(PinMode.On);
        pin = server.modPin = new ModPin(server, dir.Path);
        events = new EventRecorder(server);
        console = new PrivateRecordingChatSource();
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

    private void Run(IChatSource source, string line) => server.HandleChatCommand(source, line);

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    private static ClientInitDataPacket Packet(int seed = 1)
    {
        var packet = new ClientInitDataPacket
        {
            rwVersion = "1.6.4633",
            debugOnlySyncCmds = [1, 2],
            hostOnlySyncCmds = [3],
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = Enumerable.Range(0, 2)
                .Select(i => new KeyedDefInfo { name = $"Def{i}", count = 10 + i, hash = seed * 100 + i }).ToArray(),
            includeConfigs = false,
            rawMods = []
        };
        packet.Mods = [];
        return packet;
    }

    private static ClientInitDataPacket.ModData Mod(string name, string packageId) =>
        new() { name = name, packageIdNonUnique = packageId, files = [] };

    private void SetMods(params ClientInitDataPacket.ModData[] mods) =>
        server.SetInitData(new ServerInitData(
            ClientInitDataPacket.ModData.ListBinder.Serialize(mods.ToList()), false, "1.6.4633",
            [], [], default, []));

    [Test]
    public void Mods_AndModsTwoTwo_AnswerAsToday()
    {
        SetMods(Mod("Core", "ludeon.rimworld"), Mod("Royalty", "ludeon.rimworld.royalty"),
            Mod("Ideology", "ludeon.rimworld.ideology"), Mod("Biotech", "ludeon.rimworld.biotech"),
            Mod("Multiplayer", "rwmt.multiplayer"));

        var all = new RecordingChatSource();
        Run(all, "mods");
        Assert.That(all.Messages, Does.Contain("RimWorld: 1.6.4633"));
        Assert.That(all.Messages, Does.Contain("Mods (5):"));
        Assert.That(all.Messages, Does.Contain("- Core (ludeon.rimworld)"));
        Assert.That(all.Messages, Does.Contain("- Multiplayer (rwmt.multiplayer)"));

        var paged = new RecordingChatSource();
        Run(paged, "mods 2 2");
        Assert.That(paged.Messages, Does.Contain("Mods (5), page 2/3:"));
        Assert.That(paged.Messages, Does.Contain("- Ideology (ludeon.rimworld.ideology)"));
        Assert.That(paged.Messages, Does.Contain("- Biotech (ludeon.rimworld.biotech)"));
        Assert.That(paged.Messages, Does.Not.Contain("- Core (ludeon.rimworld)"));
    }

    [TestCase("mods x")]
    [TestCase("mods 0")]
    [TestCase("mods 1 2 3")]
    public void ModsWithAWord_RepliesUsage(string line)
    {
        SetMods(Mod("Core", "ludeon.rimworld"));
        var source = new RecordingChatSource();
        Run(source, line);
        Assert.That(source.Messages, Is.EqualTo(new[] { "Usage: mods [page] [amount]" }));
    }

    [Test]
    public void Status_InItsThreeForms()
    {
        Run(console, "mods status");
        Assert.That(console.Messages, Is.EqualTo(new[] { "Mod reference: none yet." }));

        var packet = Packet();
        var h8 = ModPin.HashOf(packet).Substring(0, 8);
        // An admin: with pin On only an admin or the armed account pins the reference (F-2 of the round 1 final
        // review).
        var anna = AccountTestPlayers.AddPlaying(server, "anna", true, true);
        server.SetInitData(ModPin.InitDataOf(packet));
        pin.OnSupplied(anna, packet);
        console.Messages.Clear();
        Run(console, "mods status");
        Assert.That(console.Messages, Is.EqualTo(new[]
            { $"Mod reference: pinned by anna on 2026-11-14 19:02 UTC. RimWorld 1.6.4633, 2 def types, hash {h8}." }));

        SetPin(PinMode.Off);
        File.Delete(pin.FilePath);
        var other = new ModPin(server, dir.Path);
        server.modPin = other;
        other.OnSupplied(anna, packet);
        console.Messages.Clear();
        Run(console, "mods status");
        Assert.That(console.Messages, Is.EqualTo(new[]
            { $"Mod reference: supplied by anna at this start, not pinned. RimWorld 1.6.4633, 2 def types, hash {h8}." }));
    }

    [Test]
    public void Status_ArmingLine_ForAnAdminAndTheConsole_NotForAPlayer()
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan", true, true);
        var anna = AccountTestPlayers.AddPlaying(server, "anna", true, false);
        pin.Arm("dylan", "console");
        for (var i = 0; i < 180; i++) pin.OnSecond();
        const string line = "Armed: the next verified login of dylan within 7 minutes replaces it.";

        Run(console, "mods status");
        Assert.That(console.Messages, Does.Contain(line));
        Run(dylan, "mods status");
        Assert.That(Chat(dylan), Does.Contain(line));
        Run(anna, "mods status");
        Assert.That(Chat(anna), Is.Not.Empty);
        Assert.That(Chat(anna), Has.None.StartsWith("Armed:"));
    }

    [Test]
    public void Pin_ByAnAdmin_Arms()
    {
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan", true, true);
        Run(dylan, "mods pin anna");

        Assert.That(Chat(dylan), Is.EqualTo(new[]
        {
            "Armed. The next verified login of anna within 10 minutes replaces the mod reference. " +
            "Players who are online then are disconnected."
        }));
        Assert.That(logs, Does.Contain(
            "Mods: armed by dylan. The next verified login of anna within 10 minutes replaces the mod reference."));
        Assert.That(events.Events.Select(e => e.Kind), Does.Contain("mods.armed"));
        Assert.That(pin.ArmedName, Is.EqualTo("anna"));
    }

    [Test]
    public void Pin_ByTheConsole_Arms()
    {
        Run(console, "mods pin anna");
        Assert.That(console.Failures, Is.Empty);
        Assert.That(pin.ArmedName, Is.EqualTo("anna"));
        Assert.That(logs, Does.Contain(
            "Mods: armed by console. The next verified login of anna within 10 minutes replaces the mod reference."));
    }

    [Test]
    public void Pin_ByAPlayer_IsRefused()
    {
        var anna = AccountTestPlayers.AddPlaying(server, "anna", true, false);
        Run(anna, "mods pin anna");
        Assert.That(Chat(anna), Is.EqualTo(new[] { "No permission" }));
        Assert.That(pin.ArmedName, Is.Null);
    }

    [Test]
    public void Pin_OnAHostedServer_IsRefused()
    {
        server = TestServers.Hosted("host");
        var source = new PrivateRecordingChatSource();
        Run(source, "mods pin anna");
        Run(source, "mods status");
        Assert.That(source.Messages, Is.EqualTo(new[]
            { "Only available on a standalone server.", "Only available on a standalone server." }));
        Assert.That(source.Failures.Count, Is.EqualTo(2));
    }

    [Test]
    public void Pin_WithThePinOff_IsRefused()
    {
        SetPin(PinMode.Off);
        Run(console, "mods pin anna");
        Assert.That(console.Messages, Is.EqualTo(new[]
            { "Pinning is off on this server. Set pin = \"On\" under [mods] in settings.toml." }));
        Assert.That(console.Failures.Count, Is.EqualTo(1));
        Assert.That(pin.ArmedName, Is.Null);
    }

    [TestCase("mods pin")]
    [TestCase("mods pin a")]
    [TestCase("mods pin bad-name")]
    [TestCase("mods pin anna bob")]
    [TestCase("mods pin abcdefghijklmnop")]
    public void Pin_WithoutAName_OrWithABadOne_IsUsage(string line)
    {
        Run(console, line);
        Assert.That(console.Messages, Is.EqualTo(new[] { "Usage: mods pin <player>" }));
        Assert.That(console.Failures.Count, Is.EqualTo(1));
        Assert.That(pin.ArmedName, Is.Null);
    }

    [Test]
    public void ModsPin_NameInOtherCase_ArmsTheAccountKey()
    {
        Run(console, "mods pin Dylan");
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan", true, true);
        pin.IsVerified = _ => true;
        server.SetInitData(ModPin.InitDataOf(Packet()));

        Assert.That(pin.Decide(dylan), Is.EqualTo(JoinDecision.Replace));
    }

    // M-3 of the Task 9 review: after a build change the status says why there is no reference.
    [Test]
    public void Status_AfterABuildChange_SaysTheServerWaitsForAnAdmin()
    {
        File.WriteAllBytes(pin.FilePath, ModPin.Encode(ModPin.PayloadOf(Packet()), "dylan", Pinned));
        File.WriteAllText(pin.BuildFilePath, "0.11.5+0000000\n");
        pin.LoadAtStart();

        Run(console, "mods status");

        Assert.That(console.Messages, Is.EqualTo(new[]
        {
            "Mod reference: none yet.",
            "The server waits for an admin's first join after a build change."
        }));
    }

    [Test]
    public void SubcommandWord_InAnyCase()
    {
        Run(console, "mods STATUS");
        Assert.That(console.Messages, Is.EqualTo(new[] { "Mod reference: none yet." }));
    }

    [Test]
    public void Export_ByAnAdmin_WritesModlistJsonInTheDataFolder()
    {
        server.SetInitData(new ServerInitData(
            ClientInitDataPacket.ModData.ListBinder.Serialize([
                Mod("Core", "ludeon.rimworld"),
                new ClientInitDataPacket.ModData
                {
                    name = "Harmony", packageIdNonUnique = "brrainz.harmony", publishedFileId = 2009463077,
                    source = ClientInitDataPacket.ModSource.SteamWorkshop, files = []
                }
            ]), false, "1.6.4633", [], [], default, []) { ModsHash = "0123456789abcdef" });
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan", true, true);
        Run(dylan, "mods export");

        Assert.That(Chat(dylan), Is.EqualTo(new[] { "Wrote modlist.json with 2 mods to the data folder." }));
        var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.Path, "modlist.json"))).RootElement;
        Assert.That(json.GetProperty("listHash").GetString(), Is.EqualTo("0123456789abcdef"));
        Assert.That(json.GetProperty("mods")[1].GetProperty("workshopId").GetString(), Is.EqualTo("2009463077"));
        Assert.That(json.GetProperty("pinnedUtc").ValueKind, Is.EqualTo(System.Text.Json.JsonValueKind.Null));
    }

    [Test]
    public void Export_ByTheConsole_Works_AndByAPlayer_IsRefused()
    {
        SetMods(Mod("Core", "ludeon.rimworld"));
        var anna = AccountTestPlayers.AddPlaying(server, "anna", true, false);
        Run(anna, "mods export");
        Assert.That(Chat(anna), Is.EqualTo(new[] { "No permission" }));
        Assert.That(File.Exists(Path.Combine(dir.Path, "modlist.json")), Is.False);

        Run(console, "mods export");
        Assert.That(console.Failures, Is.Empty);
        Assert.That(console.Messages, Is.EqualTo(new[] { "Wrote modlist.json with 1 mods to the data folder." }));
        Assert.That(File.Exists(Path.Combine(dir.Path, "modlist.json")), Is.True);
    }

    [Test]
    public void Export_WithoutAReference_OrOnAHostedServer_IsRefused()
    {
        Run(console, "mods export");
        Assert.That(console.Messages, Is.EqualTo(new[] { "Mod data is not available yet." }));
        Assert.That(console.Failures.Count, Is.EqualTo(1));
        Assert.That(File.Exists(Path.Combine(dir.Path, "modlist.json")), Is.False);

        server = TestServers.Hosted("host");
        var source = new PrivateRecordingChatSource();
        Run(source, "mods export");
        Assert.That(source.Messages, Is.EqualTo(new[] { "Only available on a standalone server." }));
    }
}

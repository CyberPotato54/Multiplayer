using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Task 6: players in the game and the webhook learn of a new verified planned list.
[TestFixture]
public class PlannedNoticeTest
{
    private const string Line = "The owner planned a new mod list: 4 new mods, 1 removed. Your game offers the new " +
                                "mods at your next join.";

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private PlannedModList list = null!;
    private ServerPlayer dylan = null!;
    private ServerPlayer anna = null!;
    private List<ServerEvent> events = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        server = TestServers.Standalone(dir.Path);
        server.modPin = new ModPin(server, dir.Path);
        list = new PlannedModList(server, dir.Path);
        dylan = AccountTestPlayers.AddPlaying(server, "dylan", true, true);
        anna = AccountTestPlayers.AddPlaying(server, "anna");
        list.IsVerifiedAdmin = p => p.Username == "dylan";
        events = [];
        server.events.Raised += events.Add;
    }

    [TearDown]
    public void TearDown()
    {
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void WritePlanned(params string[] ids) =>
        File.WriteAllText(list.FilePath, "<ModsConfigData><activeMods>" +
                                         string.Concat(ids.Select(i => $"<li>{i}</li>")) +
                                         "</activeMods></ModsConfigData>");

    private void WriteIds(params string[] lines) =>
        File.WriteAllText(list.IdsFilePath,
            string.Join("\n", new[] { "# modlist-planned.ids 1" }.Concat(lines)) + "\n");

    private static ClientInitDataPacket.ModData Mod(string packageId) =>
        new() { name = packageId, packageIdNonUnique = packageId, publishedFileId = 0, files = [] };

    private static ClientInitDataPacket InitFor(params string[] ids) => new()
    {
        rwVersion = GameLine.Name + ".4633",
        debugOnlySyncCmds = [1, 2],
        hostOnlySyncCmds = [3],
        modCtorRoundMode = RoundModeEnum.ToNearest,
        staticCtorRoundMode = RoundModeEnum.ToNearest,
        defInfos = [new KeyedDefInfo { name = "Def0", count = 10, hash = 100 }],
        includeConfigs = false,
        rawMods = [],
        Mods = ids.Select(Mod).ToList()
    };

    // The mods in use, held by the server without a pin.
    private void InUse(params string[] ids) => server.SetInitData(ModPin.InitDataOf(InitFor(ids)));

    // The pin holds these mods.
    private void Pin(params string[] ids)
    {
        HistoryTestSettings.Change(server, s => s with { Mods = s.Mods with { Pin = PinMode.On } });
        var packet = InitFor(ids);
        server.SetInitData(ModPin.InitDataOf(packet));
        server.modPin!.OnSupplied(dylan, packet);
        Assert.That(server.modPin.Pinned, Is.True);
    }

    private static ReportedModCopy Copy(string packageId, ulong workshopId) =>
        new() { packageId = packageId, name = "", workshopId = workshopId, active = true };

    private static string[] Chats(ServerPlayer p) =>
        AccountTestPlayers.Conn(p).ChatMessages.Select(m => m ?? "").ToArray();

    // A start with one verified list, then a file with a new one that adds 4 mods and drops 1.
    private void StartThenPlan()
    {
        InUse("ludeon.rimworld", "old.one", "keep.me");
        WritePlanned("ludeon.rimworld", "keep.me");
        list.Load();
        WriteIds("a.one\t1\tv\tA", "a.two\t2\tv\tB", "a.three\t3\tv\tC", "a.four\t4\tv\tD");
        WritePlanned("ludeon.rimworld", "keep.me", "a.one", "a.two", "a.three", "a.four");
    }

    [Test]
    public void TheListAtStart_IsTheBaseline()
    {
        InUse("ludeon.rimworld");
        WriteIds("a.one\t1\tv\tA");
        WritePlanned("ludeon.rimworld", "a.one");

        list.Load();

        Assert.That(Chats(anna), Is.Empty);
        Assert.That(events, Is.Empty);
    }

    [Test]
    public void ANewVerifiedList_OnReload_SendsOneLineAndRaisesModsPlanned()
    {
        StartThenPlan();

        list.Load();

        Assert.That(Chats(anna), Is.EqualTo(new[] { Line }));
        Assert.That(Chats(dylan), Is.EqualTo(new[] { Line }));
        var e = events.Single();
        Assert.That(e.Kind, Is.EqualTo("mods.planned"));
        Assert.That(e.Text, Is.EqualTo("Mods: the owner planned a new mod list (4 new mods, 1 removed)."));
        Assert.That(e.Data, Is.EqualTo(new Dictionary<string, string>
            { ["added"] = "4", ["removed"] = "1", ["mods"] = "6" }));
    }

    [Test]
    public void TheSameList_ReloadedAgain_SaysNothing()
    {
        StartThenPlan();
        list.Load();
        list.Load();
        list.Load();

        Assert.That(Chats(anna), Has.Length.EqualTo(1));
        Assert.That(events, Has.Count.EqualTo(1));
    }

    [Test]
    public void AnUnverifiedList_SaysNothing_UntilAnAdminsJoinVerifiesIt()
    {
        InUse("ludeon.rimworld");
        WritePlanned("ludeon.rimworld");
        list.Load();
        WritePlanned("ludeon.rimworld", "a.one");
        list.Load();
        Assert.That(Chats(anna), Is.Empty);

        list.OnReply(anna, true, [Copy("a.one", 7)]);
        Assert.That(Chats(anna), Is.Empty);

        list.OnReply(dylan, true, [Copy("a.one", 7)]);

        Assert.That(Chats(anna), Is.EqualTo(new[]
        {
            "The owner planned a new mod list: 1 new mod. Your game offers the new mods at your next join."
        }));
        Assert.That(events.Single().Data["added"], Is.EqualTo("1"));
    }

    [Test]
    public void AListUnverifiedAtStart_VerifiedLater_WithoutAFileChange_SaysNothing()
    {
        InUse("ludeon.rimworld");
        WritePlanned("ludeon.rimworld", "a.one");
        list.Load();

        list.OnReply(dylan, true, [Copy("a.one", 7)]);

        Assert.That(Chats(anna), Is.Empty);
        Assert.That(events, Is.Empty);
    }

    [Test]
    public void AListThatMatchesThePin_SaysNothing()
    {
        InUse("ludeon.rimworld");
        WritePlanned("ludeon.rimworld");
        list.Load();
        WriteIds("a.one\t1\tv\tA");
        WritePlanned("ludeon.rimworld", "a.one");
        Pin("ludeon.rimworld", "a.one");

        list.Load();

        Assert.That(list.MatchesPin, Is.True);
        Assert.That(Chats(anna), Is.Empty);
        Assert.That(events.Where(e => e.Kind == "mods.planned"), Is.Empty);
    }

    [Test]
    public void ASupersededList_SaysNothing()
    {
        InUse("ludeon.rimworld");
        WritePlanned("ludeon.rimworld");
        list.Load();
        WritePlanned("ludeon.rimworld", "a.one");
        list.Load();
        Pin("ludeon.rimworld", "other.mod");
        list.OnPinned([Mod("ludeon.rimworld"), Mod("a.one")]);
        Assert.That(list.Superseded, Is.True);

        list.OnReply(dylan, true, [Copy("a.one", 7)]);

        Assert.That(Chats(anna), Is.Empty);
        Assert.That(events.Where(e => e.Kind == "mods.planned"), Is.Empty);
    }

    [Test]
    public void NoFileAtStart_ThenAVerifiedList_Announces()
    {
        InUse("ludeon.rimworld");
        list.Load();
        WriteIds("a.one\t1\tv\tA");
        WritePlanned("ludeon.rimworld", "a.one");

        list.Load();

        Assert.That(Chats(anna), Has.Length.EqualTo(1));
        Assert.That(events.Single().Kind, Is.EqualTo("mods.planned"));
    }

    [Test]
    public void ARefusedFileAtStart_ThenAFixedList_Announces()
    {
        InUse("ludeon.rimworld");
        File.WriteAllText(list.FilePath, "<!DOCTYPE x []><ModsConfigData><activeMods><li>a.b</li></activeMods></ModsConfigData>");
        list.Load();
        Assert.That(list.Refusal, Is.Not.Null);
        WriteIds("a.one\t1\tv\tA");
        WritePlanned("ludeon.rimworld", "a.one");

        list.Load();

        Assert.That(Chats(anna), Has.Length.EqualTo(1));
        Assert.That(events.Single().Kind, Is.EqualTo("mods.planned"));
    }

    [Test]
    public void AReorderedList_Announces_ANewModOrder()
    {
        InUse("a.one", "a.two");
        WritePlanned("a.one", "a.two");
        list.Load();
        WriteIds("a.one\t1\tv\tA", "a.two\t2\tv\tB");
        WritePlanned("a.two", "a.one");

        list.Load();

        Assert.That(Chats(anna), Is.EqualTo(new[] { "The owner planned a new mod order." }));
        Assert.That(events.Single().Text, Is.EqualTo("Mods: the owner planned a new mod order."));
    }

    [Test]
    public void InBootstrapMode_SaysNothing()
    {
        StartThenPlan();
        server.BootstrapMode = true;

        list.Load();

        Assert.That(Chats(anna), Is.Empty);
        Assert.That(events, Is.Empty);
    }

    [TestCase(1, 0, "The owner planned a new mod list: 1 new mod. Your game offers the new mods at your next join.")]
    [TestCase(0, 2, "The owner planned a new mod list: 2 removed.")]
    [TestCase(0, 0, "The owner planned a new mod order.")]
    [TestCase(4, 1, Line)]
    public void ChatLine_Wording(int added, int removed, string expected)
    {
        var line = new PlannedNotice(added, removed, 5).ChatLine;
        Assert.That(line, Is.EqualTo(expected));
        Assert.That(line, Does.Not.Contain("—"));
    }
}

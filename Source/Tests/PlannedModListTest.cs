using System.Text;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Plan M task 3: the server's planned list, its Workshop ids file, the packet a joiner gets and the status lines.
[TestFixture]
public class PlannedModListTest
{
    private const string RimPyShape = """
<?xml version="1.0" encoding="utf-8"?>
<ModsConfigData>
    <version>1.6.4871 rev590</version>
    <activeMods>
        <li>ludeon.rimworld</li>
        <li>example.alpha</li>
        <li>example.beta</li>
        <li>rwmt.multiplayer</li>
    </activeMods>
</ModsConfigData>
""";

    private static readonly string[] RimPyIds =
        { "ludeon.rimworld", "example.alpha", "example.beta", ForkIds.PackageId };

    private const string IdsHeader = "# modlist-planned.ids 1";

    private static readonly DateTime Pinned = new(2026, 11, 14, 19, 2, 11, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private PlannedModList list = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        logs = [];
        ServerLog.info = l => { if (l.StartsWith("Mods:")) logs.Add(l); };
        ServerLog.error = l => { if (l.StartsWith("Mods:")) logs.Add(l); };
        server = TestServers.Standalone(dir.Path);
        server.UtcNow = () => Pinned;
        server.modPin = new ModPin(server, dir.Path);
        list = new PlannedModList(server, dir.Path);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void WritePlannedXml(string xml) => File.WriteAllText(list.FilePath, xml);

    private void WritePlanned(params string[] ids) =>
        WritePlannedXml("<ModsConfigData><activeMods>" + string.Concat(ids.Select(i => $"<li>{i}</li>")) +
                     "</activeMods></ModsConfigData>");

    private void WriteIds(params string[] lines) =>
        File.WriteAllText(list.IdsFilePath, string.Join("\n", new[] { IdsHeader }.Concat(lines)) + "\n");

    private void LoadRimPy()
    {
        WritePlannedXml(RimPyShape);
        list.Load();
    }

    private PlannedEntry Entry(string packageId) => list.Entries.Single(e => e.PackageId == packageId);

    private static ClientInitDataPacket.ModData Mod(string name, string packageId, ulong workshopId = 0) =>
        new() { name = name, packageIdNonUnique = packageId, publishedFileId = workshopId, files = [] };

    // Pins a mod list as ModsCommandTest does: pin On, an admin supplies it.
    private void Pin(params ClientInitDataPacket.ModData[] mods)
    {
        HistoryTestSettings.Change(server, s => s with { Mods = s.Mods with { Pin = PinMode.On } });
        var packet = new ClientInitDataPacket
        {
            rwVersion = "1.6.4633",
            debugOnlySyncCmds = [1, 2],
            hostOnlySyncCmds = [3],
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = [new KeyedDefInfo { name = "Def0", count = 10, hash = 100 }],
            includeConfigs = false,
            rawMods = []
        };
        packet.Mods = mods.ToList();
        var anna = AccountTestPlayers.AddPlaying(server, "anna", true, true);
        server.SetInitData(ModPin.InitDataOf(packet));
        server.modPin!.OnSupplied(anna, packet);
        Assert.That(server.modPin.Pinned, Is.True);
    }

    private static ServerPlannedModListPacket RoundTrip(ServerPlannedModListPacket packet) =>
        BinderOf.Identity<ServerPlannedModListPacket>().Deserialize(packet.Serialize().data);

    [Test]
    public void Load_ReadsTheFile_AndLogsItsSize()
    {
        LoadRimPy();

        Assert.That(list.Present, Is.True);
        Assert.That(list.Refusal, Is.Null);
        Assert.That(list.Entries.Select(e => e.PackageId), Is.EqualTo(RimPyIds));
        Assert.That(list.Entries.All(e => e.WorkshopId == 0 && !e.Verified && e.Name == null), Is.True);
        Assert.That(logs, Is.EqualTo(new[]
        {
            "Mods: the planned list names rwmt.multiplayer. This server's Multiplayer mod is LordRevan.Multiplayer, " +
            "so the list uses that.",
            "Mods: read modlist-planned.xml: 4 mods, 0 with a Workshop id."
        }));
    }

    [Test]
    public void Load_ARefusedFile_EmptiesTheList_AndKeepsTheIdsFile()
    {
        LoadRimPy();
        WriteIds("example.zeta\t77\tv\tZeta");
        var idsBefore = File.ReadAllBytes(list.IdsFilePath);
        logs.Clear();

        WritePlannedXml("<!DOCTYPE x []><ModsConfigData><activeMods><li>a.b</li></activeMods></ModsConfigData>");
        list.Load();

        Assert.That(logs, Is.EqualTo(new[]
        {
            "Mods: refused modlist-planned.xml: it holds a DTD, which the server does not read. The planned list is empty."
        }));
        Assert.That(list.Present, Is.False);
        Assert.That(list.Entries, Is.Empty);
        Assert.That(list.Refusal, Is.EqualTo("it holds a DTD, which the server does not read"));
        Assert.That(File.ReadAllBytes(list.IdsFilePath), Is.EqualTo(idsBefore));
    }

    [Test]
    public void Load_AnEntryThatHoldsElements_IsRefused_WithALine()
    {
        WritePlannedXml("<ModsConfigData><activeMods><li><a><b>c.d</b></a></li></activeMods></ModsConfigData>");
        list.Load();

        Assert.That(list.Present, Is.False);
        Assert.That(logs, Is.EqualTo(new[]
            { "Mods: refused modlist-planned.xml: entry 1 holds XML elements. The planned list is empty." }));
    }

    [Test]
    public void Load_AFileOverTheCap_IsRefusedUnread()
    {
        File.WriteAllBytes(list.FilePath, new byte[PlannedModListFile.MaxBytes + 1]);
        list.Load();

        Assert.That(list.Refusal, Is.EqualTo("it is over 1 MiB"));
        Assert.That(list.Present, Is.False);
        Assert.That(logs, Is.EqualTo(new[]
            { "Mods: refused modlist-planned.xml: it is over 1 MiB. The planned list is empty." }));
    }

    [Test]
    public void Load_AFileThatIsGone_EmptiesTheList_WithOneLine()
    {
        list.Load();
        Assert.That(logs, Is.Empty);
        Assert.That(list.Present, Is.False);

        LoadRimPy();
        logs.Clear();
        File.Delete(list.FilePath);
        list.Load();
        Assert.That(logs, Is.EqualTo(new[] { "Mods: modlist-planned.xml is gone. The planned list is empty." }));
        Assert.That(list.Present, Is.False);
        Assert.That(list.Entries, Is.Empty);

        logs.Clear();
        list.Load();
        Assert.That(logs, Is.Empty);
    }

    [Test]
    public void Load_AfterARefusal_AFileThatIsGone_ClearsTheRefusal_WithoutALine()
    {
        WritePlannedXml("<Other/>");
        list.Load();
        Assert.That(list.Refusal, Is.Not.Null);
        logs.Clear();

        File.Delete(list.FilePath);
        list.Load();
        Assert.That(list.Refusal, Is.Null);
        Assert.That(logs, Is.Empty);
    }

    [Test]
    public void IdsFile_RoundTrips_AcrossARestart()
    {
        LoadRimPy();
        list.SetId("example.alpha", 1000001, true, "Alpha");
        list.SetId("example.beta", 1000002, false, "Be\tta\nX");

        Assert.That(File.ReadAllText(list.IdsFilePath).Split('\n')[0], Is.EqualTo(IdsHeader));
        Assert.That(File.ReadAllText(list.IdsFilePath), Does.Contain("example.alpha\t1000001\tv\tAlpha\n"));

        var again = new PlannedModList(server, dir.Path);
        again.Load();
        Assert.That(again.Entries[1], Is.EqualTo(new PlannedEntry("example.alpha", "Alpha", 1000001, true)));
        Assert.That(again.Entries[2].WorkshopId, Is.EqualTo(1000002UL));
        Assert.That(again.Entries[2].Verified, Is.False);

        // A tab or a line break in a name becomes a space, in memory, in the file and in the packet.
        Assert.That(list.Entries[2].Name, Is.EqualTo("Be ta X"));
        Assert.That(File.ReadAllText(list.IdsFilePath), Does.Contain("example.beta\t1000002\tu\tBe ta X\n"));
        Assert.That(again.Entries[2].Name, Is.EqualTo("Be ta X"));
        var packet = again.PacketFor(AccountTestPlayers.AddJoining(server, "bob"))!.Value;
        Assert.That(packet.mods[2].name, Is.EqualTo("Be ta X"));
    }

    [Test]
    public void Load_AFileThatCannotBeRead_IsRefused_WithTheErrorType()
    {
        LoadRimPy();
        logs.Clear();

        using (Unreadable.Make(list.FilePath, "locked"))
            list.Load();

        Assert.That(list.Present, Is.False);
        Assert.That(list.Refusal, Is.EqualTo("it could not be read (IOException)"));
        Assert.That(logs, Is.EqualTo(new[]
            { "Mods: could not read modlist-planned.xml: IOException. The planned list is empty." }));
        Assert.That(list.StatusLines(), Is.EqualTo(new[]
            { "Planned list: modlist-planned.xml was refused: it could not be read (IOException)." }));

        list.Load();
        Assert.That(list.Refusal, Is.Null);
        Assert.That(list.Present, Is.True);
    }

    [Test]
    public void Load_AChangedFile_KeepsIdsOfStayingIds()
    {
        LoadRimPy();
        list.SetId("example.alpha", 1001, true, null);
        list.SetId("example.beta", 1002, true, null);

        WritePlanned("ludeon.rimworld", "example.alpha", "example.gamma");
        list.Load();

        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(1001UL));
        Assert.That(Entry("example.gamma").WorkshopId, Is.EqualTo(0UL));
        Assert.That(File.ReadAllText(list.IdsFilePath), Does.Not.Contain("example.beta"));
        Assert.That(File.ReadAllText(list.IdsFilePath), Does.Contain("example.alpha\t1001\tv\t"));

        // beta's id is gone from memory too.
        WritePlanned("example.beta");
        list.Load();
        Assert.That(Entry("example.beta").WorkshopId, Is.EqualTo(0UL));
    }

    [Test]
    public void IdsFile_BadLinesAndOversize_AreSkipped()
    {
        WriteIds("junk", "a.b\tnotanumber\tv\tX", "a.b\t5\tq\tX", "example.alpha\t7\tv\tA", "");
        LoadRimPy();

        Assert.That(logs, Does.Contain("Mods: modlist-planned.ids has 3 lines the server cannot read. They are skipped."));
        Assert.That(Entry("example.alpha"), Is.EqualTo(new PlannedEntry("example.alpha", "A", 7, true)));

        logs.Clear();
        File.WriteAllBytes(list.IdsFilePath, new byte[PlannedModListFile.MaxBytes + 1]);
        list.Load();
        Assert.That(logs, Does.Contain("Mods: modlist-planned.ids is over 1 MiB and is ignored."));
        Assert.That(list.Present, Is.True);
        // A reload keeps the ids read before; a server started with this file has none.
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(7UL));
        var restarted = new PlannedModList(server, dir.Path);
        restarted.Load();
        Assert.That(restarted.Entries.Single(e => e.PackageId == "example.alpha").WorkshopId, Is.EqualTo(0UL));
    }

    [Test]
    public void IdsFile_OneBadLine_IsCountedInTheSingular()
    {
        WriteIds("junk", "example.alpha\t7\tv\tA");
        LoadRimPy();

        Assert.That(logs, Does.Contain("Mods: modlist-planned.ids has 1 line the server cannot read. It is skipped."));
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(7UL));
    }

    [Test]
    public void IdsFile_HandEdited_WithAByteOrderMarkAndWindowsLineEnds_IsRead()
    {
        File.WriteAllText(list.IdsFilePath, "example.alpha\t7\tu\tA\r\nexample.beta\t8\tv\r\n",
            new UTF8Encoding(true));
        LoadRimPy();

        Assert.That(logs, Has.None.Contains("cannot read"));
        Assert.That(Entry("example.alpha"), Is.EqualTo(new PlannedEntry("example.alpha", "A", 7, false)));
        Assert.That(Entry("example.beta"), Is.EqualTo(new PlannedEntry("example.beta", null, 8, true)));
    }

    // A header of another version comes from a newer server. This server neither reads its lines nor writes over
    // them, as for a file it cannot read, so going back to an older build keeps the newer file.
    [Test]
    public void IdsFile_OfAnotherVersion_IsNotRead_AndNotWritten()
    {
        const string newer = "# modlist-planned.ids 2\nexample.alpha\t7\tv\tA\textra\n";
        File.WriteAllText(list.IdsFilePath, newer);
        LoadRimPy();

        Assert.That(logs, Does.Contain("Mods: modlist-planned.ids is version 2, which this server does not read. " +
                                       "The server keeps the Workshop ids it read before."));
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(0UL));

        list.SetId("example.beta", 1002, true, null);
        Assert.That(File.ReadAllText(list.IdsFilePath), Is.EqualTo(newer));
        Assert.That(Entry("example.beta").WorkshopId, Is.EqualTo(1002UL));
    }

    // The header this server writes, and a hand-edited file without one, are read.
    [TestCase("# modlist-planned.ids 1\n")]
    [TestCase("")]
    public void IdsFile_OfThisVersionOrWithoutAHeader_IsRead(string header)
    {
        File.WriteAllText(list.IdsFilePath, header + "# a comment\nexample.alpha\t7\tv\tA\n");
        LoadRimPy();

        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(7UL));
        Assert.That(logs, Has.None.Contains("version"));
    }

    [Test]
    public void IdsFile_ThatCannotBeWritten_LogsALine_AndTheServerGoesOn()
    {
        LoadRimPy();
        Directory.CreateDirectory(list.IdsFilePath);

        Assert.DoesNotThrow(() => list.SetId("example.alpha", 1001, true, null));
        Assert.That(logs.Last(), Does.StartWith("Mods: could not write modlist-planned.ids: "));
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(1001UL));

        Assert.DoesNotThrow(() => list.Load());
        Assert.That(list.Present, Is.True);
    }

    [Test]
    public void LudeonEntries_NeverCarryAnId()
    {
        LoadRimPy();
        list.SetId("ludeon.rimworld", 5, true, null);
        Assert.That(list.Entries[0].WorkshopId, Is.EqualTo(0UL));
        Assert.That(list.Entries[0].Verified, Is.False);

        WriteIds("ludeon.rimworld\t5\tv\tCore");
        list.Load();
        Assert.That(list.Entries[0].WorkshopId, Is.EqualTo(0UL));

        Pin(Mod("Core", "ludeon.rimworld", 6));
        Assert.That(list.Entries[0].WorkshopId, Is.EqualTo(0UL));
    }

    [Test]
    public void PinId_Wins_WhateverTheCase()
    {
        Pin(Mod("Core", "ludeon.rimworld"), Mod("Alpha", "Example.Alpha", 2222));
        LoadRimPy();
        list.SetId("example.alpha", 1111, false, null);

        Assert.That(Entry("example.alpha"), Is.EqualTo(new PlannedEntry("example.alpha", "Alpha", 2222, true)));

        // A server with no pin loaded (a new ModPin): the reference stays in memory, but nothing is pinned.
        server.modPin = new ModPin(server, dir.Path);
        Assert.That(server.modPin.Pinned, Is.False);
        Assert.That(Entry("example.alpha"), Is.EqualTo(new PlannedEntry("example.alpha", null, 1111, false)));
    }

    [Test]
    public void Names_ComeFromTheFile_ThenTheIdsFile_ThenThePin()
    {
        Pin(Mod("Pinned alpha", "example.alpha", 2222), Mod("Pinned beta", "example.beta", 3333),
            Mod("Pinned gamma", "example.gamma", 4444));
        WritePlannedXml("""
<savedModList><modList>
<ids><li>example.alpha</li><li>example.beta</li><li>example.gamma</li></ids>
<names><li>File alpha</li><li></li><li></li></names>
</modList></savedModList>
""");
        list.Load();
        list.SetId("example.alpha", 1, true, "Recorded alpha");
        list.SetId("example.beta", 2, true, "Recorded beta");

        Assert.That(list.Entries.Select(e => e.Name), Is.EqualTo(new[] { "File alpha", "Recorded beta", "Pinned gamma" }));
    }

    [Test]
    public void PacketFor_AFriend_OnlyWhenSomeIdIsKnown()
    {
        var anna = AccountTestPlayers.AddJoining(server, "anna");
        Assert.That(list.PacketFor(anna), Is.Null);

        LoadRimPy();
        Assert.That(list.AsksIds(anna), Is.False);
        Assert.That(list.PacketFor(anna), Is.Null);

        list.SetId("example.beta", 1002, true, "Beta");
        var packet = list.PacketFor(anna)!.Value;
        Assert.That(packet.askIds, Is.False);
        Assert.That(packet.verified, Is.True);
        Assert.That(packet.mods.Select(m => m.packageId), Is.EqualTo(RimPyIds));
        Assert.That(packet.mods.Select(m => m.name), Is.EqualTo(new[] { "", "", "Beta", "" }));
        Assert.That(packet.mods.Select(m => m.workshopId), Is.EqualTo(new ulong[] { 0, 0, 1002, 0 }));
        Assert.That(RoundTrip(packet).mods.Select(m => m.packageId), Is.EqualTo(RimPyIds));
    }

    [Test]
    public void PacketFor_AnAdmin_AlwaysAsks()
    {
        var dylan = AccountTestPlayers.AddJoining(server, "dylan");
        list.IsVerifiedAdmin = _ => true;
        Assert.That(list.PacketFor(dylan), Is.Null, "no planned list");

        LoadRimPy();
        var packet = list.PacketFor(dylan)!.Value;
        Assert.That(packet.askIds, Is.True);
        Assert.That(packet.verified, Is.False);
        Assert.That(packet.mods, Has.Length.EqualTo(4));
    }

    [Test]
    public void PacketFor_InBootstrapWithAccountsOff_AsksEveryone()
    {
        var anna = AccountTestPlayers.AddJoining(server, "anna");
        server.BootstrapMode = true;
        Assert.That(server.accounts, Is.Null);
        LoadRimPy();

        Assert.That(list.AsksIds(anna), Is.True);
        Assert.That(list.PacketFor(anna)!.Value.askIds, Is.True);

        server.BootstrapMode = false;
        Assert.That(list.AsksIds(anna), Is.False);
    }

    [Test]
    public void Verified_OnlyWhenEveryKnownIdIsVerified()
    {
        var dylan = AccountTestPlayers.AddJoining(server, "dylan");
        list.IsVerifiedAdmin = _ => true;
        LoadRimPy();
        Assert.That(list.PacketFor(dylan)!.Value.verified, Is.False, "no id");

        list.SetId("example.alpha", 1001, true, null);
        list.SetId("example.beta", 1002, false, null);
        Assert.That(list.PacketFor(dylan)!.Value.verified, Is.False, "one unverified id");

        list.SetId("example.beta", 1002, true, null);
        Assert.That(list.PacketFor(dylan)!.Value.verified, Is.True, "both verified");
    }

    [Test]
    public void PacketFor_CutsALongPinnedName()
    {
        var longName = new string('é', 200);   // 400 bytes in UTF-8
        Pin(Mod(longName, "example.alpha", 2222));
        LoadRimPy();
        WriteIds("example.beta\t1002\tv\t" + new string('ü', 300));
        list.Load();

        var packet = list.PacketFor(AccountTestPlayers.AddJoining(server, "bob"))!.Value;
        var back = RoundTrip(packet);   // a name over 256 bytes would fail here
        Assert.That(back.mods.Select(m => m.workshopId), Is.EqualTo(new ulong[] { 0, 2222, 1002, 0 }));
        Assert.That(Encoding.UTF8.GetByteCount(back.mods[1].name), Is.InRange(1, PlannedModListFile.MaxNameBytes));
        Assert.That(Encoding.UTF8.GetByteCount(back.mods[2].name), Is.InRange(1, PlannedModListFile.MaxNameBytes));
    }

    [Test]
    public void MatchesPin_OnlyWithThePinnedIdsInOrder_CaseIgnored()
    {
        LoadRimPy();
        Assert.That(list.MatchesPin, Is.False, "nothing pinned");

        Pin(Mod("Core", "Ludeon.RimWorld"), Mod("Alpha", "example.alpha"), Mod("Beta", "Example.Beta"),
            Mod("Multiplayer", "lordrevan.multiplayer"));
        Assert.That(list.MatchesPin, Is.True);

        WritePlanned("ludeon.rimworld", "example.beta", "example.alpha", "LordRevan.Multiplayer");
        list.Load();
        Assert.That(list.MatchesPin, Is.False, "another order");
    }

    [Test]
    public void StatusLines()
    {
        Assert.That(list.StatusLines(), Is.Empty);

        LoadRimPy();
        list.SetId("example.alpha", 1001, true, null);
        Assert.That(list.StatusLines(), Is.EqualTo(new[]
        {
            "Planned list: 4 mods, 1 with a Workshop id. It is the next list.",
            "Planned list: no Workshop id yet for example.beta. An admin's game fills them in when it connects with " +
            "these mods installed."
        }));

        list.SetId("example.beta", 1002, true, null);
        Assert.That(list.StatusLines(), Is.EqualTo(new[]
            { "Planned list: 4 mods, 2 with a Workshop id. It is the next list." }));

        Pin(Mod("Core", "ludeon.rimworld"), Mod("Alpha", "example.alpha"), Mod("Beta", "example.beta"),
            Mod("Multiplayer", ForkIds.PackageId));
        Assert.That(list.StatusLines(), Is.EqualTo(new[]
            { "Planned list: 4 mods, 2 with a Workshop id. It matches the pinned list." }));

        File.WriteAllBytes(list.FilePath, new byte[PlannedModListFile.MaxBytes + 1]);
        list.Load();
        Assert.That(list.StatusLines(), Is.EqualTo(new[]
            { "Planned list: modlist-planned.xml was refused: it is over 1 MiB." }));
    }

    [Test]
    public void StatusLines_CountTheIdsThatDidNotComeFromAnAdmin()
    {
        LoadRimPy();
        list.SetId("example.alpha", 1001, true, null);
        list.SetId("example.beta", 1002, false, null);
        Assert.That(list.StatusLines(), Is.EqualTo(new[]
        {
            "Planned list: 4 mods, 2 with a Workshop id. It is the next list.",
            "Planned list: 1 of its Workshop ids did not come from an admin, so friends cannot download the list yet. " +
            "An admin's join replaces them."
        }));

        // An id that the pin holds counts as verified.
        Pin(Mod("Core", "ludeon.rimworld"), Mod("Alpha", "example.alpha"), Mod("Beta", "example.beta", 1002),
            Mod("Multiplayer", ForkIds.PackageId));
        Assert.That(list.StatusLines(), Is.EqualTo(new[]
            { "Planned list: 4 mods, 2 with a Workshop id. It matches the pinned list." }));
    }

    [Test]
    public void StatusLines_NameTenMissingIds_AndCountTheRest()
    {
        var ids = Enumerable.Range(1, 13).Select(i => $"example.m{i:00}").ToArray();
        WritePlanned(new[] { "ludeon.rimworld", "ludeon.rimworld.biotech" }.Concat(ids).ToArray());
        list.Load();

        Assert.That(list.StatusLines(), Is.EqualTo(new[]
        {
            "Planned list: 15 mods, 0 with a Workshop id. It is the next list.",
            "Planned list: no Workshop id yet for " + string.Join(", ", ids.Take(10)) + " and 3 more. An admin's " +
            "game fills them in when it connects with these mods installed."
        }));
    }

    [Test]
    public void Clear_RemovesBothFiles()
    {
        LoadRimPy();
        list.SetId("example.alpha", 1001, true, null);
        logs.Clear();

        Assert.That(list.Clear(), Is.True);
        Assert.That(list.Present, Is.False);
        Assert.That(list.Entries, Is.Empty);
        Assert.That(File.Exists(list.FilePath), Is.False);
        Assert.That(File.Exists(list.IdsFilePath), Is.False);
        Assert.That(logs, Is.EqualTo(new[] { "Mods: the planned list was removed." }));

        WritePlannedXml("<Other/>");
        list.Load();
        Assert.That(list.Refusal, Is.Not.Null);
        Assert.That(list.Clear(), Is.True);
        Assert.That(list.Refusal, Is.Null);
        Assert.That(list.StatusLines(), Is.Empty);
    }

    // ---- v0.1.1 backlog, plan M Minor 4: a planned list that an earlier pin matched is not served after a re-pin ----

    private static readonly ClientInitDataPacket.ModData[] RimPyMods =
    {
        Mod("Core", "ludeon.rimworld"), Mod("Alpha", "example.alpha"), Mod("Beta", "example.beta"),
        Mod("Multiplayer", ForkIds.PackageId)
    };

    // A later pin stores another list, as ModPin.RaisePinned does: the init data first, then OnPinned.
    private void RePin(params ClientInitDataPacket.ModData[] mods)
    {
        var packet = new ClientInitDataPacket
        {
            rwVersion = "1.6.4633",
            debugOnlySyncCmds = [1, 2],
            hostOnlySyncCmds = [3],
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = [new KeyedDefInfo { name = "Def0", count = 10, hash = 100 }],
            includeConfigs = false,
            rawMods = []
        };
        packet.Mods = mods.ToList();
        server.SetInitData(ModPin.InitDataOf(packet));
        list.OnPinned(packet.Mods);
    }

    // The planned list with both Workshop ids verified, pinned once by the owner's join (the list matched).
    private void PlannedAndPinned()
    {
        server.plannedMods = list;
        LoadRimPy();
        list.SetId("example.alpha", 1001, true, null);
        list.SetId("example.beta", 1002, true, null);
        Pin(RimPyMods);
        Assert.That(list.MatchesPin, Is.True);
    }

    [Test]
    public void AMatchingPin_KeepsServingTheList()
    {
        PlannedAndPinned();

        Assert.That(list.PacketFor(AccountTestPlayers.AddJoining(server, "bob")), Is.Not.Null);
    }

    [Test]
    public void ADifferentRePin_StopsServingAListAnEarlierPinMatched()
    {
        PlannedAndPinned();
        logs.Clear();

        RePin(Mod("Core", "ludeon.rimworld"), Mod("Gamma", "example.gamma"), Mod("Multiplayer", ForkIds.PackageId));

        Assert.That(list.PacketFor(AccountTestPlayers.AddJoining(server, "bob")), Is.Null);
        Assert.That(logs, Does.Contain(
            "Mods: the pinned list no longer matches the planned list in modlist-planned.xml, which an earlier pin " +
            "matched, so friends are not offered it. Change the file, remove it with mods plan clear, or offer it " +
            "again by deleting the line that starts with # pinned in modlist-planned.ids and running mods plan " +
            "reload."));
        Assert.That(list.StatusLines()[0], Is.EqualTo(
            "Planned list: 4 mods, 2 with a Workshop id. An earlier pin matched it, so friends are not offered it."));
    }

    // The server remembers the match in the ids file, so a restart does not serve the old list again.
    [Test]
    public void ARestart_AfterADifferentRePin_DoesNotServeTheOldListAgain()
    {
        PlannedAndPinned();
        RePin(Mod("Core", "ludeon.rimworld"), Mod("Gamma", "example.gamma"), Mod("Multiplayer", ForkIds.PackageId));

        var restarted = new PlannedModList(server, dir.Path);
        restarted.Load();

        Assert.That(restarted.PacketFor(AccountTestPlayers.AddJoining(server, "bob")), Is.Null);
    }

    // A changed file is a new plan, and the server offers it.
    [Test]
    public void AChangedFile_AfterADifferentRePin_IsServed()
    {
        PlannedAndPinned();
        RePin(Mod("Core", "ludeon.rimworld"), Mod("Gamma", "example.gamma"), Mod("Multiplayer", ForkIds.PackageId));

        WritePlanned("ludeon.rimworld", "example.alpha", "example.beta", "example.delta", ForkIds.PackageId);
        list.Load();

        Assert.That(list.PacketFor(AccountTestPlayers.AddJoining(server, "bob")), Is.Not.Null);
        Assert.That(list.StatusLines()[0], Does.EndWith("It is the next list."));
    }

    // Pinning the planned list again makes it the pinned list, and the server offers it again.
    [Test]
    public void PinningTheListAgain_ServesItAgain()
    {
        PlannedAndPinned();
        RePin(Mod("Core", "ludeon.rimworld"), Mod("Gamma", "example.gamma"), Mod("Multiplayer", ForkIds.PackageId));

        RePin(RimPyMods);

        Assert.That(list.PacketFor(AccountTestPlayers.AddJoining(server, "bob")), Is.Not.Null);
    }

    // A planned list that no pin ever matched stays the next list, whatever the pin holds.
    [Test]
    public void APlannedListNoPinMatched_IsStillServed_AfterAPin()
    {
        server.plannedMods = list;
        LoadRimPy();
        list.SetId("example.alpha", 1001, true, null);
        list.SetId("example.beta", 1002, true, null);

        Pin(Mod("Core", "ludeon.rimworld"), Mod("Gamma", "example.gamma"), Mod("Multiplayer", ForkIds.PackageId));

        Assert.That(list.PacketFor(AccountTestPlayers.AddJoining(server, "bob")), Is.Not.Null);
    }

    // Only a pin of another list makes the list superseded. With no pin loaded (pin Off by a reload, a new build before
    // its re-pin) the list is offered as before (review M2).
    [Test]
    public void NoPinLoaded_AfterAMatch_OffersTheListAsBefore()
    {
        PlannedAndPinned();

        server.modPin = new ModPin(server, dir.Path);
        Assert.That(server.modPin.Pinned, Is.False);

        Assert.That(list.Superseded, Is.False);
        Assert.That(list.PacketFor(AccountTestPlayers.AddJoining(server, "bob")), Is.Not.Null);
        Assert.That(list.StatusLines()[0], Does.EndWith("It is the next list."));
    }

    // The re-pin's advice works: without the # pinned line, a reload offers the same list again (review M3).
    [Test]
    public void DeletingThePinnedLine_AndAReload_OffersTheListAgain()
    {
        PlannedAndPinned();
        RePin(Mod("Core", "ludeon.rimworld"), Mod("Gamma", "example.gamma"), Mod("Multiplayer", ForkIds.PackageId));
        Assert.That(list.Superseded, Is.True);

        var lines = File.ReadAllLines(list.IdsFilePath).Where(l => !l.StartsWith("# pinned ")).ToArray();
        File.WriteAllText(list.IdsFilePath, string.Join("\n", lines) + "\n");
        list.Load();

        Assert.That(list.Superseded, Is.False);
        Assert.That(list.PacketFor(AccountTestPlayers.AddJoining(server, "bob")), Is.Not.Null);
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(1001UL), "the learned ids stay");
    }

    // mods plan clear forgets the match with the files.
    [Test]
    public void Clear_ForgetsTheMatch()
    {
        PlannedAndPinned();
        RePin(Mod("Core", "ludeon.rimworld"), Mod("Gamma", "example.gamma"), Mod("Multiplayer", ForkIds.PackageId));
        list.Clear();

        LoadRimPy();
        list.SetId("example.alpha", 1001, true, null);

        Assert.That(list.PacketFor(AccountTestPlayers.AddJoining(server, "bob")), Is.Not.Null);
    }
}

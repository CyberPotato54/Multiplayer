using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Plan M task 4: the Workshop ids a game reports for the planned list, who may supply them, conflicts between copies,
// the bootstrap upload and the pin.
[TestFixture]
public class PlannedModReportsTest
{
    private const string IdsHeader = "# modlist-planned.ids 1";

    private const string BlockedLine = "Mods: modlist-planned.ids could not be read, so the server does not write it " +
                                       "until a restart or reload reads it.";

    private TempDataDir dir = null!;
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private PlannedModList list = null!;
    private ServerPlayer dylan = null!;
    private ServerPlayer anna = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        logs = [];
        ServerLog.info = l => { if (l.StartsWith("Mods:")) logs.Add(l); };
        ServerLog.error = l => { if (l.StartsWith("Mods:")) logs.Add(l); };
        server = TestServers.Standalone(dir.Path);
        list = new PlannedModList(server, dir.Path);
        dylan = AccountTestPlayers.AddJoining(server, "dylan");
        anna = AccountTestPlayers.AddJoining(server, "anna");
        list.IsVerifiedAdmin = p => p.Username == "dylan";
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void LoadPlanned(params string[] ids)
    {
        File.WriteAllText(list.FilePath, "<ModsConfigData><activeMods>" +
                                         string.Concat(ids.Select(i => $"<li>{i}</li>")) +
                                         "</activeMods></ModsConfigData>");
        list.Load();
        logs.Clear();
    }

    // The usual planned list here: two mods besides the game itself.
    private void LoadPlanned() => LoadPlanned("ludeon.rimworld", "example.alpha", "example.beta");

    private static ReportedModCopy Copy(string packageId, ulong workshopId, bool active = false, string name = "") =>
        new() { packageId = packageId, name = name, workshopId = workshopId, active = active };

    private PlannedEntry Entry(string packageId) => list.Entries.Single(e => e.PackageId == packageId);

    private static ClientInitDataPacket.ModData Mod(string packageId) =>
        new() { name = packageId, packageIdNonUnique = packageId, publishedFileId = 0, files = [] };

    private static string CountLine(string who, int resolved, int planned) =>
        $"Mods: {who}'s game gave Workshop ids for {resolved} of {planned} planned mods.";

    [Test]
    public void AnAdminsReport_RecordsVerifiedIds_ForPlannedIdsOnly()
    {
        LoadPlanned();

        list.OnReply(dylan, true, [
            Copy("Example.Alpha", 1001, active: true, name: "Alpha"),
            Copy("unknown.mod", 9, active: true),
            Copy("ludeon.rimworld", 3, active: true, name: "Core")
        ]);

        Assert.That(Entry("example.alpha"), Is.EqualTo(new PlannedEntry("example.alpha", "Alpha", 1001, true)));
        Assert.That(Entry("example.beta").WorkshopId, Is.EqualTo(0UL));
        Assert.That(Entry("ludeon.rimworld").WorkshopId, Is.EqualTo(0UL));
        Assert.That(logs, Is.EqualTo(new[] { CountLine("dylan", 1, 2) }));

        var text = File.ReadAllText(list.IdsFilePath);
        Assert.That(text, Is.EqualTo(IdsHeader + "\nexample.alpha\t1001\tv\tAlpha\n"));
    }

    [Test]
    public void AReport_WritesTheIdsFileOnce()
    {
        LoadPlanned();
        // A directory in the way makes every write fail with one line, so the lines count the writes.
        Directory.CreateDirectory(list.IdsFilePath);

        list.OnReply(dylan, true, [Copy("example.alpha", 1001, true), Copy("example.beta", 1002, true)]);

        Assert.That(logs.Count(l => l.StartsWith("Mods: could not write modlist-planned.ids: ")), Is.EqualTo(1));
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(1001UL));
        Assert.That(Entry("example.beta").WorkshopId, Is.EqualTo(1002UL));
        Assert.That(logs.Last(), Is.EqualTo(CountLine("dylan", 2, 2)));

        // A report that changes nothing writes nothing.
        logs.Clear();
        list.OnReply(dylan, true, [Copy("example.alpha", 1001, true), Copy("example.beta", 1002, true)]);
        Assert.That(logs, Is.EqualTo(new[] { CountLine("dylan", 2, 2) }));
    }

    [Test]
    public void ANonAdminsReport_IsIgnored_AndLogged()
    {
        LoadPlanned();
        const string ignored = "Mods: ignored the Workshop ids that anna sent for the planned list. Only an admin's " +
                               "game supplies them.";

        list.OnReply(anna, false, [Copy("example.alpha", 1001, true)]);
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(0UL));
        Assert.That(logs, Is.EqualTo(new[] { ignored }));
        Assert.That(File.Exists(list.IdsFilePath), Is.False);

        logs.Clear();
        list.OnReply(anna, false, []);
        Assert.That(logs, Is.Empty);

        // Asked, but no longer an admin and no bootstrap: ignored as well.
        list.OnReply(anna, true, [Copy("example.alpha", 1001, true)]);
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(0UL));
        Assert.That(logs, Is.EqualTo(new[] { ignored }));

        // An admin's reply that was not asked for is ignored too.
        logs.Clear();
        list.OnReply(dylan, false, [Copy("example.alpha", 1001, true)]);
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(0UL));
        Assert.That(logs, Is.EqualTo(new[]
        {
            "Mods: ignored the Workshop ids that dylan sent for the planned list. Only an admin's game supplies them."
        }));
    }

    [Test]
    public void AnAdminsEmptyReport_DoesNothing()
    {
        LoadPlanned();
        list.OnReply(dylan, true, []);
        Assert.That(logs, Is.Empty);
        Assert.That(File.Exists(list.IdsFilePath), Is.False);
    }

    [Test]
    public void Resolve_ActiveCopyWins()
    {
        var id = PlannedModList.Resolve([Copy("example.alpha", 1001), Copy("example.alpha", 2002, active: true)],
            out var conflict);
        Assert.That(id, Is.EqualTo(2002UL));
        Assert.That(conflict, Is.Null);
    }

    [Test]
    public void Resolve_OneIdAmongInactiveCopies_IsTaken()
    {
        var id = PlannedModList.Resolve([Copy("example.alpha", 1001), Copy("example.alpha", 1001)], out var conflict);
        Assert.That(id, Is.EqualTo(1001UL));
        Assert.That(conflict, Is.Null);
    }

    [Test]
    public void Resolve_TwoInactiveIds_GiveNoId_AndALineNamingBoth()
    {
        var id = PlannedModList.Resolve([Copy("example.alpha", 2002), Copy("example.alpha", 1001)], out var conflict);
        Assert.That(id, Is.Null);
        Assert.That(conflict, Is.EqualTo(((ulong)1001, (ulong)2002)));

        // Three ids: the two smallest are named.
        PlannedModList.Resolve([Copy("a.b", 3003), Copy("a.b", 2002), Copy("a.b", 1001)], out conflict);
        Assert.That(conflict, Is.EqualTo(((ulong)1001, (ulong)2002)));

        LoadPlanned();
        list.OnReply(dylan, true, [Copy("example.alpha", 5005, true, "Alpha")]);
        logs.Clear();
        var before = File.ReadAllBytes(list.IdsFilePath);

        list.OnReply(dylan, true, [Copy("example.alpha", 2002), Copy("example.alpha", 1001)]);

        Assert.That(logs, Is.EqualTo(new[]
        {
            "Mods: dylan's game has copies of example.alpha with Workshop ids 1001 and 2002, and none is active. " +
            "The planned list takes no Workshop id from it.",
            CountLine("dylan", 0, 2)
        }));
        Assert.That(Entry("example.alpha"), Is.EqualTo(new PlannedEntry("example.alpha", "Alpha", 5005, true)));
        Assert.That(File.ReadAllBytes(list.IdsFilePath), Is.EqualTo(before));
    }

    [Test]
    public void ALaterReport_ReplacesTheId_WithALineWhenItChanges()
    {
        LoadPlanned();
        list.OnReply(dylan, true, [Copy("example.alpha", 1001, true, "Alpha")]);
        logs.Clear();

        list.OnReply(dylan, true, [Copy("example.alpha", 3003, true, "Alpha 2")]);
        Assert.That(logs, Is.EqualTo(new[]
        {
            "Mods: the Workshop id of example.alpha in the planned list changed from 1001 to 3003, from dylan's game.",
            CountLine("dylan", 1, 2)
        }));
        Assert.That(Entry("example.alpha"), Is.EqualTo(new PlannedEntry("example.alpha", "Alpha 2", 3003, true)));
        Assert.That(File.ReadAllText(list.IdsFilePath), Does.Contain("example.alpha\t3003\tv\tAlpha 2\n"));

        logs.Clear();
        list.OnReply(dylan, true, [Copy("example.alpha", 3003, true, "Alpha 2")]);
        Assert.That(logs, Is.EqualTo(new[] { CountLine("dylan", 1, 2) }));
    }

    [Test]
    public void CopiesWithIdZero_AreIgnored()
    {
        Assert.That(PlannedModList.Resolve([Copy("example.alpha", 0, active: true)], out var conflict), Is.Null);
        Assert.That(conflict, Is.Null);
        Assert.That(PlannedModList.Resolve([Copy("example.alpha", 0), Copy("example.alpha", 0)], out conflict),
            Is.Null);
        Assert.That(conflict, Is.Null);
        Assert.That(PlannedModList.Resolve([Copy("example.alpha", 0, active: true), Copy("example.alpha", 1001)],
            out conflict), Is.EqualTo(1001UL));
        Assert.That(conflict, Is.Null);

        LoadPlanned();
        list.OnReply(dylan, true, [Copy("example.alpha", 0, active: true, name: "Alpha")]);
        Assert.That(Entry("example.alpha"), Is.EqualTo(new PlannedEntry("example.alpha", null, 0, false)));
        Assert.That(logs, Is.EqualTo(new[] { CountLine("dylan", 0, 2) }));
        Assert.That(File.Exists(list.IdsFilePath), Is.False);
    }

    [Test]
    public void Names_AreCleanedAndCut_BeforeTheyAreStored()
    {
        LoadPlanned();
        list.OnReply(dylan, true, [
            Copy("example.alpha", 1001, true, "Al\tpha\r\nX\u0007"),
            Copy("example.beta", 1002, true, new string('é', 200))   // 400 bytes in UTF-8
        ]);

        Assert.That(Entry("example.alpha").Name, Is.EqualTo("Al pha  X?"));
        Assert.That(System.Text.Encoding.UTF8.GetByteCount(Entry("example.beta").Name!),
            Is.EqualTo(PlannedModListFile.MaxNameBytes));
    }

    [Test]
    public void BootstrapWithAccountsOff_HoldsTheReport_UntilThatLoginsUploadSucceeds()
    {
        server.BootstrapMode = true;
        Assert.That(server.accounts, Is.Null);
        list.IsVerifiedAdmin = _ => false;
        LoadPlanned();

        list.OnReply(anna, true, [Copy("example.alpha", 1001, true, "Alpha")]);
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(0UL));
        Assert.That(logs, Is.EqualTo(new[]
        {
            "Mods: anna's game sent Workshop ids for the planned list. They count when anna uploads the world."
        }));
        Assert.That(File.Exists(list.IdsFilePath), Is.False);

        logs.Clear();
        list.CommitUpload(AccountTestPlayers.AddJoining(server, "bob"));
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(0UL));
        Assert.That(logs, Is.Empty);

        list.CommitUpload(anna);
        Assert.That(Entry("example.alpha"), Is.EqualTo(new PlannedEntry("example.alpha", "Alpha", 1001, false)));
        Assert.That(logs, Is.EqualTo(new[] { CountLine("anna", 1, 2) }));
        Assert.That(File.ReadAllText(list.IdsFilePath), Does.Contain("example.alpha\t1001\tu\tAlpha\n"));

        logs.Clear();
        list.CommitUpload(anna);
        Assert.That(logs, Is.Empty);
    }

    private void BootstrapAccountsOff()
    {
        server.BootstrapMode = true;
        Assert.That(server.accounts, Is.Null);
        list.IsVerifiedAdmin = _ => false;
        LoadPlanned();
    }

    [Test]
    public void Bootstrap_AnotherLoginsReport_IsNotCommitted_ByTheUploader()
    {
        BootstrapAccountsOff();
        var bigAnna = AccountTestPlayers.AddJoining(server, "Anna");

        list.OnReply(bigAnna, true, [Copy("example.alpha", 2002, true)]);
        list.CommitUpload(anna);
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(0UL), "anna held nothing");
        Assert.That(File.Exists(list.IdsFilePath), Is.False);

        // Both hold a report: the uploader's own one counts, and Anna's does not replace it.
        list.OnReply(anna, true, [Copy("example.alpha", 1001, true)]);
        list.OnReply(bigAnna, true, [Copy("example.alpha", 2002, true)]);
        list.CommitUpload(anna);
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(1001UL));
    }

    [Test]
    public void Bootstrap_AForgottenReport_IsNotCommitted_ByANewConnectionWithTheSameName()
    {
        BootstrapAccountsOff();
        list.OnReply(anna, true, [Copy("example.alpha", 1001, true)]);
        list.Forget(anna);
        logs.Clear();

        var annaAgain = AccountTestPlayers.AddJoining(server, "anna");
        list.CommitUpload(annaAgain);
        list.CommitUpload(anna);

        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(0UL));
        Assert.That(logs, Is.Empty);
        Assert.That(File.Exists(list.IdsFilePath), Is.False);
    }

    [Test]
    public void Bootstrap_AnAskedEmptyReport_ClearsTheHold()
    {
        BootstrapAccountsOff();
        list.OnReply(anna, true, [Copy("example.alpha", 1001, true)]);
        logs.Clear();

        // Not asked: the empty reply leaves the hold as it is.
        list.OnReply(anna, false, []);
        list.OnReply(anna, true, []);
        Assert.That(logs, Is.Empty);

        list.CommitUpload(anna);
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(0UL));
        Assert.That(logs, Is.Empty);
    }

    [Test]
    public void Bootstrap_AnUnaskedEmptyReply_KeepsTheHold()
    {
        BootstrapAccountsOff();
        list.OnReply(anna, true, [Copy("example.alpha", 1001, true)]);
        list.OnReply(anna, false, []);

        list.CommitUpload(anna);
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(1001UL));
    }

    [Test]
    public void Bootstrap_AnUploadWithNoPlannedList_DropsTheIds_WithALine()
    {
        BootstrapAccountsOff();
        list.OnReply(anna, true, [Copy("example.alpha", 1001, true)]);
        File.Delete(list.FilePath);
        list.Load();
        logs.Clear();

        list.CommitUpload(anna);
        Assert.That(logs, Is.EqualTo(new[]
            { "Mods: the uploader's Workshop ids were dropped because no planned list is loaded." }));

        // The report is gone, so a list loaded later gets nothing from a second commit.
        LoadPlanned();
        list.CommitUpload(anna);
        Assert.That(logs, Is.Empty);
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(0UL));
    }

    [Test]
    public void OnPinned_AnEqualList_LogsThatThePlannedListIsPinned()
    {
        list.OnPinned([Mod("ludeon.rimworld"), Mod("example.alpha")]);
        Assert.That(logs, Is.Empty, "no planned list");

        LoadPlanned("ludeon.rimworld", "example.alpha");

        // Before any pin matched the planned list, another list logs nothing. After a match, another list logs that
        // the planned list is no longer offered (PlannedModListTest.ADifferentRePin_...).
        list.OnPinned([Mod("example.alpha"), Mod("ludeon.rimworld")]);
        Assert.That(logs, Is.Empty, "another order");

        list.OnPinned([Mod("ludeon.rimworld"), Mod("example.alpha"), Mod("example.beta")]);
        Assert.That(logs, Is.Empty, "another length");

        list.OnPinned([Mod("Ludeon.RimWorld"), Mod("example.alpha")]);
        Assert.That(logs, Is.EqualTo(new[]
            { "Mods: the pinned list matches the planned list in modlist-planned.xml." }));
    }

    // R1: a failed or oversize ids read never lets a later write wipe the learned ids.

    [Test]
    public void AnOversizeIdsFile_IsNotWritten_AndNewIdsLiveInMemory()
    {
        File.WriteAllBytes(list.IdsFilePath, new byte[PlannedModListFile.MaxBytes + 1]);
        var before = File.ReadAllBytes(list.IdsFilePath);
        LoadPlanned();

        list.OnReply(dylan, true, [Copy("example.alpha", 1001, true)]);
        list.OnReply(dylan, true, [Copy("example.beta", 1002, true)]);

        Assert.That(File.ReadAllBytes(list.IdsFilePath), Is.EqualTo(before));
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(1001UL));
        Assert.That(Entry("example.beta").WorkshopId, Is.EqualTo(1002UL));
        Assert.That(logs.Count(l => l == BlockedLine), Is.EqualTo(1));

        // A reload that reads the file lets the server write it again.
        File.WriteAllText(list.IdsFilePath, IdsHeader + "\nexample.alpha\t7\tv\tA\n");
        list.Load();
        logs.Clear();
        list.OnReply(dylan, true, [Copy("example.beta", 1002, true)]);
        Assert.That(logs, Has.None.EqualTo(BlockedLine));
        Assert.That(File.ReadAllText(list.IdsFilePath),
            Is.EqualTo(IdsHeader + "\nexample.alpha\t7\tv\tA\nexample.beta\t1002\tv\t\n"));
    }

    [Test]
    public void AnUnreadableIdsFile_KeepsTheIdsInMemory_AndIsNotWritten()
    {
        File.WriteAllText(list.IdsFilePath, IdsHeader + "\nexample.alpha\t7\tv\tA\n");
        LoadPlanned();
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(7UL));
        var before = File.ReadAllBytes(list.IdsFilePath);

        using (Unreadable.Make(list.IdsFilePath, "locked"))
        {
            list.Load();
            Assert.That(logs, Does.Contain("Mods: could not read modlist-planned.ids: IOException. The server keeps " +
                                           "the Workshop ids it read before."));
            Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(7UL), "the ids read before stay");

            list.OnReply(dylan, true, [Copy("example.beta", 1002, true)]);
            Assert.That(logs, Does.Contain(BlockedLine));
        }

        Assert.That(File.ReadAllBytes(list.IdsFilePath), Is.EqualTo(before));
        Assert.That(Entry("example.alpha").WorkshopId, Is.EqualTo(7UL));
        Assert.That(Entry("example.beta").WorkshopId, Is.EqualTo(1002UL));
    }

    [Test]
    public void ClearingTheList_RemovesAnUnreadIdsFile_AndWritesResume()
    {
        File.WriteAllBytes(list.IdsFilePath, new byte[PlannedModListFile.MaxBytes + 1]);
        LoadPlanned();
        Assert.That(list.Clear(), Is.True);

        LoadPlanned();
        list.OnReply(dylan, true, [Copy("example.alpha", 1001, true)]);
        Assert.That(logs, Has.None.EqualTo(BlockedLine));
        Assert.That(File.ReadAllText(list.IdsFilePath), Does.Contain("example.alpha\t1001\tv\t\n"));
    }
}

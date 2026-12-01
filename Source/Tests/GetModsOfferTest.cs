using System.Text;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class GetModsOfferTest
{
    private static GetModsItem Item(string id, ulong workshop = 1) => new(id, id + " name", workshop);

    // Arguments: listVerified, listMissingWithId, plannedVerified, plannedMissingWithId.
    [Test]
    public void ForJoinWindow_AVerifiedListDownloadsThenSyncs()
    {
        Assert.That(GetModsOffer.ForJoinWindow(true, 3, false, 0), Is.EqualTo(GetModsMode.DownloadThenSync));
        Assert.That(GetModsOffer.ForJoinWindow(true, 0, true, 2), Is.EqualTo(GetModsMode.DownloadThenSync));
    }

    // With the pin off, the world's missing Workshop mods keep today's Subscribe button, also beside a verified
    // planned list.
    [Test]
    public void ForJoinWindow_AnUnverifiedListMissingWorkshopMods_KeepsTodaysSubscribe()
    {
        Assert.That(GetModsOffer.ForJoinWindow(false, 1, true, 2), Is.EqualTo(GetModsMode.TodaysSubscribe));
        Assert.That(GetModsOffer.ForJoinWindow(false, 1, false, 0), Is.EqualTo(GetModsMode.TodaysSubscribe));
    }

    [Test]
    public void ForJoinWindow_AnUnverifiedListWithNothingToGet_OffersAVerifiedPlannedListAsDownloadOnly()
    {
        Assert.That(GetModsOffer.ForJoinWindow(false, 0, true, 2), Is.EqualTo(GetModsMode.DownloadOnly));
        Assert.That(GetModsOffer.ForJoinWindow(false, 0, false, 2), Is.EqualTo(GetModsMode.TodaysSubscribe));
        Assert.That(GetModsOffer.ForJoinWindow(false, 0, true, 0), Is.EqualTo(GetModsMode.TodaysSubscribe));
    }

    // Arguments: steamRunning, plannedVerified, plannedMissingWithId.
    [Test]
    public void ForRefusal_OnlyAVerifiedPlannedListWithSomethingToGet()
    {
        Assert.That(GetModsOffer.ForRefusal(true, true, 1), Is.EqualTo(GetModsMode.DownloadOnly));
        Assert.That(GetModsOffer.ForRefusal(true, false, 1), Is.EqualTo(GetModsMode.None));
        Assert.That(GetModsOffer.ForRefusal(true, true, 0), Is.EqualTo(GetModsMode.None));
    }

    // Without Steam the downloads cannot start, so the refusal window offers no button, as the clean join offers
    // nothing (v0.1.1 backlog, plan M parked finding).
    [Test]
    public void ForRefusal_NotWithoutSteam() =>
        Assert.That(GetModsOffer.ForRefusal(false, true, 1), Is.EqualTo(GetModsMode.None));

    [Test]
    public void ForCleanJoin_OncePerGameStart()
    {
        Assert.That(GetModsOffer.ForCleanJoin(true, true, 1, false), Is.True);
        Assert.That(GetModsOffer.ForCleanJoin(true, true, 1, true), Is.False);
        Assert.That(GetModsOffer.ForCleanJoin(true, false, 1, false), Is.False);
        Assert.That(GetModsOffer.ForCleanJoin(true, true, 0, false), Is.False);
    }

    // Without Steam the downloads cannot start, so the offer and its started message stay away.
    [Test]
    public void ForCleanJoin_NotWithoutSteam() =>
        Assert.That(GetModsOffer.ForCleanJoin(false, true, 1, false), Is.False);

    [Test]
    public void Missing_SkipsLudeonAndTheFork_KeepsIdlessMods_AndDedupes()
    {
        var listed = new[]
        {
            Item("ludeon.rimworld"), Item("Ludeon.RimWorld.Royalty"), Item("rwmt.multiplayer"),
            Item(ForkIds.PackageId), Item("example.alpha"), Item("Example.Alpha"), Item("example.idless", 0),
            Item("example.have")
        };
        var missing = GetModsOffer.Missing(listed, id => id == "example.have");
        Assert.That(missing.Select(m => m.PackageId), Is.EqualTo(new[] { "example.alpha", "example.idless" }));
        Assert.That(missing[1].WorkshopId, Is.EqualTo(0UL));
    }

    [Test]
    public void Missing_ComparesCaseInsensitively()
    {
        var installed = new HashSet<string>(["example.alpha"], StringComparer.OrdinalIgnoreCase);
        var missing = GetModsOffer.Missing([Item("Example.Alpha"), Item("example.beta")], installed.Contains);
        Assert.That(missing.Select(m => m.PackageId), Is.EqualTo(new[] { "example.beta" }));
    }

    [Test]
    public void MissingRechecked_NothingMissing_ReadsNothingAgain()
    {
        var rereads = 0;
        var missing = GetModsOffer.MissingRechecked([Item("a.a"), Item("b.b", 0)], id => id == "a.a" || id == "b.b",
            () => { rereads++; return true; });
        Assert.That(missing, Is.Empty);
        Assert.That(rereads, Is.EqualTo(0));
    }

    [Test]
    public void MissingRechecked_OnlyAnIdlessModMissing_ReadsNothingAgain()
    {
        var rereads = 0;
        var missing = GetModsOffer.MissingRechecked([Item("a.a"), Item("b.b", 0)], id => id == "a.a",
            () => { rereads++; return true; });
        Assert.That(missing.Select(m => m.PackageId), Is.EqualTo(new[] { "b.b" }));
        Assert.That(rereads, Is.EqualTo(0));
    }

    [Test]
    public void MissingRechecked_AWorkshopModMissing_ReadsOnceAndRecomputesFromTheFreshReads()
    {
        var rereads = 0;
        var fresh = false;
        var missing = GetModsOffer.MissingRechecked([Item("a.a"), Item("b.b")], id => id == "a.a" || (fresh && id == "b.b"),
            () => { rereads++; fresh = true; return true; });
        Assert.That(rereads, Is.EqualTo(1));
        Assert.That(missing, Is.Empty);
    }

    [Test]
    public void MissingRechecked_AModStillMissingAfterTheRead_StaysMissing()
    {
        var rereads = 0;
        var missing = GetModsOffer.MissingRechecked([Item("a.a"), Item("b.b")], id => id == "a.a",
            () => { rereads++; return true; });
        Assert.That(rereads, Is.EqualTo(1));
        Assert.That(missing.Select(m => m.PackageId), Is.EqualTo(new[] { "b.b" }));
    }

    [Test]
    public void MissingRechecked_AReadThatFails_KeepsTheFirstAnswer()
    {
        var missing = GetModsOffer.MissingRechecked([Item("a.a"), Item("b.b")], id => id == "a.a", () => false);
        Assert.That(missing.Select(m => m.PackageId), Is.EqualTo(new[] { "b.b" }));
    }

    [Test]
    public void WithWorkshopId_CountsItemsWithAnId()
    {
        Assert.That(GetModsOffer.WithWorkshopId([Item("a.a"), Item("b.b", 0), Item("c.c", 7)]), Is.EqualTo(2));
    }

    [Test]
    public void ItemsOf_CopiesTheFields()
    {
        var items = GetModsOffer.ItemsOf([new PlannedModData { packageId = "a.a", name = "A", workshopId = 5 }]);
        Assert.That(items, Is.EqualTo(new[] { new GetModsItem("a.a", "A", 5) }));
    }

    [Test]
    public void DisabledReason()
    {
        Assert.That(GetModsOffer.DisabledReason(false, 3), Is.EqualTo(GetModsTexts.NoSteam));
        Assert.That(GetModsOffer.DisabledReason(true, 0), Is.EqualTo(GetModsTexts.NothingMissing));
        Assert.That(GetModsOffer.DisabledReason(true, 1), Is.Null);
    }

    private static PlannedModData Planned(string id) => new() { packageId = id, name = id, workshopId = 1 };

    [Test]
    public void Report_EveryInstalledCopyOfAPlannedId_WithAnId()
    {
        var planned = new[] { Planned("example.alpha"), Planned("LordRevan.Multiplayer"), Planned("ludeon.rimworld") };
        var longName = new string('n', 300);
        var installed = new[]
        {
            new InstalledModCopy("Example.Alpha", longName, 1001, true),
            new InstalledModCopy("example.alpha", "Alpha", 2002, false),
            new InstalledModCopy("example.other", "Other", 5, true),
            new InstalledModCopy("lordrevan.multiplayer", "MP", 3000, true),
            new InstalledModCopy("ludeon.rimworld", "Core", 0, true),
            new InstalledModCopy("example.alpha", "Alpha", 0, true)
        };

        var copies = PlannedModReport.Copies(planned, installed);

        Assert.That(copies.Select(c => c.workshopId), Is.EqualTo(new ulong[] { 1001, 2002, 3000 }));
        Assert.That(copies.Select(c => c.packageId),
            Is.EqualTo(new[] { "example.alpha", "example.alpha", "LordRevan.Multiplayer" }));
        Assert.That(copies.Select(c => c.active), Is.EqualTo(new[] { true, false, true }));
        Assert.That(copies[0].name, Is.EqualTo(PlannedModListFile.CutName(longName)));
        Assert.That(Encoding.UTF8.GetByteCount(copies[0].name), Is.LessThanOrEqualTo(PlannedModListFile.MaxNameBytes));
    }

    [Test]
    public void Report_StopsAtMaxCopies()
    {
        var installed = Enumerable.Range(1, ClientPlannedModIdsPacket.MaxCopies + 1)
            .Select(i => new InstalledModCopy("example.alpha", "A", (ulong)i, true)).ToList();
        var copies = PlannedModReport.Copies([Planned("example.alpha")], installed);
        Assert.That(copies, Has.Length.EqualTo(ClientPlannedModIdsPacket.MaxCopies));
    }

    [Test]
    public void Report_ASixtyFourByteIdIsReported_AndSerializes_AndASixtyFiveByteIdIsSkipped()
    {
        var ok = "a." + new string('x', PlannedModData.MaxPackageIdBytes - 2);
        var tooLong = ok + "x";
        var copies = PlannedModReport.Copies([Planned(ok), Planned(tooLong)],
            [new InstalledModCopy(ok, "A", 9, true), new InstalledModCopy(tooLong, "B", 10, true)]);
        Assert.That(copies.Select(c => c.packageId), Is.EqualTo(new[] { ok }));
        Assert.DoesNotThrow(() => new ClientPlannedModIdsPacket { copies = copies }.Serialize());
    }

    [Test]
    public void Texts_AreExact()
    {
        Assert.That(GetModsTexts.RowDownloading(null), Is.EqualTo("downloading"));
        Assert.That(GetModsTexts.RowDownloading(40), Is.EqualTo("downloading 40%"));
        Assert.That(GetModsTexts.RowFailed("x"), Is.EqualTo("failed: x"));
        Assert.That(GetModsTexts.CleanJoinStarted(3), Is.EqualTo("Steam downloads 3 mods of the server's planned list."));
        Assert.That(GetModsTexts.ConsentDownload(2), Does.StartWith("This downloads 2 mods from the Steam Workshop."));
    }
}

using System.Text;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class MapOwnershipTest
{
    private static readonly DateTime Clock = new(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private string saved = null!;
    private string path = null!;
    private List<string> info = null!;
    private List<string> error = null!;
    private int maxPerFaction;

    [SetUp]
    public void SetUp()
    {
        info = [];
        error = [];
        ServerLog.info = info.Add;
        ServerLog.error = error.Add;
        dir = new TempDataDir();
        saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        path = Path.Combine(saved, MapOwnership.FileName);
        maxPerFaction = 8;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private MapOwnership Load() => MapOwnership.Load(saved, () => Clock, () => maxPerFaction);

    private MapOwnership Loaded(string text)
    {
        File.WriteAllText(path, text.ReplaceLineEndings("\n"));
        return Load();
    }

    private IEnumerable<string> AllLogs => info.Concat(error);

    // byLiteral is the TOML text of the value, quotes included.
    private static string Entry(int id, string byLiteral = "\"ben\"", int tick = 0, string state = "claimed",
        int faction = 14, string extra = "") =>
        $"[[map]]\nid = {id}\nfaction = {faction}\nstate = \"{state}\"\nby = {byLiteral}\ntick = {tick}\nutc = \"x\"\n{extra}\n";

    [Test]
    public void Claim_FreeMap_IsAdded_AndWritten()
    {
        var owners = Load();
        Assert.That(owners.Claim(3, 14, "ben", 1000), Is.EqualTo(ClaimResult.Added));
        var text = File.ReadAllText(path);
        Assert.That(text, Does.Contain("id = 3"));
        Assert.That(text, Does.Contain("state = \"claimed\""));
        Assert.That(owners.OwnerOf(3), Is.EqualTo(14));
        Assert.That(owners.MapsOf(14), Is.EqualTo(new[] { 3 }));
        Assert.That(owners.Factions, Is.EquivalentTo(new[] { 14 }));
    }

    [Test]
    public void Claim_Repeated_ChangesNothing_WritesNothing()
    {
        var owners = Load();
        owners.Claim(3, 14, "ben", 1000);
        var bytes = File.ReadAllBytes(path);
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddHours(-1));
        var before = File.GetLastWriteTimeUtc(path);

        Assert.That(owners.Claim(3, 14, "ben", 2000), Is.EqualTo(ClaimResult.Unchanged));
        Assert.That(File.GetLastWriteTimeUtc(path), Is.EqualTo(before));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
    }

    [Test]
    public void Claim_BySecondColony_Disputes()
    {
        var owners = Load();
        owners.Claim(3, 14, "ben", 1000);
        Assert.That(owners.Claim(3, 15, "cid", 1100), Is.EqualTo(ClaimResult.Disputed));
        Assert.That(owners.OwnerOf(3), Is.Null);
        Assert.That(owners.DisputedMaps, Is.EqualTo(new[] { 3 }));
        Assert.That(owners.Get(3)!.DisputedBy, Is.EqualTo("cid"));
        Assert.That(owners.Get(3)!.DisputedFaction, Is.EqualTo(15));
        Assert.That(owners.Claim(3, 16, "dan", 1200), Is.EqualTo(ClaimResult.StillDisputed));
        Assert.That(owners.Claim(3, 14, "ben", 1300), Is.EqualTo(ClaimResult.Unchanged));
        Assert.That(owners.Claim(3, 15, "cid", 1300), Is.EqualTo(ClaimResult.Unchanged));
        Assert.That(owners.MapsOf(14), Is.Empty);
    }

    [Test]
    public void Assign_ReplacesAnyState_AndCannotBeDisputed()
    {
        var owners = Load();
        owners.Claim(3, 14, "ben", 1000);
        owners.Assign(3, 15, "admin:root", 1100);
        Assert.That(owners.Get(3)!.State, Is.EqualTo(ClaimState.Assigned));
        Assert.That(owners.OwnerOf(3), Is.EqualTo(15));
        Assert.That(owners.Claim(3, 14, "ben", 1200), Is.EqualTo(ClaimResult.AssignedElsewhere));

        owners.Claim(4, 14, "ben", 1000);
        owners.Claim(4, 16, "dan", 1000);
        Assert.That(owners.Get(4)!.State, Is.EqualTo(ClaimState.Disputed));
        owners.Assign(4, 14, "console", 1300);
        Assert.That(owners.Get(4)!.State, Is.EqualTo(ClaimState.Assigned));
        Assert.That(owners.Get(4)!.DisputedBy, Is.Null);
        Assert.That(owners.Claim(4, 16, "dan", 1400), Is.EqualTo(ClaimResult.AssignedElsewhere));
    }

    [Test]
    public void ColonyCap_And_TableCap()
    {
        maxPerFaction = 2;
        var owners = Load();
        Assert.That(owners.Claim(1, 14, "ben", 0), Is.EqualTo(ClaimResult.Added));
        Assert.That(owners.Claim(2, 14, "ben", 0), Is.EqualTo(ClaimResult.Added));
        Assert.That(owners.Claim(3, 14, "ben", 0), Is.EqualTo(ClaimResult.ColonyFull));

        maxPerFaction = 1000;
        for (var i = 0; owners.Count < MapOwnership.MaxEntries; i++)
            owners.Claim(100 + i, 20 + i % 10, "ben", 0);
        Assert.That(owners.Count, Is.EqualTo(64));
        Assert.That(owners.Claim(999, 60, "ben", 0), Is.EqualTo(ClaimResult.TableFull));
    }

    [Test]
    public void Remove_ReturnsFalseWithoutEntry()
    {
        var owners = Load();
        Assert.That(owners.Remove(3, "console"), Is.False);
        owners.Claim(3, 14, "ben", 0);
        Assert.That(owners.Remove(3, "console"), Is.True);
        Assert.That(owners.Count, Is.EqualTo(0));
        Assert.That(info, Has.Some.EqualTo("Offline: removed the claim on map 3 (console)."));
        Assert.That(Load().Count, Is.EqualTo(0));
    }

    [Test]
    public void RoundTrip_AllThreeStates()
    {
        var owners = Load();
        owners.Claim(1, 14, "ben", 10);
        owners.Assign(2, 15, "admin:root", 20);
        owners.Claim(3, 14, "ben", 30);
        owners.Claim(3, 16, "cid", 40);

        var again = Load();
        Assert.That(again.Count, Is.EqualTo(3));
        Assert.That(again.FileExisted, Is.True);
        foreach (var id in new[] { 1, 2, 3 })
            Assert.That(again.Get(id), Is.EqualTo(owners.Get(id)));
        Assert.That(again.Get(1)!.Utc, Is.EqualTo("2026-11-15T10:00:00Z"));
    }

    [Test]
    public void UnknownState_ReadsAsDisputed()
    {
        var owners = Loaded("version = 1\n\n" + Entry(3, state: "weird"));
        Assert.That(owners.Get(3)!.State, Is.EqualTo(ClaimState.Disputed));
    }

    [Test]
    public void UnknownKeys_AreIgnored()
    {
        var owners = Loaded("version = 1\nfoo = 1\n\n" + Entry(3, extra: "color = \"red\""));
        Assert.That(owners.Count, Is.EqualTo(1));
    }

    [Test]
    public void NegativeIdOrLongBy_IsDropped()
    {
        var owners = Loaded("version = 1\n\n" + Entry(-1) + Entry(4, "\"" + new string('a', 40) + "\"") +
                            Entry(5, faction: -2) + Entry(6));
        Assert.That(owners.Count, Is.EqualTo(1));
        Assert.That(owners.Get(6), Is.Not.Null);
    }

    [Test]
    public void SecondEntryForAnId_Wins()
    {
        var owners = Loaded("version = 1\n\n" + Entry(3, "\"ben\"", faction: 14) + Entry(3, "\"cid\"", faction: 15));
        Assert.That(owners.Count, Is.EqualTo(1));
        Assert.That(owners.Get(3)!.Faction, Is.EqualTo(15));
    }

    [Test]
    public void MoreThan64Entries_AreCut()
    {
        var sb = new StringBuilder("version = 1\n\n");
        for (var i = 0; i < 70; i++) sb.Append(Entry(i));
        var owners = Loaded(sb.ToString());
        Assert.That(owners.Count, Is.EqualTo(64));
        Assert.That(owners.Get(63), Is.Not.Null);
        Assert.That(owners.Get(64), Is.Null);
    }

    [Test]
    public void Unparsable_And_Version2_GiveBadFileAndEmptyTable()
    {
        var owners = Loaded("version = 1\n\n[[map]]\nid = = 1\n");
        Assert.That(owners.Count, Is.EqualTo(0));
        Assert.That(File.Exists(path + ".bad"), Is.True);
        Assert.That(File.Exists(path), Is.False);
        Assert.That(error.Single(), Does.Contain("Offline: Saved/mapowners.toml is unreadable (it does not parse at line"));
        Assert.That(error.Single(), Does.Contain("kept as mapowners.toml.bad and the server starts with no claims."));

        error.Clear();
        owners = Loaded("version = 2\n");
        Assert.That(owners.Count, Is.EqualTo(0));
        Assert.That(File.Exists(path + ".bad"), Is.True);
        Assert.That(File.Exists(path), Is.False);
        Assert.That(error.Single(), Does.Contain("version 2 is newer than 1"));
    }

    [Test]
    public void MissingFile_GivesEmptyTable_NoLine()
    {
        var owners = Load();
        Assert.That(owners.Count, Is.EqualTo(0));
        Assert.That(owners.FileExisted, Is.False);
        Assert.That(AllLogs, Is.Empty);
    }

    [Test]
    public void By_OutsideTheWrittenForms_IsDropped_AndTheNextWriteParses()
    {
        var owners = Loaded("version = 1\n\n" +
                            Entry(4, "\"a\\\"b\\\\c\"") + Entry(5, "\"x\\ny\"") + Entry(6, "\"Ben\"") +
                            Entry(7, "\"ben\""));
        Assert.That(owners.Count, Is.EqualTo(1));
        Assert.That(owners.Get(7), Is.Not.Null);

        owners.Claim(8, 14, "ben", 5);
        var again = Load();
        Assert.That(error, Is.Empty);
        Assert.That(again.Count, Is.EqualTo(2));
        Assert.That(again.Get(7), Is.Not.Null);
        Assert.That(again.Get(8), Is.Not.Null);
    }

    [Test]
    public void By_TheLongestAdminForm_RoundTrips()
    {
        var owners = Load();
        owners.Assign(3, 14, "admin:abcdefghijklmno", 0);
        Assert.That(Load().Get(3)!.By, Is.EqualTo("admin:abcdefghijklmno"));
    }

    [Test]
    public void By_OutsideTheForms_IsRefusedByTheWriter()
    {
        var owners = Load();
        Assert.Throws<ArgumentException>(() => owners.Claim(3, 14, "a b", 0));
        Assert.Throws<ArgumentException>(() => owners.Assign(3, 14, "Ben", 0));
        Assert.That(File.Exists(path), Is.False);
        Assert.That(owners.Count, Is.EqualTo(0));
    }

    [Test]
    public void DropNewerThan_KeepsTheEntryAtTheTick()
    {
        var owners = Load();
        owners.Claim(1, 14, "ben", 1000);
        owners.Claim(2, 14, "ben", 1234);
        owners.Claim(3, 14, "ben", 2000);
        Assert.That(owners.DropNewerThan(1234), Is.EqualTo(1));
        Assert.That(owners.Get(2), Is.Not.Null);
        Assert.That(owners.Get(3), Is.Null);
        Assert.That(info, Has.Some.EqualTo("Offline: removed the claim on map 3 (the command log was cut)."));
        Assert.That(Load().Count, Is.EqualTo(2));
    }

    [Test]
    public void Prune_RemovesOnlyGoneMapsBelowThePreviousJoinPoint()
    {
        var owners = Load();
        owners.Claim(3, 14, "ben", 100);
        owners.Claim(5, 14, "ben", 100);
        owners.Claim(6, 14, "ben", 600);
        Assert.That(owners.Prune(new[] { 3 }, 500), Is.EqualTo(1));
        Assert.That(owners.Get(5), Is.Null);
        Assert.That(owners.Get(6), Is.Not.Null);
        Assert.That(owners.Get(3), Is.Not.Null);
        Assert.That(info, Has.Some.EqualTo("Offline: removed the claim on map 5 (the map left the world)."));
        Assert.That(owners.Prune(new[] { 3 }, -1), Is.EqualTo(0));
    }

    [Test]
    public void FileSurvivesJoinPointAndLogWrites()
    {
        var server = Worlds.Server(dir.Path);
        var savedDir = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(savedDir);
        var owners = MapOwnership.Load(savedDir, () => Clock, () => 8);
        owners.Claim(3, 14, "ben", 10);
        var file = Path.Combine(savedDir, MapOwnership.FileName);
        var bytes = File.ReadAllBytes(file);

        server.persistence!.WriteJoinPoint(server.worldData, 100);
        server.persistence.WriteCommandLog(server.worldData, 150);
        server.persistence.CleanupTempFiles();
        Assert.That(File.ReadAllBytes(file), Is.EqualTo(bytes));
    }

    [Test]
    public void WriteFailure_LogsL413_KeepsTheEntry()
    {
        var blocked = Path.Combine(dir.Path, "blocked");
        File.WriteAllText(blocked, "x");
        var owners = MapOwnership.Load(blocked, () => Clock, () => 8);
        Assert.That(owners.Claim(3, 14, "ben", 10), Is.EqualTo(ClaimResult.Added));
        Assert.That(error, Has.Some.StartWith("Offline: could not write Saved/mapowners.toml: "));
        Assert.That(owners.Get(3), Is.Not.Null);
    }
}

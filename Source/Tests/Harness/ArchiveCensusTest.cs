using System.IO.Compression;
using System.Text;
using System.Xml;
using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

/// <summary>archive-census (world news design 8.3, row WM4): one line per entry of the spectator's archive in a dump,
/// with the colony its look targets name, and a count line.</summary>
[TestFixture]
public class ArchiveCensusTest
{
    private string temp = null!;

    [SetUp]
    public void SetUp()
    {
        temp = Path.Combine(Path.GetTempPath(), "mp-census-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(temp, true); }
        catch (IOException) { }
    }

    private const string MessageToCaravan =
        "<li Class=\"Message\"><def>NeutralEvent</def><ID>5</ID><text>The caravan arrived.</text>" +
        "<startingTick>1000</startingTick><lookTargets><targets><li>@WorldObject_13</li></targets></lookTargets>" +
        "<quest>null</quest></li>";

    private const string LetterWithoutTarget =
        "<li Class=\"ChoiceLetter\"><ID>6</ID><def>NeutralEvent</def><label>Aurora</label>" +
        "<lookTargets><targets /></lookTargets><arrivalTick>2000</arrivalTick></li>";

    // A save with factions 16 (colony A), 17 (the spectator) and 3 (a non-player faction), the caravan WorldObject_13
    // of faction 16, a settlement WorldObject_20 of faction 3 and colony A's map 0 (parent WorldObject_21 of faction
    // 16) holding the pawn Human40 without a faction. currentFactionId names whose archive lies under game/history.
    private static XmlDocument Dump(string spectatorEntries, int current = 17, string otherEntries = "")
    {
        var installed = current == 17 ? spectatorEntries : otherEntries;
        var keyed = current == 17 ? otherEntries : spectatorEntries;
        var otherKey = current == 17 ? 16 : 17;
        var xml =
            "<savegame><game>" +
            "<tickManager><ticksGame>3000</ticksGame></tickManager>" +
            "<history><archive><archivables>" + installed + "</archivables></archive></history>" +
            "<world>" +
            "<factionManager><allFactions>" +
            "<li><def>PlayerColony</def><loadID>16</loadID></li>" +
            "<li><def>PlayerColony</def><loadID>17</loadID></li>" +
            "<li><def>OutlanderCivil</def><loadID>3</loadID></li>" +
            "</allFactions></factionManager>" +
            "<worldObjects><worldObjects>" +
            "<li Class=\"Caravan\"><def>Caravan</def><tile>12,0</tile><ID>13</ID><faction>Faction_16</faction></li>" +
            "<li Class=\"Settlement\"><def>Settlement</def><tile>30,0</tile><ID>20</ID><faction>Faction_3</faction>" +
            "</li>" +
            "<li Class=\"Settlement\"><def>Settlement</def><tile>40,0</tile><ID>21</ID><faction>Faction_16</faction>" +
            "</li>" +
            "</worldObjects></worldObjects>" +
            "<mpWorldComp><timer>27119</timer><spectatorFaction>Faction_17</spectatorFaction>" +
            "<currentFactionId>" + current + "</currentFactionId>" +
            "<factionData><keys><li>" + otherKey + "</li></keys><values><li><factionId>" + otherKey +
            "</factionId><history><archive><archivables>" + keyed + "</archivables></archive></history></li>" +
            "</values></factionData></mpWorldComp>" +
            "</world>" +
            "<maps><li><uniqueID>0</uniqueID><mapInfo><parent>WorldObject_21</parent></mapInfo>" +
            "<things><thing Class=\"Pawn\"><def>Human</def><id>Human40</id><faction>null</faction></thing></things>" +
            "</li></maps>" +
            "</game></savegame>";
        var doc = new XmlDocument();
        doc.LoadXml(xml);
        return doc;
    }

    private static string Entry(int id, int tick, params string[] targets) =>
        "<li Class=\"Message\"><def>NeutralEvent</def><ID>" + id + "</ID><startingTick>" + tick +
        "</startingTick><lookTargets><targets>" + string.Concat(targets.Select(t => "<li>" + t + "</li>")) +
        "</targets></lookTargets></li>";

    [Test]
    public void EachSpectatorEntry_NamesTheColonyItsTargetsResolveTo()
    {
        ArchiveCensus.Lines(Dump(MessageToCaravan + LetterWithoutTarget), null).Should().Equal(
            "Message id=5 tick=1000 targets=@WorldObject_13 quest=- colony=16",
            "ChoiceLetter id=6 tick=2000 targets=- quest=- colony=none",
            "spectator entries=2 since=- naming a colony=1");
    }

    [Test]
    public void Since_CountsOnlyEntriesCreatedAtOrAfterIt()
    {
        ArchiveCensus.Lines(Dump(MessageToCaravan + LetterWithoutTarget), 1001).Should().Equal(
            "ChoiceLetter id=6 tick=2000 targets=- quest=- colony=none",
            "spectator entries=1 since=1001 naming a colony=0");
        ArchiveCensus.Lines(Dump(MessageToCaravan + LetterWithoutTarget), 1000).Last().Should()
            .Be("spectator entries=2 since=1000 naming a colony=1");
    }

    [Test]
    public void TheSpectatorsArchive_IsReadFromTheFactionDataWhenAnotherFactionIsInstalled()
    {
        var lines = ArchiveCensus.Lines(Dump(MessageToCaravan, current: 16, otherEntries: LetterWithoutTarget), null);

        lines.Should().Equal(
            "Message id=5 tick=1000 targets=@WorldObject_13 quest=- colony=16",
            "spectator entries=1 since=- naming a colony=1");
    }

    [Test]
    public void AThingWithoutAFaction_NamesTheColonyOfItsMap()
    {
        ArchiveCensus.Lines(Dump(Entry(7, 10, "Thing_Human40")), null)[0].Should()
            .Be("Message id=7 tick=10 targets=Thing_Human40 quest=- colony=16");
    }

    [Test]
    public void ACell_NamesTheColonyOfItsMap_AndTheTargetsLoseTheirSpaces()
    {
        ArchiveCensus.Lines(Dump(Entry(8, 10, "(5, 0, 7), Map_0")), null)[0].Should()
            .Be("Message id=8 tick=10 targets=(5,0,7),Map_0 quest=- colony=16");
    }

    [Test]
    public void ATile_NamesTheColonyOfAWorldObjectOnIt()
    {
        ArchiveCensus.Lines(Dump(Entry(9, 10, "12,0")), null)[0].Should().EndWith("colony=16");
        ArchiveCensus.Lines(Dump(Entry(9, 10, "30,0")), null)[0].Should().EndWith("colony=none");
    }

    [Test]
    public void TheSpectatorAndOtherFactions_AreNoColony()
    {
        var otherSettlement = "<li Class=\"Message\"><def>NeutralEvent</def><ID>4</ID><lookTargets><targets>" +
                            "<li>@WorldObject_20</li></targets></lookTargets></li>";

        ArchiveCensus.Lines(Dump(otherSettlement), null).Should().Equal(
            "Message id=4 tick=0 targets=@WorldObject_20 quest=- colony=none",
            "spectator entries=1 since=- naming a colony=0");
    }

    [Test]
    public void AnUnresolvedTarget_IsAQuestionMark_UnlessAnotherTargetNamesAColony()
    {
        ArchiveCensus.Lines(Dump(Entry(10, 10, "@WorldObject_99")), null)[0].Should().EndWith("colony=?");
        ArchiveCensus.Lines(Dump(Entry(11, 10, "Thing_Steel1", "(1, 0, 1), Map_5")), null)[0].Should()
            .EndWith("colony=?");
        ArchiveCensus.Lines(Dump(Entry(12, 10, "@WorldObject_99", "@WorldObject_13")), null)[0].Should()
            .Be("Message id=12 tick=10 targets=@WorldObject_99;@WorldObject_13 quest=- colony=16");
    }

    [Test]
    public void TheQuest_IsShownByItsReference()
    {
        var questLetter = "<li Class=\"ChoiceLetter\"><ID>14</ID><arrivalTick>50</arrivalTick><quest>Quest_3</quest>" +
                          "</li>";

        ArchiveCensus.Lines(Dump(questLetter), null)[0].Should()
            .Be("ChoiceLetter id=14 tick=50 targets=- quest=Quest_3 colony=none");
    }

    [Test]
    public void ADumpWithoutASpectator_SaysSo()
    {
        var doc = new XmlDocument();
        doc.LoadXml("<savegame><game><world /></game></savegame>");

        ArchiveCensus.Lines(doc, null).Should().Equal(
            "no spectator archive in the dump",
            "spectator entries=0 since=- naming a colony=0");
    }

    [Test]
    public void TheClock_IsTheDumpsGameTickAndTimer()
    {
        ArchiveCensus.Clock(Dump("")).Should().Be("tick=3000 timer=27119");
    }

    private void WriteGzip(string path, XmlDocument doc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        using var gz = new GZipStream(file, CompressionMode.Compress);
        var bytes = Encoding.UTF8.GetBytes(doc.OuterXml);
        gz.Write(bytes, 0, bytes.Length);
    }

    private (int code, string text) Run(params string[] args)
    {
        var output = new StringWriter();
        var code = HarnessMain.Run(new[] { "archive-census" }.Concat(args).Concat(new[] { "--root", temp }).ToArray(),
            output);
        return (code, output.ToString().Replace("\r\n", "\n"));
    }

    [Test]
    public void TheVerb_ListsEveryDumpOfARunFolder_AndPasses()
    {
        var run = Path.Combine(temp, "run1");
        WriteGzip(Path.Combine(run, "a", "harness", "save-21000.xml.gz"), Dump(MessageToCaravan));
        WriteGzip(Path.Combine(run, "b", "harness", "save-21000.xml.gz"), Dump(LetterWithoutTarget));
        WriteGzip(Path.Combine(run, "server", "Saved", "world.dat"), Dump(MessageToCaravan + LetterWithoutTarget));
        File.WriteAllText(Path.Combine(run, "a", "harness", "save-21000.sha"), "");

        var (code, text) = Run(run, "500");

        code.Should().Be(ExitCodes.Pass);
        text.Should().Be(
            "dump " + Path.Combine("a", "harness", "save-21000.xml.gz") + " tick=3000 timer=27119\n" +
            "Message id=5 tick=1000 targets=@WorldObject_13 quest=- colony=16\n" +
            "spectator entries=1 since=500 naming a colony=1\n" +
            "dump " + Path.Combine("b", "harness", "save-21000.xml.gz") + " tick=3000 timer=27119\n" +
            "ChoiceLetter id=6 tick=2000 targets=- quest=- colony=none\n" +
            "spectator entries=1 since=500 naming a colony=0\n" +
            "dump " + Path.Combine("server", "Saved", "world.dat") + " tick=3000 timer=27119\n" +
            "Message id=5 tick=1000 targets=@WorldObject_13 quest=- colony=16\n" +
            "ChoiceLetter id=6 tick=2000 targets=- quest=- colony=none\n" +
            "spectator entries=2 since=500 naming a colony=1\n");
    }

    [Test]
    public void TheVerb_ReadsOneDump_AndASeedZip()
    {
        var dump = Path.Combine(temp, "save-9600.xml.gz");
        WriteGzip(dump, Dump(LetterWithoutTarget));
        Run(dump).text.Should().EndWith("spectator entries=1 since=- naming a colony=0\n");

        var zipPath = Path.Combine(temp, "seed.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        using (var entry = zip.CreateEntry("world/000_save").Open())
        {
            var bytes = Encoding.UTF8.GetBytes(Dump(MessageToCaravan).OuterXml);
            entry.Write(bytes, 0, bytes.Length);
        }

        var (code, text) = Run(zipPath);
        code.Should().Be(ExitCodes.Pass);
        text.Should().StartWith("dump " + zipPath + " tick=3000 timer=27119\n")
            .And.EndWith("spectator entries=1 since=- naming a colony=1\n");
    }

    [Test]
    public void TheVerb_RefusesBadArguments()
    {
        Run().code.Should().Be(ExitCodes.Error);
        Run(Path.Combine(temp, "missing")).code.Should().Be(ExitCodes.Error);
        Run(temp, "soon").code.Should().Be(ExitCodes.Error);
        var (code, text) = Run(temp);
        code.Should().Be(ExitCodes.Error);
        text.Should().Contain("no dump");
    }

    [Test]
    public void TheVerb_IsListedWithItsUsage()
    {
        var output = new StringWriter();
        HarnessMain.Run(new[] { "help" }, output);

        output.ToString().Should().Contain("archive-census").And.Contain(ArchiveCensusVerb.Usage);
    }
}

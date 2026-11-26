using System.Security.Cryptography;
using System.Text;
using System.Xml;
using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class SaveElementsTest
{
    private static XmlDocument Doc(string xml)
    {
        var doc = new XmlDocument();
        doc.LoadXml(xml);
        return doc;
    }

    private static readonly byte[] Session = { 1, 2, 3 };

    [Test]
    public void Of_NamesGameWorldAndMapChildren()
    {
        var doc = Doc("<savegame><meta/><game><currentMapIndex>0</currentMapIndex><info/><world><grid/>" +
                      "<factionManager/></world><maps><li><uniqueID>0</uniqueID><things/></li>" +
                      "<li><uniqueID>3</uniqueID><things/></li></maps><camera/></game></savegame>");

        var paths = SaveElements.Of(doc, Session).Select(e => e.Key).ToList();

        paths.Should().Equal("game/currentMapIndex", "game/info", "world/grid", "world/factionManager",
            "maps/0/uniqueID", "maps/0/things", "maps/3/uniqueID", "maps/3/things", "game/camera", "session");
    }

    [Test]
    public void Of_RepeatedNamesGetAnIndex()
    {
        var doc = Doc("<savegame><game><li/><li/><li/></game></savegame>");

        var paths = SaveElements.Of(doc, Session).Select(e => e.Key).ToList();

        paths.Should().Equal("game/li", "game/li[1]", "game/li[2]", "session");
    }

    [Test]
    public void Of_ADocumentWithoutAGameNode_Throws()
    {
        var doc = Doc("<savegame><meta/></savegame>");

        var act = () => SaveElements.Of(doc, Session);

        act.Should().Throw<InvalidDataException>().WithMessage("the save document has no game node");
    }

    [Test]
    public void Of_AMapWithoutAUniqueId_Throws()
    {
        var doc = Doc("<savegame><game><maps><li><uniqueID>0</uniqueID><things/></li><li><things/></li></maps>" +
            "</game></savegame>");

        var act = () => SaveElements.Of(doc, Session);

        act.Should().Throw<InvalidDataException>().WithMessage("map 2 of the save document has no uniqueID");
    }

    [Test]
    public void Of_SessionBytesAreCarriedAsGiven()
    {
        var doc = Doc("<savegame><game><info/></game></savegame>");

        SaveElements.Of(doc, Session).Last().Value.Should().Equal(Session);
    }

    [Test]
    public void ShaFile_IsTheSha256OfTheOuterXml()
    {
        var doc = Doc("<savegame><game><info><a>1</a></info></game></savegame>");
        var elements = SaveElements.Of(doc, Session);
        var outer = doc.DocumentElement!["game"]!["info"]!.OuterXml;
        var hex = BitConverter.ToString(SHA256.HashData(Encoding.UTF8.GetBytes(outer)))
            .Replace("-", "").ToLowerInvariant();

        var text = SaveElements.ShaFile(elements);

        text.Split('\n')[0].Should().Be("game/info " + hex);
        text.Should().EndWith("\n");
    }

    [Test]
    public void ShaFile_RoundTripsThroughReadSha()
    {
        var doc = Doc("<savegame><game><info/><world><grid/></world><li/><li/></game></savegame>");
        var elements = SaveElements.Of(doc, Session);

        var back = SaveElements.ReadSha(SaveElements.ShaFile(elements));

        back.Select(e => e.Key).Should().Equal(elements.Select(e => e.Key));
        back.All(e => e.Value.Length == 64).Should().BeTrue();
        back.Select(e => e.Value).Should().Equal(elements.Select(e => HexOfSha256(e.Value)));
    }

    private static string HexOfSha256(byte[] bytes) =>
        BitConverter.ToString(SHA256.HashData(bytes)).Replace("-", "").ToLowerInvariant();

    [Test]
    public void Of_RestartsTheIndexCounterForEachParent()
    {
        var doc = Doc("<savegame><game><li/><li/><world><li/><li/></world><maps>" +
                      "<li><uniqueID>0</uniqueID><li/><li/></li>" +
                      "<li><uniqueID>1</uniqueID><li/></li></maps></game></savegame>");

        var paths = SaveElements.Of(doc, Session).Select(e => e.Key).ToList();

        paths.Should().Equal("game/li", "game/li[1]", "world/li", "world/li[1]", "maps/0/uniqueID", "maps/0/li",
            "maps/0/li[1]", "maps/1/uniqueID", "maps/1/li", "session");
    }

    // game/info as the rig hashed it in Task 17 row 2 (A and B at checkpoint 6000): only the play time differs.
    private const string InfoTail = "<startingTile>3049,0</startingTile><startingAndOptionalPawns>" +
        "<li>Thing_Human141</li><li>Thing_Human145</li><li>Thing_Human149</li></startingAndOptionalPawns></info>";

    private static string InfoWithPlayTime(string playTime) =>
        "<info><realPlayTimeInteracting>" + playTime + "</realPlayTimeInteracting>" + InfoTail;

    private static string InfoHex(string info) =>
        SaveElements.ReadSha(SaveElements.ShaFile(SaveElements.Of(Doc("<savegame><game>" + info + "</game></savegame>"),
            Session))).Single(e => e.Key == "game/info").Value;

    [Test]
    public void Of_DropsRealPlayTimeFromGameInfo()
    {
        // The rig's own hashes of the two elements before the drop (row 2, save-6000.sha of A and B).
        HexOfSha256(Encoding.UTF8.GetBytes(InfoWithPlayTime("77.3745728")))
            .Should().Be("376ed4be444a1b92af01f649439caaf86a500f4e1755d9cea519a93881024a26");
        HexOfSha256(Encoding.UTF8.GetBytes(InfoWithPlayTime("76.9989548")))
            .Should().Be("7f6bff64a081be80b590f7249a9b39c3db69dfc5ad4c347b1c6ce37b9128616d");

        var a = InfoHex(InfoWithPlayTime("77.3745728"));
        var b = InfoHex(InfoWithPlayTime("76.9989548"));

        a.Should().Be(b);
        a.Should().Be(InfoHex("<info>" + InfoTail));
        a.Should().Be("9e4dd0a4cc28f890eed1ec72efa563c1399b596066c9f5027b74fbc229434d02");
    }

    [TestCase("<startingTile>3049,0</startingTile>", "<startingTile>2113,0</startingTile>")]
    [TestCase("<li>Thing_Human141</li>", "<li>null</li>")]
    [TestCase("<info>", "<info><permadeathMode>True</permadeathMode>")]
    [TestCase("<info>", "<info><permadeathModeUniqueName>Colony (Commitment)</permadeathModeUniqueName>")]
    public void Of_KeepsTheOtherGameInfoFields(string from, string to)
    {
        var info = InfoWithPlayTime("77.3745728");

        InfoHex(info.Replace(from, to)).Should().NotBe(InfoHex(info));
    }

    [Test]
    public void Of_DropsThePlayTimeOnlyUnderGameInfo()
    {
        string Xml(string t) => "<savegame><game><info/><world><info><realPlayTimeInteracting>" + t +
                                "</realPlayTimeInteracting></info></world><maps><li><uniqueID>0</uniqueID><info>" +
                                "<realPlayTimeInteracting>" + t + "</realPlayTimeInteracting></info></li></maps>" +
                                "</game></savegame>";

        var a = SaveElements.Of(Doc(Xml("1")), Session).ToDictionary(e => e.Key, e => HexOfSha256(e.Value));
        var b = SaveElements.Of(Doc(Xml("2")), Session).ToDictionary(e => e.Key, e => HexOfSha256(e.Value));

        a["world/info"].Should().NotBe(b["world/info"]);
        a["maps/0/info"].Should().NotBe(b["maps/0/info"]);
    }

    [Test]
    public void Of_RemovesThePlayTimeFromTheDocument()
    {
        var doc = Doc("<savegame><game>" + InfoWithPlayTime("20.2302704") + "</game></savegame>");

        SaveElements.Of(doc, Session);

        doc.OuterXml.Should().Be("<savegame><game><info>" + InfoTail + "</game></savegame>");
    }

    [Test]
    public void Of_ADocumentWithoutThePlayTimeIsUnchanged()
    {
        var xml = "<savegame><game><info>" + InfoTail + "<currentMapIndex>0</currentMapIndex></game></savegame>";
        var doc = Doc(xml);

        SaveElements.Of(doc, Session);

        doc.OuterXml.Should().Be(xml);
    }

    // Field order as Verse.Message.ExposeData writes them; a letter as Verse.Letter and ChoiceLetter write them.
    private static string Message(int id, string time, int frame, int tick) =>
        "<li Class=\"Message\"><def>SituationResolved</def><ID>" + id + "</ID>" +
        "<text>MacCruz is no longer on an insulting spree.</text><startingTime>" + time + "</startingTime>" +
        "<startingFrame>" + frame + "</startingFrame><startingTick>" + tick + "</startingTick>" +
        "<lookTargets><targets><li>Thing_Human7425</li></targets></lookTargets><quest>Quest_1</quest></li>";

    private const string Letter =
        "<li Class=\"StandardLetter\"><ID>1</ID><def>NegativeEvent</def><label>Insulting spree: MacCruz</label>" +
        "<arrivalTick>98624</arrivalTick><title>Insulting spree: MacCruz</title><text>t</text></li>";

    private static string History(string archivables) =>
        "<archive><archivables>" + archivables + "</archivables><pinnedArchivables /></archive>" +
        "<autoRecorderGroups /><historyEventsManager />";

    // The current faction's history under game and, with several factions, each other faction's under mpWorldComp.
    private static XmlDocument ArchiveSave(string gameArchive, string factionArchive) =>
        Doc("<savegame><game><history>" + History(gameArchive) + "</history><world><mpWorldComp>" +
            "<timer>27119</timer><currentFactionId>16</currentFactionId><factionData><keys><li>17</li><li>18</li>" +
            "</keys><values><li><factionId>17</factionId><history>" + History("") + "</history></li><li>" +
            "<factionId>18</factionId><history>" + History(factionArchive) + "</history></li></values></factionData>" +
            "<sessions /></mpWorldComp></world></game></savegame>");

    private static Dictionary<string, string> Hashes(XmlDocument doc) =>
        SaveElements.ReadSha(SaveElements.ShaFile(SaveElements.Of(doc, Session))).ToDictionary(e => e.Key, e => e.Value);

    [Test]
    public void Of_MessageTimersOfTwoInstances_HashEqual()
    {
        var a = ArchiveSave(Letter + Message(3, "412.7731", 20114, 190001), Message(4, "418.0216", 20447, 191500));
        var b = ArchiveSave(Letter + Message(3, "388.9054", 18890, 190001), Message(4, "391.5502", 19003, 191500));

        var ha = Hashes(a);
        var hb = Hashes(b);

        ha["game/history"].Should().Be(hb["game/history"]);
        ha["world/mpWorldComp"].Should().Be(hb["world/mpWorldComp"]);
    }

    [Test]
    public void Of_RemovesOnlyTheTwoMessageTimers()
    {
        var doc = ArchiveSave(Message(3, "412.7731", 20114, 190001), Message(4, "418.0216", 20447, 191500));

        SaveElements.Of(doc, Session);

        var messages = doc.SelectNodes("//archivables/li[@Class='Message']")!.Cast<XmlElement>().ToList();
        messages.Should().HaveCount(2);
        foreach (var message in messages)
            message.ChildNodes.Cast<XmlElement>().Select(e => e.Name).Should()
                .Equal("def", "ID", "text", "startingTick", "lookTargets", "quest");
    }

    [TestCase("tick")]
    [TestCase("id")]
    [TestCase("text")]
    [TestCase("def")]
    [TestCase("look")]
    [TestCase("quest")]
    [TestCase("letter")]
    public void Of_OtherFieldsOfTheArchive_StillDiffer(string field)
    {
        var a = ArchiveSave(Letter + Message(3, "1", 1, 190001), "");
        var b = field switch
        {
            "tick" => ArchiveSave(Letter + Message(3, "2", 2, 190002), ""),
            "id" => ArchiveSave(Letter + Message(4, "2", 2, 190001), ""),
            "text" => ArchiveSave(Letter + Message(3, "2", 2, 190001).Replace("spree.", "rampage."), ""),
            "def" => ArchiveSave(Letter + Message(3, "2", 2, 190001).Replace("SituationResolved", "Other"), ""),
            "look" => ArchiveSave(Letter + Message(3, "2", 2, 190001).Replace("Human7425", "Human7426"), ""),
            "quest" => ArchiveSave(Letter + Message(3, "2", 2, 190001).Replace("Quest_1", "Quest_2"), ""),
            _ => ArchiveSave(Letter.Replace("98624", "98625") + Message(3, "2", 2, 190001), ""),
        };

        Hashes(a)["game/history"].Should().NotBe(Hashes(b)["game/history"]);
    }

    [Test]
    public void Of_AFactionHistoryMessage_OtherFieldsStillDiffer()
    {
        var a = ArchiveSave("", Message(4, "1", 1, 191500));
        var b = ArchiveSave("", Message(4, "2", 2, 191501));

        Hashes(a)["world/mpWorldComp"].Should().NotBe(Hashes(b)["world/mpWorldComp"]);
    }

    [Test]
    public void Of_ALetterKeepsEveryField()
    {
        var letter = Letter.Replace("<text>", "<startingTime>5</startingTime><startingFrame>6</startingFrame><text>");
        var doc = ArchiveSave(letter, letter);

        SaveElements.Of(doc, Session);

        doc.SelectNodes("//archivables/li[@Class='StandardLetter']/startingTime")!.Count.Should().Be(2);
        doc.SelectNodes("//archivables/li[@Class='StandardLetter']/startingFrame")!.Count.Should().Be(2);
    }

    [Test]
    public void Of_AMessageOutsideTheArchives_KeepsItsTimers()
    {
        var a = Doc("<savegame><game><x><li Class=\"Message\"><startingTime>1</startingTime></li></x>" +
                    "<history><archive><archivables><li Class=\"ModArchivable\"><startingTime>1</startingTime></li>" +
                    "</archivables></archive></history></game></savegame>");
        var b = Doc(a.OuterXml.Replace(">1<", ">2<"));

        var ha = Hashes(a);
        var hb = Hashes(b);

        ha["game/x"].Should().NotBe(hb["game/x"]);
        ha["game/history"].Should().NotBe(hb["game/history"]);
    }

    // Field order as Verse.LetterStack.ExposeData writes them: letters (Reference), then letterQueue (Deep).
    private static XmlDocument LetterStackSave(string letters, string queue) =>
        Doc("<savegame><game><info /><letterStack><letters>" + letters + "</letters><letterQueue>" + queue +
            "</letterQueue></letterStack></game></savegame>");

    [Test]
    public void Of_TheLettersOfTheStackOfTwoFactions_HashEqual()
    {
        var a = LetterStackSave("<li>Letter_1</li><li>Letter_2</li>", "<li Class=\"Letter\"><ID>9</ID></li>");
        var b = LetterStackSave("<li>Letter_2</li>", "<li Class=\"Letter\"><ID>9</ID></li>");

        Hashes(a)["game/letterStack"].Should().Be(Hashes(b)["game/letterStack"]);
    }

    [Test]
    public void Of_ALetterQueueThatDiffers_StillChangesTheLetterStack()
    {
        var a = LetterStackSave("<li>Letter_1</li>", "<li Class=\"Letter\"><ID>9</ID></li>");
        var b = LetterStackSave("<li>Letter_1</li>", "<li Class=\"Letter\"><ID>10</ID></li>");
        var c = LetterStackSave("<li>Letter_1</li>", "");

        Hashes(a)["game/letterStack"].Should().NotBe(Hashes(b)["game/letterStack"]);
        Hashes(a)["game/letterStack"].Should().NotBe(Hashes(c)["game/letterStack"]);
    }

    [Test]
    public void Of_RemovesOnlyTheLettersOfTheStack()
    {
        var doc = LetterStackSave("<li>Letter_1</li>", "<li Class=\"Letter\"><ID>9</ID></li>");

        SaveElements.Of(doc, Session);

        doc.SelectSingleNode("/savegame/game/letterStack/letters").Should().BeNull();
        doc.SelectSingleNode("/savegame/game/letterStack/letterQueue/li/ID")!.InnerText.Should().Be("9");
    }

    [Test]
    public void Of_ALettersNodeElsewhere_StaysHashed()
    {
        var a = Doc("<savegame><game><x><letters><li>1</li></letters></x></game></savegame>");
        var b = Doc("<savegame><game><x><letters><li>2</li></letters></x></game></savegame>");

        Hashes(a)["game/x"].Should().NotBe(Hashes(b)["game/x"]);
    }

    [Test]
    public void ReadSha_ReadsACrLfLineAndSkipsALineWithoutASpace()
    {
        var back = SaveElements.ReadSha("game/info abc\r\nnospace\r\n\r\nworld/grid def\r\n");

        back.Select(e => (e.Key, e.Value)).Should().Equal(("game/info", "abc"), ("world/grid", "def"));
    }
}

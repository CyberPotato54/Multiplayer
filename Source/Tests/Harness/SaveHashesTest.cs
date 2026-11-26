using System.IO.Compression;
using System.Text;
using System.Xml;
using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class SaveHashesTest
{
    private string temp = null!;

    [SetUp]
    public void SetUp()
    {
        temp = Path.Combine(Path.GetTempPath(), "mp-savehash-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(temp, true); }
        catch (IOException) { }
    }

    private static string RepositoryFile(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "tools", "harness", name);
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException(name);
    }

    private static KeyValuePair<string, string> P(string path, string hash) => new(path, hash);

    private static XmlDocument Doc(string xml)
    {
        var doc = new XmlDocument();
        doc.LoadXml(xml);
        return doc;
    }

    [Test]
    public void IgnoreList_RepositoryFileMatchesTheCurrentMapIndex()
    {
        var list = SaveIgnoreList.Load(RepositoryFile(SaveIgnoreList.FileName));

        list.Ignores("game/currentMapIndex").Should().BeTrue();
        list.Ignores("game/info").Should().BeFalse();
    }

    [Test]
    public void IgnoreList_RepositoryFileHoldsTheViewStateOfEachInstance()
    {
        var list = SaveIgnoreList.Load(RepositoryFile(SaveIgnoreList.FileName));

        list.Ignores("game/cameraMap").Should().BeTrue();
        list.Ignores("maps/0/rememberedCameraPos").Should().BeTrue();
        list.Ignores("maps/12/rememberedCameraPos").Should().BeTrue();
        list.Ignores("game/letterStack").Should().BeFalse();
        list.Ignores("game/cameraMap[1]").Should().BeFalse();
        list.Ignores("maps/x/rememberedCameraPos").Should().BeFalse();
        list.Ignores("maps/0/rememberedCameraPosition").Should().BeFalse();
        list.Ignores("game/history").Should().BeFalse();
        list.Ignores("maps/0/things").Should().BeFalse();
        list.Ignores("world/factionManager").Should().BeFalse();
        list.Entries.Should().HaveCount(3);
    }

    [Test]
    public void IgnoreList_RejectsALineWithoutABar()
    {
        var act = () => SaveIgnoreList.Parse("no bar here\n");

        act.Should().Throw<SaveIgnoreException>().WithMessage("line 1:*");
    }

    [Test]
    public void IgnoreList_SkipsCommentsAndBlankLines_AndRejectsABadRegex()
    {
        SaveIgnoreList.Parse("# header\n\nwhy | ^game/x$\n").Entries.Should().ContainSingle();

        var act = () => SaveIgnoreList.Parse("# header\nwhy | (\n");

        act.Should().Throw<SaveIgnoreException>().WithMessage("line 2:*");
    }

    [Test]
    public void IgnoreList_MissingFileIsEmpty()
    {
        SaveIgnoreList.Load(Path.Combine(temp, "none.txt")).Entries.Should().BeEmpty();
    }

    [Test]
    public void Differs_LeavesOutIgnoredPathsAndNamesOneSidedOnes()
    {
        var ignore = SaveIgnoreList.Parse("local | ^game/currentMapIndex$\n");
        var a = new[] { P("game/currentMapIndex", "1"), P("game/info", "2"), P("world/grid", "3"), P("session", "9") };
        var b = new[]
        {
            P("game/currentMapIndex", "7"), P("game/info", "2"), P("world/grid", "4"), P("session", "9"),
            P("maps/0/things", "5")
        };

        SaveHashes.Differs(a, b, ignore).Should().Equal("world/grid", "maps/0/things");
    }

    [Test]
    public void Differs_NamesAPathOnlyAHas()
    {
        var a = new[] { P("game/info", "2"), P("game/extra", "3") };
        var b = new[] { P("game/info", "2") };

        SaveHashes.Differs(a, b, SaveIgnoreList.Parse("")).Should().Equal("game/extra");
    }

    [Test]
    public void FirstXmlDifference_NamesTheDescendant()
    {
        var a = Doc("<savegame><game><maps><li><uniqueID>0</uniqueID><things><li><def>Steel</def>" +
                    "<stackCount>7</stackCount></li></things></li></maps></game></savegame>");
        var b = Doc("<savegame><game><maps><li><uniqueID>0</uniqueID><things><li><def>Steel</def>" +
                    "<stackCount>8</stackCount></li></things></li></maps></game></savegame>");

        SaveHashes.FirstXmlDifference(a, b, "maps/0/things").Should().Be("things/li/stackCount: 7 | 8");
    }

    [Test]
    public void FirstXmlDifference_FindsGameAndWorldElements_AndEqualIsNull()
    {
        var a = Doc("<savegame><game><info>x</info><world><factionManager><n>1</n></factionManager></world></game></savegame>");
        var b = Doc("<savegame><game><info>x</info><world><factionManager><n>2</n></factionManager></world></game></savegame>");

        SaveHashes.FirstXmlDifference(a, b, "world/factionManager").Should().Be("factionManager/n: 1 | 2");
        SaveHashes.FirstXmlDifference(a, b, "game/info").Should().BeNull();
    }

    [Test]
    public void FirstXmlDifference_CutsLongTextsAt200Characters()
    {
        var a = Doc($"<savegame><game><info>{new string('a', 500)}</info></game></savegame>");
        var b = Doc($"<savegame><game><info>{new string('b', 500)}</info></game></savegame>");

        var text = SaveHashes.FirstXmlDifference(a, b, "game/info")!;

        text.Should().Be($"info: {new string('a', 200)} | {new string('b', 200)}");
    }

    private void RunWithVerdict(string name, string scenario, string result, string mod)
    {
        var runs = Path.Combine(temp, "runs", name);
        Directory.CreateDirectory(runs);
        File.WriteAllText(Path.Combine(runs, "verdict.json"),
            "{\"schema\":2,\"scenario\":\"" + scenario + "\",\"result\":\"" + result + "\",\"build\":{\"mod\":\"" + mod +
            "\"}}");
    }

    [Test]
    public void CheckpointTrust_FindsAPassingH2OfTheSameBuild()
    {
        RunWithVerdict("20261116-000001-replay", "replay-h2", "pass", "abc1234");
        var layout = new RunLayout(temp);

        CheckpointTrust.IsTrusted(layout, "abc1234").Should().BeTrue();
        CheckpointTrust.IsTrusted(layout, "def5678").Should().BeFalse();
    }

    [Test]
    public void CheckpointTrust_RefusesADesyncedOrOtherRun_AndSurvivesBadJson()
    {
        RunWithVerdict("r1", "replay-h2", "desync", "abc1234");
        RunWithVerdict("r2", "pair-run", "pass", "abc1234");
        var bad = Path.Combine(temp, "runs", "r3");
        Directory.CreateDirectory(bad);
        File.WriteAllText(Path.Combine(bad, "verdict.json"), "{ not json");

        CheckpointTrust.IsTrusted(new RunLayout(temp), "abc1234").Should().BeFalse();
        CheckpointTrust.IsTrusted(new RunLayout(Path.Combine(temp, "nothing")), "abc1234").Should().BeFalse();
    }

    [Test]
    public void SaveDiffVerb_PrintsTheDifferingElements()
    {
        var a = Path.Combine(temp, "a.sha");
        var b = Path.Combine(temp, "b.sha");
        File.WriteAllText(a, "game/info 11\nworld/factionManager 22\nsession 33\n");
        File.WriteAllText(b, "game/info 11\nworld/factionManager 99\nsession 33\n");
        var output = new StringWriter();

        var code = HarnessMain.Run(new[] { "savediff", a, b }, output);

        code.Should().Be(1);
        output.ToString().Should().Contain("differs world/factionManager").And.NotContain("differs game/info");
    }

    [Test]
    public void SaveDiffVerb_EqualFilesExitZero_AndCountElements()
    {
        var a = Path.Combine(temp, "a.sha");
        var b = Path.Combine(temp, "b.sha");
        File.WriteAllText(a, "game/info 11\ngame/currentMapIndex 1\n");
        File.WriteAllText(b, "game/info 11\ngame/currentMapIndex 2\n");
        var output = new StringWriter();

        var code = HarnessMain.Run(new[] { "savediff", a, b }, output);

        code.Should().Be(0);
        output.ToString().Should().Contain("equal over 1 elements (1 ignored)");
    }

    [Test]
    public void SaveDiffVerb_WithDumps_NamesTheFirstXmlDifference()
    {
        var a = Path.Combine(temp, "a.sha");
        var b = Path.Combine(temp, "b.sha");
        File.WriteAllText(a, "world/factionManager 22\n");
        File.WriteAllText(b, "world/factionManager 99\n");
        var da = Path.Combine(temp, "a.xml.gz");
        var db = Path.Combine(temp, "b.xml.gz");
        WriteGz(da, "<savegame><game><world><factionManager><n>1</n></factionManager></world></game></savegame>");
        WriteGz(db, "<savegame><game><world><factionManager><n>2</n></factionManager></world></game></savegame>");
        var output = new StringWriter();

        var code = HarnessMain.Run(new[] { "savediff", a, b, da, db }, output);

        code.Should().Be(1);
        output.ToString().Should().Contain("differs world/factionManager: factionManager/n: 1 | 2");
    }

    [Test]
    public void SaveDiffVerb_MissingFileAndBadCount_ExitThree()
    {
        var a = Path.Combine(temp, "a.sha");
        File.WriteAllText(a, "game/info 1\n");

        HarnessMain.Run(new[] { "savediff", a, Path.Combine(temp, "none.sha") }, new StringWriter()).Should().Be(3);
        HarnessMain.Run(new[] { "savediff", a }, new StringWriter()).Should().Be(3);
        HarnessMain.Run(new[] { "savediff", a, a, a }, new StringWriter()).Should().Be(3);
    }

    private static void WriteGz(string path, string xml)
    {
        using var file = File.Create(path);
        using var gz = new GZipStream(file, CompressionMode.Compress);
        var bytes = Encoding.UTF8.GetBytes(xml);
        gz.Write(bytes, 0, bytes.Length);
    }
}

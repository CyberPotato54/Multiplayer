using System.Text;
using Multiplayer.Common;

namespace Tests;

// Plan M task 1: the owner's exported mod list read as a planned list.
[TestFixture]
public class PlannedModListFileTest
{
    private const string RimPyShape = """
<?xml version="1.0" encoding="utf-8"?>
<ModsConfigData>
    <version>1.6.4871 rev590</version>
    <activeMods>
        <li>zetrith.prepatcher</li>
        <li>brrainz.harmony</li>
        <li>ludeon.rimworld</li>
        <li>ludeon.rimworld.biotech</li>
        <li>rwmt.multiplayer</li>
        <li>rwmt.multiplayercompatibility</li>
        <li>example.alpha</li>
        <li>7example.beta.11</li>
    </activeMods>
    <knownExpansions>
        <li>ludeon.rimworld</li>
        <li>ludeon.rimworld.odyssey</li>
    </knownExpansions>
</ModsConfigData>
""";

    private static readonly string[] RimPyIds =
    {
        "zetrith.prepatcher", "brrainz.harmony", "ludeon.rimworld", "ludeon.rimworld.biotech",
        "LordRevan.Multiplayer", "rwmt.multiplayercompatibility", "example.alpha", "7example.beta.11"
    };

    private static PlannedListRead ReadActive(params string[] ids) =>
        PlannedModListFile.Parse(Encoding.UTF8.GetBytes(
            "<ModsConfigData><activeMods>" + string.Concat(ids.Select(i => $"<li>{i}</li>")) +
            "</activeMods></ModsConfigData>"));

    [Test]
    public void ModsConfigData_ReadsActiveModsInOrder_MapsTheUpstreamId_AndIgnoresKnownExpansions()
    {
        var read = PlannedModListFile.Parse(Encoding.UTF8.GetBytes(RimPyShape));
        Assert.That(read.Refused, Is.False);
        Assert.That(read.Mods.Select(m => m.PackageId), Is.EqualTo(RimPyIds));
        Assert.That(read.Mods.All(m => m.Name == null), Is.True);
        Assert.That(read.Lines, Is.EqualTo(new[]
        {
            "Mods: the planned list names rwmt.multiplayer. This server's Multiplayer mod is LordRevan.Multiplayer, " +
            "so the list uses that."
        }));
    }

    [Test]
    public void Rml_ReadsIdsAndNamesByIndex_AndIgnoresTheMetaHeader()
    {
        const string rml = """
<?xml version="1.0" encoding="utf-8"?>
<savedModList>
    <meta>
        <gameVersion>1.6.4871 rev590</gameVersion>
        <modIds>
            <li>other.one</li>
            <li>other.two</li>
        </modIds>
        <modNames>
            <li>Other One</li>
        </modNames>
    </meta>
    <modList>
        <ids>
            <li>a.one</li>
            <li>b.two</li>
            <li>c.three</li>
        </ids>
        <names>
            <li>One</li>
            <li>Two</li>
        </names>
    </modList>
</savedModList>
""";
        var read = PlannedModListFile.Parse(Encoding.UTF8.GetBytes(rml));
        Assert.That(read.Refused, Is.False);
        Assert.That(read.Mods, Is.EqualTo(new[]
        {
            new PlannedMod("a.one", "One"), new PlannedMod("b.two", "Two"), new PlannedMod("c.three", null)
        }));
        Assert.That(read.Lines, Is.Empty);
    }

    [TestCase("rwmt.multiplayer_steam")]
    [TestCase("RWMT.Multiplayer")]
    public void UpstreamId_InAnyCaseOrWithSteamPostfix_MapsToTheFork(string raw)
    {
        Assert.That(PlannedModListFile.Normalize(raw, out var mapped), Is.EqualTo("LordRevan.Multiplayer"));
        Assert.That(mapped, Is.True);
    }

    [Test]
    public void SteamPostfix_IsStripped()
    {
        Assert.That(PlannedModListFile.Normalize("brrainz.harmony_steam", out var mapped), Is.EqualTo("brrainz.harmony"));
        Assert.That(mapped, Is.False);
    }

    [Test]
    public void Duplicates_KeepTheFirst_CaseInsensitively_AfterMapping()
    {
        var read = ReadActive("example.alpha", "Example.Alpha", "rwmt.multiplayer", "LordRevan.Multiplayer");
        Assert.That(read.Mods.Select(m => m.PackageId), Is.EqualTo(new[] { "example.alpha", "LordRevan.Multiplayer" }));
        Assert.That(read.Lines, Does.Contain("Mods: the planned list names Example.Alpha again at entry 2. The first entry stays."));
        Assert.That(read.Lines, Does.Contain("Mods: the planned list names LordRevan.Multiplayer again at entry 4. The first entry stays."));
    }

    [TestCase("harmony")]
    [TestCase(".a.b")]
    [TestCase("a..b")]
    [TestCase("a.b.")]
    [TestCase("a b.c")]
    [TestCase("a_b.c")]
    [TestCase("&lt;x&gt;.y", "<x>.y")]
    // A double quote inside the id would end the quoted text early, so the line shows it as a single quote.
    [TestCase("a\"b.c", "a'b.c")]
    [TestCase("\"a.b\"", "'a.b'")]
    public void BadPackageIds_AreSkippedWithALine(string bad, string? shown = null)
    {
        var read = ReadActive("good.first", bad, "good.last");
        Assert.That(read.Refused, Is.False);
        Assert.That(read.Mods.Select(m => m.PackageId), Is.EqualTo(new[] { "good.first", "good.last" }));
        Assert.That(read.Lines, Is.EqualTo(new[]
        {
            $"Mods: the planned list skips entry 2: \"{shown ?? bad}\" is not a package id."
        }));
    }

    [Test]
    public void ATooLongId_IsShownWithItsOverflow_NotAsAValidPrefix()
    {
        var tooLong = "a." + new string('b', 59); // 61 chars; its first 60 are a valid id
        var read = ReadActive("good.first", tooLong);
        Assert.That(read.Lines, Is.EqualTo(new[]
        {
            $"Mods: the planned list skips entry 2: \"{tooLong}\" is not a package id."
        }));
    }

    [Test]
    public void IsPackageId_FollowsTheGamesRule()
    {
        Assert.That(PlannedModListFile.IsPackageId("brrainz.harmony"), Is.True);
        Assert.That(PlannedModListFile.IsPackageId("7h.numbers.11"), Is.True);
        Assert.That(PlannedModListFile.IsPackageId("Ludeon.RimWorld"), Is.True);
        Assert.That(PlannedModListFile.IsPackageId("a." + new string('b', 58)), Is.True);   // 60
        Assert.That(PlannedModListFile.IsPackageId("a." + new string('b', 59)), Is.False);  // 61
        Assert.That(PlannedModListFile.IsPackageId("a.b\n"), Is.False);
    }

    [Test]
    public void IsPackageId_TakesItsLengthFromMaxPackageIdChars()
    {
        var longest = "a." + new string('b', PlannedModListFile.MaxPackageIdChars - 2);
        Assert.That(PlannedModListFile.IsPackageId(longest), Is.True);
        Assert.That(PlannedModListFile.IsPackageId(longest + "c"), Is.False);
    }

    [Test]
    public void ADtd_IsRefused_AndNothingIsRead()
    {
        const string xml = """
<?xml version="1.0"?>
<!DOCTYPE x [<!ENTITY e SYSTEM "file:///etc/passwd">]>
<ModsConfigData><activeMods><li>&e;</li><li>a.b</li></activeMods></ModsConfigData>
""";
        var read = PlannedModListFile.Parse(Encoding.UTF8.GetBytes(xml));
        Assert.That(read.Refusal, Is.EqualTo("it holds a DTD, which the server does not read"));
        Assert.That(read.Mods, Is.Empty);
    }

    [Test]
    public void ADtd_InUtf16_IsRefused()
    {
        const string xml = "<?xml version=\"1.0\" encoding=\"utf-16\"?><!DOCTYPE x [<!ENTITY e \"x\">]>" +
                           "<ModsConfigData><activeMods><li>a.b</li></activeMods></ModsConfigData>";
        var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(xml)).ToArray();
        Assert.That(PlannedModListFile.Parse(bytes).Refusal, Is.EqualTo("it holds a DTD, which the server does not read"));
    }

    // The byte scan looks at UTF-8 and UTF-16 only, so a UTF-32 file passes it. The reader's own guard
    // (DtdProcessing.Prohibit) refuses the DTD then.
    [Test]
    public void ADtd_InUtf32_IsRefusedByTheReader()
    {
        const string xml = "<?xml version=\"1.0\" encoding=\"utf-32\"?><!DOCTYPE x [<!ENTITY e \"x\">]>" +
                           "<ModsConfigData><activeMods><li>&e;.b</li></activeMods></ModsConfigData>";
        var utf32 = new UTF32Encoding(false, true);
        var bytes = utf32.GetPreamble().Concat(utf32.GetBytes(xml)).ToArray();
        var read = PlannedModListFile.Parse(bytes);
        // The DTD reason, not "not XML": the reader decoded the file and reached its DTD guard.
        Assert.That(read.Refusal, Is.EqualTo("it holds a DTD, which the server does not read"));
        Assert.That(read.Mods, Is.Empty);
    }

    [Test]
    public void BillionLaughs_IsRefused_BeforeAnyExpansion()
    {
        const string xml = """
<?xml version="1.0"?>
<!DOCTYPE lolz [
 <!ENTITY lol "lol">
 <!ENTITY lol2 "&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;">
 <!ENTITY lol3 "&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;">
]>
<ModsConfigData><activeMods><li>&lol3;</li></activeMods></ModsConfigData>
""";
        var read = PlannedModListFile.Parse(Encoding.UTF8.GetBytes(xml));
        Assert.That(read.Refusal, Is.EqualTo("it holds a DTD, which the server does not read"));
    }

    [Test]
    public void Refusals()
    {
        Assert.That(PlannedModListFile.Parse(new byte[PlannedModListFile.MaxBytes + 1]).Refusal, Is.EqualTo("it is over 1 MiB"));
        Assert.That(PlannedModListFile.Parse(Encoding.UTF8.GetBytes("not xml at all")).Refusal,
            Is.EqualTo("it is not XML the server can read"));
        Assert.That(PlannedModListFile.Parse(Encoding.UTF8.GetBytes("<Other/>")).Refusal,
            Is.EqualTo("its root element is Other, not ModsConfigData or savedModList"));
        Assert.That(ReadActive(Enumerable.Range(0, 1001).Select(i => $"mod.n{i}").ToArray()).Refusal,
            Is.EqualTo("it lists more than 1000 mods"));
        Assert.That(ReadActive(Enumerable.Range(0, 1000).Select(i => $"mod.n{i}").ToArray()).Mods, Has.Count.EqualTo(1000));
        Assert.That(PlannedModListFile.Parse(Encoding.UTF8.GetBytes("<ModsConfigData><activeMods/></ModsConfigData>")).Refusal,
            Is.EqualTo("it lists no mods"));
        Assert.That(ReadActive("nodot", "also bad").Refusal, Is.EqualTo("it lists no mods"));
    }

    // A file under the size cap can nest about 140,000 elements in one entry. Reading such an entry's text recurses once
    // per level, so the parser refuses an entry or a name that holds elements. The parse runs on a thread with a 1 MiB
    // stack, where a recursive read would overflow it and end the test run.
    [TestCase("<ModsConfigData><activeMods><li>a.ok</li><li>{0}</li></activeMods></ModsConfigData>",
        "entry 2 holds XML elements")]
    [TestCase("<savedModList><modList><ids><li>a.one</li></ids><names><li>{0}</li></names></modList></savedModList>",
        "name 1 holds XML elements")]
    public void AnEntryThatHoldsElements_IsRefused_EvenWhenDeeplyNested(string shape, string refusal)
    {
        const int depth = 140_000;
        var nest = new StringBuilder(depth * 7);
        for (var i = 0; i < depth; i++) nest.Append("<a>");
        for (var i = 0; i < depth; i++) nest.Append("</a>");
        var bytes = Encoding.UTF8.GetBytes(string.Format(shape, nest));
        Assert.That(bytes.Length, Is.LessThanOrEqualTo(PlannedModListFile.MaxBytes));

        PlannedListRead? read = null;
        var thread = new Thread(() => read = PlannedModListFile.Parse(bytes), 1 << 20);
        thread.Start();
        thread.Join();

        Assert.That(read!.Refusal, Is.EqualTo(refusal));
        Assert.That(read.Mods, Is.Empty);
    }

    [Test]
    public void AShallowElementInAnEntry_IsRefusedToo()
    {
        Assert.That(ReadActive("a.ok", "<b>c.d</b>").Refusal, Is.EqualTo("entry 2 holds XML elements"));
        var rml = "<savedModList><modList><ids><li>a.one</li></ids><names><li>A<i>x</i></li></names></modList>" +
                  "</savedModList>";
        Assert.That(PlannedModListFile.Parse(Encoding.UTF8.GetBytes(rml)).Refusal,
            Is.EqualTo("name 1 holds XML elements"));
    }

    [Test]
    public void Parse_ReadsUtf8WithBom_AndUtf16()
    {
        var plain = PlannedModListFile.Parse(Encoding.UTF8.GetBytes(RimPyShape));

        var bom = PlannedModListFile.Parse(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(RimPyShape)).ToArray());
        Assert.That(bom.Refused, Is.False);
        Assert.That(bom.Mods, Is.EqualTo(plain.Mods));

        var utf16Text = RimPyShape.Replace("encoding=\"utf-8\"", "encoding=\"utf-16\"");
        var utf16 = PlannedModListFile.Parse(
            Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(utf16Text)).ToArray());
        Assert.That(utf16.Refused, Is.False);
        Assert.That(utf16.Mods, Is.EqualTo(plain.Mods));
    }

    [Test]
    public void Names_AreCleanedAndCut()
    {
        var rml = "<savedModList><modList><ids><li>a.one</li></ids><names><li>x\u202Ey" + new string('é', 300) +
                  "</li></names></modList></savedModList>";
        var name = PlannedModListFile.Parse(Encoding.UTF8.GetBytes(rml)).Mods.Single().Name!;
        Assert.That(name, Does.StartWith("x?y"));
        Assert.That(Encoding.UTF8.GetByteCount(name), Is.LessThanOrEqualTo(PlannedModListFile.MaxNameBytes));
    }

    // Tabs and line breaks in an .rml name become spaces, as the server's other names do (PlannedModList.CleanName),
    // and do not show as question marks.
    [Test]
    public void Names_TurnTabsAndLineBreaksIntoSpaces()
    {
        var rml = "<savedModList><modList><ids><li>a.one</li></ids><names><li>One\tTwo\r\nThree\nFour</li></names>" +
                  "</modList></savedModList>";
        Assert.That(PlannedModListFile.Parse(Encoding.UTF8.GetBytes(rml)).Mods.Single().Name,
            Is.EqualTo("One Two Three Four"));
    }

    [Test]
    public void CutName_CutsAtAUtf8Boundary()
    {
        var accents = PlannedModListFile.CutName(new string('é', 300));
        Assert.That(accents.Length, Is.EqualTo(128));
        Assert.That(Encoding.UTF8.GetByteCount(accents), Is.EqualTo(256));

        var emoji = new string('a', 255) + "\U0001F600";
        Assert.That(PlannedModListFile.CutName(emoji), Is.EqualTo(new string('a', 255)));

        Assert.That(PlannedModListFile.CutName("short"), Is.EqualTo("short"));
    }
}

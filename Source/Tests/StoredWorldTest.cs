using System.IO.Compression;
using System.Text;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class StoredWorldTest
{
    private static byte[] Gz(string xml)
    {
        using var raw = new MemoryStream();
        using (var gz = new GZipStream(raw, CompressionLevel.Optimal, true))
        {
            var bytes = new UTF8Encoding(false).GetBytes(xml);
            gz.Write(bytes, 0, bytes.Length);
        }
        return raw.ToArray();
    }

    private const string SmallMap =
        "<map><uniqueID>12</uniqueID><mpAsyncTime><mapTicks>5400120</mapTicks><timeSpeed>Normal</timeSpeed></mpAsyncTime>" +
        "<things>" +
        "<thing Class=\"Pawn\"><def>Human</def><name>Alice</name></thing>" +
        "<thing Class=\"Verse.Corpse\"><def>Corpse_Human</def></thing>" +
        "<thing Class=\"Filth\"><def>Filth_Dirt</def></thing>" +
        "<thing Class=\"Filth\"><def>Filth_Dirt</def></thing>" +
        "<thing Class=\"Plant\"><def>Plant_Grass</def></thing>" +
        "<thing Class=\"Building_Door\"><def>Door</def></thing>" +
        "<thing Class=\"ThingWithComps\"><def>Steel</def></thing>" +
        "<thing Class=\"Some.Mod.Gadget\"><def>X</def></thing>" +
        "</things>" +
        "<terrainGrid><topGridDeflate>AAAAAAAAAAAAAAAA</topGridDeflate></terrainGrid><deepResourceGrid><defGridDeflate>BBBBBBBBBBBBBBBB</defGridDeflate></deepResourceGrid><compressedThingMap>CCCCCCCCCCCCCCCC</compressedThingMap>" +
        "<components><li Class=\"Old.Mod.Bar\"/><li Class=\"Old.Modern.X\"/><li Class=\"Old.Mod\"/></components></map>";

    [Test]
    public void MapTicks_ReadsTheClockUnderMpAsyncTime_AndNullWhenAbsent()
    {
        Assert.That(StoredWorld.MapTicks(Gz(SmallMap)), Is.EqualTo(5400120));
        Assert.That(StoredWorld.MapTicks(Gz("<map><uniqueID>1</uniqueID></map>")), Is.Null);
        Assert.That(StoredWorld.MapTicks(Gz("<map><other><mapTicks>9</mapTicks></other></map>")), Is.Null);
        Assert.That(StoredWorld.MapTicks(Gz("<map><mpAsyncTime><mapTicks>x</mapTicks></mpAsyncTime></map>")), Is.Null);
    }

    [Test]
    public void KindShares_CountsCharactersPerKind_AndPerMapLayer()
    {
        var shares = StoredWorld.KindShares(Gz(SmallMap));

        Assert.That(shares.Keys, Is.SupersetOf(new[]
        {
            StoredWorld.Pawns, StoredWorld.Corpses, StoredWorld.Filth, StoredWorld.Plants, StoredWorld.Buildings,
            StoredWorld.Items, StoredWorld.OtherThings, StoredWorld.MapLayers, StoredWorld.MapData,
        }));
        Assert.That(shares[StoredWorld.MapLayers], Is.GreaterThan("AAAAAAAAAAAAAAAA".Length));
        Assert.That(shares[StoredWorld.Pawns], Is.GreaterThan(0));
    }

    [Test]
    public void KindShares_OfFilth_IsTwiceOneFilthThing()
    {
        var one = StoredWorld.KindShares(Gz("<map><things><thing Class=\"Filth\"><def>Filth_Dirt</def></thing></things></map>"));
        var two = StoredWorld.KindShares(Gz(
            "<map><things><thing Class=\"Filth\"><def>Filth_Dirt</def></thing><thing Class=\"Filth\"><def>Filth_Dirt</def></thing></things></map>"));
        Assert.That(two[StoredWorld.Filth], Is.EqualTo(2 * one[StoredWorld.Filth]));
    }

    [Test]
    public void SectionShares_CountsTheTopLevelSections()
    {
        var shares = StoredWorld.SectionShares(Gz("<game><world><a>1234567890</a></world><history><b>1</b></history></game>"));
        Assert.That(shares.Keys, Is.EquivalentTo(new[] { "game", "world", "history" }).Or.EquivalentTo(new[] { "world", "history" }));
        Assert.That(shares["world"], Is.GreaterThan(shares["history"]));
    }

    [Test]
    public void ClassNamespaces_CountsTheHint_NotALongerName()
    {
        var counts = StoredWorld.ClassNamespaces(Gz(SmallMap), ["Old.Mod", "Some.Mod", "Absent"]);

        Assert.That(counts["Old.Mod"], Is.EqualTo(2), "Old.Mod.Bar and Old.Mod itself, not Old.Modern.X");
        Assert.That(counts["Some.Mod"], Is.EqualTo(1));
        Assert.That(counts["Absent"], Is.EqualTo(0));
    }

    // ---- bounds ----

    [Test]
    public void AnArrayThatInflatesPastTheCap_IsTooLarge()
    {
        var big = Gz("<map><blob>" + new string('a', 200_000) + "</blob></map>");
        Assert.That(big.Length, Is.LessThan(5000), "it compresses well, so only the inflated size is large");

        Assert.Throws<StoredWorldTooLarge>(() => StoredWorld.KindShares(big, new StoredWorldLimits(MaxBytes: 100_000)));
        Assert.DoesNotThrow(() => StoredWorld.KindShares(big, new StoredWorldLimits(MaxBytes: 300_000)));
    }

    [Test]
    public void ADtd_IsRefused()
    {
        var xml = "<!DOCTYPE map [<!ENTITY x \"yy\">]><map><a>&x;</a></map>";
        Assert.Throws<StoredWorldUnreadable>(() => StoredWorld.MapTicks(Gz(xml)));
    }

    [Test]
    public void ANestDeeperThanTheCap_IsRefused()
    {
        string Nest(int n) => string.Concat(Enumerable.Repeat("<a>", n)) + string.Concat(Enumerable.Repeat("</a>", n));

        Assert.DoesNotThrow(() => StoredWorld.MapTicks(Gz(Nest(120))));
        Assert.Throws<StoredWorldUnreadable>(() => StoredWorld.MapTicks(Gz(Nest(200))));
    }

    [Test]
    public void TheTimeCap_StopsTheScan()
    {
        long now = 0;
        var limits = new StoredWorldLimits(MaxMillis: 1000, Clock: () => now += 400);
        Assert.Throws<StoredWorldTooLarge>(() => StoredWorld.KindShares(Gz(SmallMap), limits));
    }

    [TestCase("not gzip at all")]
    [TestCase("")]
    public void SomethingThatIsNotGzipXml_IsUnreadable(string text)
    {
        Assert.Throws<StoredWorldUnreadable>(() => StoredWorld.MapTicks(new UTF8Encoding(false).GetBytes(text)));
        Assert.Throws<StoredWorldUnreadable>(() => StoredWorld.KindShares(Gz("plain text, no element")));
        Assert.Throws<StoredWorldUnreadable>(() => StoredWorld.KindShares(Gz("<map><unclosed>")));
    }

    [Test]
    public void ABigThing_IsCountedAndDiscarded_NotHeldAsAString()
    {
        const int chars = 4_000_000;
        var gz = Gz("<map><things><thing Class=\"Filth\"><blob>" + new string('b', chars) + "</blob></thing></things></map>");
        StoredWorld.KindShares(gz); // warm up

        var before = GC.GetAllocatedBytesForCurrentThread();
        var shares = StoredWorld.KindShares(gz);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(shares[StoredWorld.Filth], Is.GreaterThan(chars));
        Assert.That(allocated, Is.LessThan(chars), "a 4 million character text must not be built as one string (8 MB)");
    }

    [Test]
    public void TheRealMapLayerNames_CountAsMapLayers_NotAsMapData()
    {
        foreach (var name in new[] { "fogGrid", "roofGrid", "terrainGrid", "snowGrid", "gasGrid", "pollutionGrid", "deepResourceGrid",
                     "sandGrid", "compressedThingMap" })
        {
            var shares = StoredWorld.KindShares(Gz($"<map><{name}>{new string('A', 100)}</{name}></map>"));
            Assert.That(shares.ContainsKey(StoredWorld.MapLayers), Is.True, name);
            Assert.That(shares[StoredWorld.MapLayers], Is.GreaterThan(100), name);
            Assert.That(shares.GetValueOrDefault(StoredWorld.MapData), Is.LessThan(20), name);
        }
        var old = StoredWorld.KindShares(Gz("<map><depthGrid>" + new string('A', 100) + "</depthGrid></map>"));
        Assert.That(old.ContainsKey(StoredWorld.MapLayers), Is.False, "depthGrid is not a 1.6 element");
    }

    [Test]
    public void TheDocumentCharacterCap_FollowsTheByteCap()
    {
        var big = Gz("<map><a x=\"" + new string('b', 500_000) + "\"/></map>");
        Assert.Throws<StoredWorldTooLarge>(() => StoredWorld.KindShares(big, new StoredWorldLimits(MaxBytes: 100_000)));
    }
}

using System.IO.Compression;
using System.Text;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class WorldAuditTest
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

    private static string Things(string cls, int count) =>
        string.Concat(Enumerable.Range(0, count).Select(i => $"<thing Class=\"{cls}\"><def>D{i}</def><x>{new string('z', 40)}</x></thing>"));

    private static byte[] Map(int filth, int plants, int corpses) =>
        Gz($"<li><mpAsyncTime><mapTicks>5</mapTicks></mpAsyncTime><things>{Things("Filth", filth)}{Things("Plant", plants)}" +
           $"{Things("Corpse", corpses)}</things></li>");

    private static AuditInput Input(params AuditMap[] maps) =>
        new(5400120, 32L << 20, Gz("<savegame><game><world>" + new string('w', 300) + "</world><history>h</history></game></savegame>"),
            Gz("<session>s</session>"), maps);

    [Test]
    public void TheReport_HasTheDocumentedShape()
    {
        var result = WorldAudit.Run(Input(new AuditMap(12, "Alice's colony", Map(50, 10, 2)), new AuditMap(15, "Bob's colony", Map(20, 5, 1)),
            new AuditMap(18, "", Map(1, 1, 0))));

        Assert.That(result.Ok, Is.True, result.Reason);
        var lines = result.Lines;
        Assert.That(lines[0], Does.StartWith("World audit at tick 5400120. The world holds 0.0 MiB, 0 % of the 32 MiB that one packet can carry."));
        Assert.That(lines[1], Does.StartWith("Parts: world 0.0 MiB, session 0.0 MiB, maps 0.0 MiB."));
        Assert.That(lines[2], Is.EqualTo("By map (compressed):"));
        Assert.That(lines.Any(l => l.StartsWith("  Map 12 Alice's colony")), Is.True);
        Assert.That(lines.Any(l => l.StartsWith("  Map 18 (no owner)")), Is.True);
        Assert.That(lines, Does.Contain("By colony (maps plus an even share of the world and session saves):"));
        Assert.That(lines, Does.Contain(WorldAuditTexts.KindsHeader));
        Assert.That(lines, Does.Contain("What to do:"));
        Assert.That(lines.Last(), Is.EqualTo("This is an estimate: the shares of the kinds and the sizes of the colonies. The exact sizes are the compressed sizes of the parts and the maps above."));
        Assert.That(result.Percent, Is.EqualTo(0));
    }

    [Test]
    public void TheTopKinds_AreRankedBySize_WithAdviceLines()
    {
        var result = WorldAudit.Run(Input(new AuditMap(12, "Alice's colony", Map(50, 10, 2))));

        Assert.That(result.Top[0], Does.StartWith("Filth "));
        Assert.That(result.Top, Has.Count.EqualTo(3));
        Assert.That(result.Lines, Does.Contain("  " + WorldAuditTexts.Advice(StoredWorld.Filth)));
        Assert.That(result.Lines.Any(l => l.Contains("in Map 12 Alice's colony")), Is.True);
        Assert.That(WorldAuditTexts.Advice(StoredWorld.Filth), Does.StartWith("Filth: cleaning"));
        Assert.That(WorldAuditTexts.Advice("Map data"), Is.EqualTo("Nothing a player can quickly clear."));
    }

    [Test]
    public void ANameWithControlCharacters_IsCleaned()
    {
        var result = WorldAudit.Run(Input(new AuditMap(1, "Al\nice", Map(1, 1, 1))));
        Assert.That(result.Lines.Any(l => l.Contains("Al?ice")), Is.True);
        Assert.That(result.Lines.Any(l => l.Contains('\n')), Is.False);
    }

    [Test]
    public void AnUnreadableMap_KeepsItsExactSize_AndLeavesItsSharesOut()
    {
        var result = WorldAudit.Run(Input(new AuditMap(1, "Alice's colony", Map(5, 5, 5)), new AuditMap(2, "Bob's colony", [1, 2, 3, 4])));

        Assert.That(result.Ok, Is.True);
        Assert.That(result.Lines.Any(l => l.StartsWith("  Map 2 Bob's colony")), Is.True, "its exact size is listed");
        Assert.That(result.Lines.Any(l => l.Contains("Map 2 Bob's colony cannot be read as XML")), Is.True);
        Assert.That(result.Top, Is.Not.Empty);
    }

    [Test]
    public void ATooLargeWorld_FailsWithTheReason_AndStillPrintsTheExactSizes()
    {
        long now = 0;
        var input = Input(new AuditMap(1, "Alice's colony", Map(5, 5, 5))) with { Clock = () => now += 40_000 };

        var result = WorldAudit.Run(input);

        Assert.That(result.Ok, Is.False);
        Assert.That(result.Reason, Does.StartWith("the world is too large to audit"));
        Assert.That(result.Lines.Any(l => l.StartsWith("  Map 1 Alice's colony")), Is.True);
        Assert.That(result.Lines, Does.Not.Contain(WorldAuditTexts.KindsHeader));
    }

    [Test]
    public void TheEmptyWorld_SaysThereIsNoWorld()
    {
        var result = WorldAudit.Run(new AuditInput(1, 32L << 20, null, null, []));
        Assert.That(result.Empty, Is.True);
        Assert.That(result.Lines, Is.EqualTo(new[] { "There is no world to audit." }));
    }

    [Test]
    public void TheMapList_CutsAtTwenty_AndTheReportAtSixtyLines()
    {
        var maps = Enumerable.Range(1, 30).Select(i => new AuditMap(i, "c" + i, Map(1, 0, 0))).ToArray();
        var result = WorldAudit.Run(Input(maps));

        Assert.That(result.Lines, Does.Contain("  ... and 10 more"));
        Assert.That(result.Lines.Count, Is.LessThanOrEqualTo(WorldAudit.MaxLines));
    }

    [Test]
    public void ThePercent_IsOfTheCap()
    {
        var input = new AuditInput(1, 100, Gz("<a/>"), null, []);
        var result = WorldAudit.Run(input);
        Assert.That(result.Percent, Is.GreaterThan(0));
        Assert.That(result.Bytes, Is.EqualTo(input.World!.LongLength));
    }
}

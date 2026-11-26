using System.IO.Compression;
using System.Text;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class SavedExportTest
{
    private SavedFixture f = null!;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        f = new SavedFixture();
    }

    [TearDown]
    public void TearDown()
    {
        f.Dispose();
        ServerLog.info = null;
        ServerLog.error = null;
    }

    private static Dictionary<string, byte[]> Entries(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        });
    }

    private static byte[] Gunzip(string path)
    {
        using var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        using var ms = new MemoryStream();
        gz.CopyTo(ms);
        return ms.ToArray();
    }

    [Test]
    public void RoundTrip_SeedFromSaveZipThenExport_GivesTheSameEntries()
    {
        var orig = f.BuildReplayZip();
        var saved = f.SeedSaved(orig);
        var export = f.In("export.zip");

        var result = SavedExport.ToReplayZip(saved, export);

        result.Tick.Should().Be(1200);
        result.Maps.Should().Equal(0, 3);
        result.WorldCommands.Should().Be(2);
        result.MapCommands.Should().Be(4);
        var a = Entries(orig);
        var b = Entries(export);
        b.Keys.Should().BeEquivalentTo(a.Keys);
        foreach (var key in a.Keys.Where(k => k != "info"))
            b[key].Should().Equal(a[key], key);
        var info = ReplayInfo.Read(b["info"]);
        info.sections.Select(s => (s.start, s.end)).Should().Equal((1200, 1200));

        var second = f.SeedSaved(export, "second");
        File.ReadAllBytes(Path.Combine(second, "state.bin")).Should().Equal(BitConverter.GetBytes(1200));
        foreach (var rel in new[] { "world_cmds.dat", "maps/0_cmds.dat", "maps/3_cmds.dat" })
            File.ReadAllBytes(Path.Combine(second, rel)).Should().Equal(File.ReadAllBytes(Path.Combine(saved, rel)));
        foreach (var rel in new[] { "world.dat", "maps/0.dat", "maps/3.dat" })
            Gunzip(Path.Combine(second, rel)).Should().Equal(Gunzip(Path.Combine(saved, rel)));
    }

    [Test]
    public void Export_KeepsAMapLogWithoutASave()
    {
        var saved = f.SeedSaved(f.BuildReplayZip());
        File.WriteAllBytes(Path.Combine(saved, "maps", "7_cmds.dat"), SavedFixture.Cmds(1, 1));
        var export = f.In("export.zip");

        var result = SavedExport.ToReplayZip(saved, export);

        var entries = Entries(export);
        entries.Should().ContainKey("maps/000_7_cmds");
        entries.Should().NotContainKey("maps/000_7_save");
        result.Maps.Should().Equal(0, 3);
    }

    [Test]
    public void Export_RefusesAnIncompleteJoinPoint()
    {
        var saved = f.SeedSaved(f.BuildReplayZip());
        File.WriteAllBytes(Path.Combine(saved, "joinpoint.incomplete"), []);
        var export = f.In("export.zip");

        var act = () => SavedExport.ToReplayZip(saved, export);

        act.Should().Throw<SavedExportException>().WithMessage("*joinpoint.incomplete*");
        File.Exists(export).Should().BeFalse();
        File.Exists(export + ".tmp").Should().BeFalse();
    }

    [Test]
    public void Export_RefusesAPendingCut()
    {
        var saved = f.SeedSaved(f.BuildReplayZip());
        File.WriteAllBytes(Path.Combine(saved, "cut.bin"), new byte[8]);

        var act = () => SavedExport.ToReplayZip(saved, f.In("export.zip"));

        act.Should().Throw<SavedExportException>().WithMessage("*cut.bin*");
    }

    [TestCase("world.dat")]
    [TestCase("state.bin")]
    public void Export_RefusesWithoutWorldOrState(string file)
    {
        var saved = f.SeedSaved(f.BuildReplayZip());
        File.Delete(Path.Combine(saved, file));

        var act = () => SavedExport.ToReplayZip(saved, f.In("export.zip"));

        act.Should().Throw<SavedExportException>().WithMessage("*" + file + "*");
    }

    [Test]
    public void Export_WritesTheColonies_AndSeedInfoReadsThem()
    {
        var saved = f.SeedSaved(f.BuildReplayZip());
        var export = f.In("export.zip");

        SavedExport.ToReplayZip(saved, export, [new SeedColony(16, 0), new SeedColony(17, 3)]);

        SeedInfo.FromZip("x", export).Colonies.Should().Equal(new SeedColony(16, 0), new SeedColony(17, 3));
    }

    [Test]
    public void SeedInfo_WithoutColoniesEntry_HasTheHostColony()
    {
        var zip = f.BuildReplayZip();

        var seed = SeedInfo.FromZip("x", zip);

        seed.Colonies.Should().Equal(new SeedColony(16, 0));
    }

    [Test]
    public void SeedInfo_MalformedColoniesEntry_Throws()
    {
        var zip = f.BuildReplayZip();
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Update))
        using (var w = new StreamWriter(z.CreateEntry(SavedExport.ColoniesEntry).Open()))
            w.Write("faction=16 map=0\nfaction=x\n");

        var act = () => SeedInfo.FromZip("x", zip);

        act.Should().Throw<InvalidDataException>()
            .WithMessage("harness/colonies.txt line 2: expected faction=<id> map=<id>");
    }

    [Test]
    public void WriteColonies_ReplacesAnExistingEntry()
    {
        var zip = f.BuildReplayZip();

        SavedExport.WriteColonies(zip, [new SeedColony(1, 2)]);
        SavedExport.WriteColonies(zip, [new SeedColony(3, 4), new SeedColony(5, 6)]);

        using (var z = ZipFile.OpenRead(zip))
            z.Entries.Count(e => e.FullName == SavedExport.ColoniesEntry).Should().Be(1);
        SeedInfo.FromZip("x", zip).Colonies.Should().Equal(new SeedColony(3, 4), new SeedColony(5, 6));
    }

    [Test]
    public void Export_WritesTheColoniesEntryBytes()
    {
        var saved = f.SeedSaved(f.BuildReplayZip());
        var export = f.In("export.zip");

        SavedExport.ToReplayZip(saved, export, [new SeedColony(16, 0)]);

        Entries(export)[SavedExport.ColoniesEntry].Should().Equal(Encoding.UTF8.GetBytes("faction=16 map=0\n"));
    }

    [TestCase("world.dat", "Saved/world.dat")]
    [TestCase("maps/3.dat", "Saved/maps/3.dat")]
    public void Export_RefusesAFileThatIsNoGzip(string file, string named)
    {
        var saved = f.SeedSaved(f.BuildReplayZip());
        File.WriteAllBytes(Path.Combine(saved, file.Replace('/', Path.DirectorySeparatorChar)), [1, 2, 3, 4, 5]);
        var export = f.In("export.zip");

        var act = () => SavedExport.ToReplayZip(saved, export);

        act.Should().Throw<SavedExportException>().WithMessage($"{named} is not a gzip file*");
        File.Exists(export).Should().BeFalse();
        File.Exists(export + ".tmp").Should().BeFalse();
    }

    [Test]
    public void ExportVerb_PrintsTheMessageAndExits3ForAFileThatIsNoGzip()
    {
        var saved = f.SeedSaved(f.BuildReplayZip());
        File.WriteAllBytes(Path.Combine(saved, "world.dat"), [1, 2, 3, 4, 5]);
        var output = new StringWriter();

        var code = HarnessMain.Run(["export-seed", "--saved", saved, "--out", f.In("export.zip")], output);

        code.Should().Be(3);
        output.ToString().Should().Contain("Saved/world.dat is not a gzip file");
    }

    [Test]
    public void ExportVerb_WritesTheZipAndPrintsTheTick()
    {
        var saved = f.SeedSaved(f.BuildReplayZip());
        var export = f.In("export.zip");
        var output = new StringWriter();

        var code = HarnessMain.Run(["export-seed", "--saved", saved, "--out", export, "--colonies", "16:0,17:3"], output);

        code.Should().Be(0);
        output.ToString().Trim().Should().Be($"exported tick 1200, maps 0,3, 2 world and 4 map commands to {export}");
        SeedInfo.FromZip("x", export).Colonies.Should().HaveCount(2);
    }

    [Test]
    public void ExportVerb_UsageErrors()
    {
        var saved = f.SeedSaved(f.BuildReplayZip());
        var output = new StringWriter();

        HarnessMain.Run(["export-seed", "--saved", saved], output).Should().Be(3);
        output.ToString().Should().Contain("usage: ");

        HarnessMain.Run(["export-seed", "--saved", saved, "--out", f.In("e.zip"), "--colonies", "16"],
            new StringWriter()).Should().Be(3);
    }
}

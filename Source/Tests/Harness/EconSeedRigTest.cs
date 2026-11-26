using System.IO.Compression;
using System.Text.Json;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;

namespace Tests.Harness;

/// The rig's seed output of econ-seed-b with the generation check of ruling A96 d. The server writes state.bin again
/// at every command-log save and at its stop, so the stored tick is the stop tick, after the last join point.
[TestFixture]
public class EconSeedRigTest
{
    private RigFixture f = null!;

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        f = new RigFixture();
        f.Plays("a");
        f.Plays("b");
        f.WriteSeed("econ-a", true, 16, 0);
    }

    [TearDown]
    public void TearDown()
    {
        f.Dispose();
        ServerLog.info = null;
        ServerLog.error = null;
    }

    private JsonElement Verdict()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(f.RunDir, "verdict.json")));
        return doc.RootElement.Clone();
    }

    private string SeedZip() => Path.Combine(f.Root, "seeds", "econ-ab", "seed.zip");

    /// Writes server/Saved the way a server that holds maps 0 and 1 would after its stop at the given tick.
    private void WriteSavedAtStop(int tick)
    {
        using var sf = new SavedFixture();
        var zip = sf.In("saved.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var (entry, bytes) in new[]
                     {
                         ("info", SavedFixture.Info(tick, tick, 16)), ("world/000_save", new byte[] { 1, 2, 3 }),
                         ("world/000_cmds", SavedFixture.Cmds(0, 7)), ("maps/000_0_save", new byte[] { 4, 5 }),
                         ("maps/000_0_cmds", SavedFixture.Cmds(0, 8)), ("maps/000_1_save", new byte[] { 6 }),
                         ("maps/000_1_cmds", SavedFixture.Cmds(0, 9))
                     })
            {
                using var s = z.CreateEntry(entry).Open();
                s.Write(bytes, 0, bytes.Length);
            }
        }

        new StandalonePersistence(Path.Combine(f.RunDir, "server")).SeedFromSaveZip(zip);
    }

    // B makes its colony when both play; the rig sends the join point at the run's last timer, 9,000; the server
    // answers with the line, the clients play on to their end mark and the server stops at stopTick.
    private int RunSeedB(string? joinPointLine, int stopTick)
    {
        f.Block = Recordings.Block(8970, 1, [Recordings.Seg(60, 8970, 298, 297, "open")]);
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 9000;
            f.Write("b", "colony faction=17 map=1 tile=345 timer=1500");
        });
        f.When(() => f.Server != null && f.Server.Stdin.Contains("joinpoint"), () =>
        {
            if (joinPointLine != null) f.Server!.Emit(joinPointLine, false);
            WriteSavedAtStop(stopTick);
            f.Write("a", "mark name=end timer=12000");
            f.Write("b", "mark name=end timer=12000");
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        return f.Run(new RunRequest("econ-seed-b", "econ-a", 9000, 3, StandaloneDesyncCheck.Report, LaunchMode.Batch,
            LaunchMode.Batch, false, DebugMode: true));
    }

    [Test]
    public void ALastJoinPointAtTheLastTimer_WithTheStopTickAfterIt_WritesTheSeedAtTheStopTick()
    {
        RunSeedB("Join point completed at tick 9002.", 12050).Should().Be(0, f.Out.ToString());

        SeedInfo.FromZip("econ-ab", SeedZip()).StartTimer.Should().Be(12050);
    }

    [Test]
    public void ALastJoinPointBeforeTheLastTimer_IsErrorSeed_AndWritesNoSeed()
    {
        RunSeedB("Join point completed at tick 8000.", 12050).Should().Be(3, f.Out.ToString());

        Verdict().GetProperty("result").GetString().Should().Be("error");
        Verdict().GetProperty("reason").GetString().Should().Be("seed");
        Verdict().GetProperty("detail").GetString().Should().Contain("8000").And.Contain("9000")
            .And.Contain("last timer");
        File.Exists(SeedZip()).Should().BeFalse();
    }
}

using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Multiplayer.Common;

namespace Tests;

/// <summary>
/// The data directory's line marker on the 1.6 line. A 1.6 server marks a new folder "1.6", uses a folder marked 1.6 or
/// an unmarked one that holds a server's state, and refuses a folder of the 1.7 line, an unknown marker and an
/// unfinished copy, before it writes anything into the folder.
/// </summary>
[TestFixture]
public class ServerDataLineTest
{
    private TempDataDir dir = null!;
    private List<string> logs = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void Write(string rel, string text)
    {
        var path = Path.Combine(dir.Path, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    // Every entry under the folder with its bytes and write time: a snapshot that shows any change.
    private Dictionary<string, (string Hash, DateTime Mtime)> Snapshot() =>
        Directory.EnumerateFileSystemEntries(dir.Path, "*", SearchOption.AllDirectories)
            .ToDictionary(p => Path.GetRelativePath(dir.Path, p), p => (
                File.Exists(p) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))) : "dir",
                File.Exists(p) ? File.GetLastWriteTimeUtc(p) : Directory.GetLastWriteTimeUtc(p)));

    private string? Prepare(params string[] args) => ServerDataLine.Prepare(dir.Path, args);
    private string? Check(params string[] args) => ServerDataLine.CheckBeforeUse(dir.Path, args);

    private string Refusal17 => $"Data directory check failed: {dir.Path} holds the data of a RimWorld 1.7 server (its line.txt says 1.7)";

    // ---- the marker ----

    [Test]
    public void ANewFolder_IsMarkedFor16()
    {
        Assert.That(Check(), Is.Null);
        Assert.That(Prepare(), Is.Null);
        Assert.That(File.ReadAllText(dir.File("line.txt")), Is.EqualTo("1.6\n"));
        Assert.That(logs.Single(), Does.Contain("is new, marked for RimWorld 1.6 (line.txt)"));
    }

    [Test]
    public void AnUnmarkedFolderWithState_IsUsed_AndNotMarked()
    {
        Write("Saved/world.dat", "world");
        var before = Snapshot();

        Assert.That(Check(), Is.Null);
        Assert.That(Prepare(), Is.Null);

        Assert.That(File.Exists(dir.File("line.txt")), Is.False);
        Assert.That(Snapshot(), Is.EqualTo(before));
    }

    [Test]
    public void AFolderMarkedFor16_IsUsed()
    {
        Write("line.txt", "1.6\n");
        Write("players.toml", "version = 1\n");
        Assert.That(Check(), Is.Null);
        Assert.That(Prepare(), Is.Null);
        Assert.That(logs, Is.Empty);
    }

    // ---- a folder of the 1.7 line ----

    [Test]
    public void AFolderMarkedFor17_IsRefusedUnchanged()
    {
        Write("line.txt", "1.7\n");
        Write("Saved/world.dat", "world");
        var before = Snapshot();

        Assert.That(Check(), Does.StartWith(Refusal17));
        Assert.That(Prepare(), Does.StartWith(Refusal17));
        Assert.That(Check(), Does.Contain("This server runs RimWorld 1.6 and does not start on it."));
        Assert.That(Check(), Does.Contain("See \"Going back to RimWorld 1.6\" in docs/hosting-unraid.md."));
        Assert.That(Snapshot(), Is.EqualTo(before));
    }

    [Test]
    public void MarkedFor17WithCrlf_IsRefusedAs17()
    {
        Write("line.txt", "1.7\r\n");
        Assert.That(Check(), Does.StartWith(Refusal17));
        Assert.That(Prepare(), Does.StartWith(Refusal17));
    }

    [Test]
    public void MarkedFor17WithCarryTxt_NamesTheSource()
    {
        Write("line.txt", "1.7\n");
        Write("carry.txt", "source=/carry\ncarried=2026-12-01T10:00:00Z\n");
        var text = Prepare()!;
        Assert.That(text, Does.Contain("(this folder was carried from /carry on 2026-12-01T10:00:00Z)"));
        Assert.That(text, Does.Not.Contain("Remove --carry-from"));
    }

    [Test]
    public void MarkedFor17_WithCarryOptions_GivesTheMarkerText_AndNamesTheOptions()
    {
        Write("line.txt", "1.7\n");
        var before = Snapshot();
        foreach (var text in new[] { Check("--carry-from=1.6", "--carry-source=/old"), Prepare("--carry-from=1.6", "--carry-source=/old") })
        {
            Assert.That(text, Does.StartWith(Refusal17));
            Assert.That(text, Does.Contain("Remove --carry-from and --carry-source from the start command."));
        }
        Assert.That(Snapshot(), Is.EqualTo(before));
    }

    [TestCase("")]
    [TestCase("1.8\n")]
    [TestCase("abc\n")]
    public void AnUnknownMarker_IsRefused(string marker)
    {
        Write("line.txt", marker);
        Write("Saved/world.dat", "world");
        var before = Snapshot();

        Assert.That(Check(), Does.Contain("does not name a RimWorld line"));
        Assert.That(Prepare(), Does.Contain("does not name a RimWorld line"));
        Assert.That(Snapshot(), Is.EqualTo(before));
    }

    [Test]
    public void AnUnfinishedCarry_IsRefused()
    {
        Write("carry.partial", "token=abc\nfrom=1.6\nsource=/carry\nstarted=2026-12-01T09:00:00Z\n");
        Write("Saved/world.dat", "world");
        var before = Snapshot();

        foreach (var text in new[] { Check(), Prepare() })
        {
            Assert.That(text, Does.Contain("carry.partial"));
            Assert.That(text, Does.Contain("interrupted copy for RimWorld 1.7"));
            Assert.That(text, Does.Contain("/carry"));
            Assert.That(text, Does.Contain("2026-12-01T09:00:00Z"));
            Assert.That(text, Does.Contain("Restore the backup from before the switch."));
        }
        Assert.That(Snapshot(), Is.EqualTo(before));
    }

    // ---- files that cannot be read ----

    // A held file with FileShare.None cannot be read on any platform: ReadAllText throws an IOException.
    private FileStream Hold(string rel) =>
        new(dir.File(rel), FileMode.Open, FileAccess.Read, FileShare.None);

    [Test]
    public void AnUnreadableMarker_IsRefused_AndTheFolderIsUnchanged()
    {
        Write("line.txt", "1.6\n");
        Write("Saved/world.dat", "world");
        var before = Snapshot();
        using (Hold("line.txt"))
        {
            foreach (var text in new[] { Check(), Prepare() })
            {
                Assert.That(text, Does.StartWith($"Data directory check failed: cannot read {dir.File("line.txt")}"));
                Assert.That(text, Does.Contain("does not start"));
            }
        }
        Assert.That(Snapshot(), Is.EqualTo(before));
    }

    [Test]
    public void AMarkerThatIsAFolder_IsRefused()
    {
        Directory.CreateDirectory(dir.File("line.txt"));
        Write("Saved/world.dat", "world");
        var before = Snapshot();
        foreach (var text in new[] { Check(), Prepare() })
            Assert.That(text, Does.StartWith($"Data directory check failed: {dir.File("line.txt")} is a folder."));
        Assert.That(Snapshot(), Is.EqualTo(before));
    }

    [Test]
    public void AnUnreadableCarryTxt_StillGivesTheRefusal()
    {
        Write("line.txt", "1.7\n");
        Write("carry.txt", "source=/carry\ncarried=2026-12-01T10:00:00Z\n");
        using (Hold("carry.txt"))
        {
            foreach (var text in new[] { Check(), Prepare() })
            {
                Assert.That(text, Does.StartWith(Refusal17));
                Assert.That(text, Does.Not.Contain("was carried from"));
            }
        }
    }

    [Test]
    public void AnUnreadableCarryPartial_StillGivesTheRefusal()
    {
        Write("carry.partial", "token=abc\nsource=/carry\nstarted=2026-12-01T09:00:00Z\n");
        using (Hold("carry.partial"))
        {
            foreach (var text in new[] { Check(), Prepare() })
            {
                Assert.That(text, Does.Contain("an interrupted copy for RimWorld 1.7 (from an unknown source, started an unknown time)"));
                Assert.That(text, Does.Contain("Restore the backup from before the switch."));
            }
        }
    }

    // ---- the carry options ----

    [Test]
    public void AnArgumentThatOnlyStartsWithCarry_IsNoCarryOption()
    {
        Assert.That(Prepare("--carryfoo", "--carry-fromage"), Is.Null);
        Assert.That(logs.Any(l => l.Contains("carries nothing")), Is.False);

        Write("line.txt", "1.7\n");
        Assert.That(Check("--carryfoo"), Does.Not.Contain("Remove --carry-from"));
    }

    [Test]
    public void CarryOptions_OnA16Folder_AreIgnored()
    {
        Write("line.txt", "1.6\n");
        Write("players.toml", "version = 1\n");
        var before = Snapshot();

        Assert.That(Check("--carry-from=1.6", "--carry-source=/old"), Is.Null);
        Assert.That(Prepare("--carry-from=1.6", "--carry-source=/old"), Is.Null);

        Assert.That(logs.Count(l => l == "Data directory: this server runs RimWorld 1.6 and carries nothing; " +
                                        "--carry-from and --carry-source are ignored."), Is.EqualTo(1));
        Assert.That(Snapshot(), Is.EqualTo(before));
    }

    [Test]
    public void CarryOptions_OnANewFolder_AreIgnored_AndTheFolderIsMarked()
    {
        Assert.That(Prepare("--carry-from=1.6", "--carry-source=/old"), Is.Null);
        Assert.That(File.ReadAllText(dir.File("line.txt")), Is.EqualTo("1.6\n"));
        Assert.That(logs.Count(l => l.Contains("carries nothing")), Is.EqualTo(1));
    }

    // ---- the wiring ----

    [Test]
    public void ServerCs_ChecksTheLineBeforeTheProbe_AndMarksAfterIt()
    {
        var root = TestContext.CurrentContext.TestDirectory;
        while (!File.Exists(Path.Combine(root, "THIRD-PARTY-NOTICES.txt")))
            root = Path.GetDirectoryName(root)!;
        var text = File.ReadAllText(Path.Combine(root, "Source", "Server", "Server.cs")).Replace("\r\n", "\n");

        var client = text.IndexOf("OpsModule.TryRunClient(args)", StringComparison.Ordinal);
        var early = text.IndexOf("var lineRefusal = ServerDataLine.CheckBeforeUse(ServerDataDir.Value, args);", StringComparison.Ordinal);
        var check = text.IndexOf("ServerDataDirCheck.Check(", StringComparison.Ordinal);
        var prepare = text.IndexOf("var lineError = ServerDataLine.Prepare(ServerDataDir.Value, args);", StringComparison.Ordinal);
        var cd = text.IndexOf("Directory.SetCurrentDirectory(ServerDataDir.Value);", StringComparison.Ordinal);
        Assert.That(client, Is.GreaterThanOrEqualTo(0));
        Assert.That(early, Is.GreaterThan(client));
        Assert.That(check, Is.GreaterThan(early));
        Assert.That(prepare, Is.GreaterThan(check));
        Assert.That(cd, Is.GreaterThan(prepare));
        Assert.That(Regex.IsMatch(text[early..check],
            @"if \(lineRefusal != null\)\s*\{\s*ServerLog\.Error\(lineRefusal\);\s*Environment\.ExitCode = 1;\s*return;\s*\}"), Is.True);
        Assert.That(Regex.IsMatch(text[prepare..cd],
            @"if \(lineError != null\)\s*\{\s*ServerLog\.Error\(lineError\);\s*Environment\.ExitCode = 1;\s*return;\s*\}"), Is.True);
    }
}

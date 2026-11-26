using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

/// The seed locks of two runs at once (design-parallel-rig.md section 9): readers share, a writer is alone.
[TestFixture]
public class SeedLockTest
{
    private string temp = null!;
    private RunLayout layout = null!;

    [SetUp]
    public void SetUp()
    {
        temp = Path.Combine(Path.GetTempPath(), "mp-harness-seedlock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        layout = new RunLayout(temp);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(temp, true); }
        catch (IOException) { }
    }

    [Test]
    public void ReadersShare()
    {
        using var first = SeedLock.TryRead(layout, "plain");
        using var second = SeedLock.TryRead(layout, "plain");

        first.Should().NotBeNull();
        second.Should().NotBeNull();
        File.Exists(layout.SeedLockPath("plain")).Should().BeTrue();
    }

    [Test]
    public void WriterIsRefusedWhileAReaderHolds()
    {
        using (SeedLock.TryRead(layout, "two-colony"))
            SeedLock.TryWrite(layout, "two-colony").Should().BeNull();

        using var writer = SeedLock.TryWrite(layout, "two-colony");
        writer.Should().NotBeNull();
        SeedLock.TryWrite(layout, "other").Should().NotBeNull("another seed's lock is another file");
    }

    [Test]
    public void ReaderIsRefusedWhileAWriterHolds()
    {
        using (SeedLock.TryWrite(layout, "econ-ab"))
        {
            SeedLock.TryRead(layout, "econ-ab").Should().BeNull();
            SeedLock.TryWrite(layout, "econ-ab").Should().BeNull();
        }

        using var reader = SeedLock.TryRead(layout, "econ-ab");
        reader.Should().NotBeNull();
        SeedLock.Refusal("econ-ab").Should().Be("refused: seed econ-ab is in use by another run");
    }

    // A run that reads and writes one name holds the writer lock only: the set turns its own reader into the writer.
    [Test]
    public void Set_TurnsItsOwnReaderIntoTheWriter_AndRefusesAnotherRunsReader()
    {
        using (var set = new SeedLocks(layout))
        {
            set.Read("econ-ab").Should().BeNull();
            set.Read("econ-ab").Should().BeNull("a second read of a held name changes nothing");
            set.Write("econ-ab").Should().BeNull();
            set.Write("econ-ab").Should().BeNull();
            SeedLock.TryRead(layout, "econ-ab").Should().BeNull();
        }

        using (var released = SeedLock.TryWrite(layout, "econ-ab"))
            released.Should().NotBeNull("the set let its lock go");

        using var other = SeedLock.TryRead(layout, "plain");
        using var refused = new SeedLocks(layout);
        refused.Write("plain").Should().Be("refused: seed plain is in use by another run");
    }
}

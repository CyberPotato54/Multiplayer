using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

/// The soak's stop rule for disk (solo sessions plan, section 9.2): a run folder over 20 GB, or less than 50 GB free on
/// the run's drive, ends the run as stopped.
[TestFixture]
public class SoakLimitsTest
{
    private const long Gb = 1L << 30;

    [Test]
    public void TheLimitsAre20GbOfRunFolderAnd50GbFree()
    {
        SoakLimits.RunFolderMaxBytes.Should().Be(20 * Gb);
        SoakLimits.FreeMinBytes.Should().Be(50 * Gb);
        SoakLimits.CheckInterval.Should().Be(TimeSpan.FromMinutes(1));
    }

    [Test]
    public void RoomEnough_GivesNoStop()
    {
        SoakLimits.DiskStop(5 * Gb, 300 * Gb, "D:").Should().BeNull();
        SoakLimits.DiskStop(20 * Gb, 50 * Gb, "D:").Should().BeNull("both limits are inclusive");
    }

    [Test]
    public void ARunFolderOver20Gb_Stops()
    {
        SoakLimits.DiskStop(21 * Gb + Gb / 2, 300 * Gb, "D:")
            .Should().Be("the run folder holds 21.5 GB (limit 20 GB)");
    }

    [Test]
    public void LessThan50GbFree_Stops()
    {
        SoakLimits.DiskStop(Gb, 40 * Gb, "D:").Should().Be("40.0 GB free on D: (limit 50 GB)");
    }

    [Test]
    public void TheFolderLimitComesFirst()
    {
        SoakLimits.DiskStop(25 * Gb, 10 * Gb, "D:").Should().StartWith("the run folder holds");
    }
}

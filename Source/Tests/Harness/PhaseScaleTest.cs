using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// Rig B (phaseScale 5): the rig scaled its own limits only, so the driver's verb limits (join-faction 120 s) ran out. The
/// rig now hands the scale to each game process (-mpphasescale) and PlanRunner multiplies every verb's LimitSeconds by it.
/// </summary>
[TestFixture]
public class PhaseScaleTest
{
    private static RunRequest Request() =>
        new("pair-run", "plain", 600, 3, StandaloneDesyncCheck.Report, LaunchMode.Batch, LaunchMode.Batch, false);

    [Test]
    public void Limit_MultipliesByTheScale()
    {
        PhaseScale.Limit(120f, 5.0).Should().Be(600f);
        PhaseScale.Limit(30f, 2.5).Should().Be(75f);
    }

    [Test]
    public void Limit_DefaultScaleLeavesTheLimitAlone()
    {
        PhaseScale.Limit(120f, 1.0).Should().Be(120f);
        PhaseScale.Limit(120f, PhaseScale.Parse(null)).Should().Be(120f);
    }

    [TestCase(null, 1.0)]
    [TestCase("", 1.0)]
    [TestCase("1", 1.0)]
    [TestCase("5", 5.0)]
    [TestCase("2.5", 2.5)]
    [TestCase("junk", 1.0)]
    [TestCase("0.2", 1.0)]
    [TestCase("-3", 1.0)]
    [TestCase("9", 1.0)]
    [TestCase("NaN", 1.0)]
    public void Parse_ReadsTheArgumentAndFallsBackToOne(string? text, double expected)
    {
        PhaseScale.Parse(text).Should().Be(expected);
    }

    [Test]
    public void ArgFor_IsAbsentAtTheDefaultAndInvariantOtherwise()
    {
        PhaseScale.ArgFor(1.0).Should().BeNull();
        PhaseScale.ArgFor(5.0).Should().Be("-mpphasescale=5");
        PhaseScale.ArgFor(2.5).Should().Be("-mpphasescale=2.5");
    }

    [Test]
    public void ExtraArgsFor_GivesBothRolesTheScaleAndKeepsTheCultureFlag()
    {
        Rig.ExtraArgsFor(Request(), "a", 5.0).Should().Equal("-mpphasescale=5");
        Rig.ExtraArgsFor(Request() with { CultureB = "de-DE" }, "b", 5.0).Should().Equal("-mpculture=de-DE", "-mpphasescale=5");
        Rig.ExtraArgsFor(Request(), "a", 1.0).Should().BeNull();
        Rig.ExtraArgsFor(Request(), "a").Should().BeNull();
    }

    [Test]
    public void Driver_ReadsTheArgumentOnceScalesTheLimitAndLogsIt()
    {
        var boot = File.ReadAllText(DriverPath("HarnessBoot.cs"));
        boot.Should().Contain("PhaseScale.Arg");
        var runner = File.ReadAllText(DriverPath("PlanRunner.cs"));
        runner.Split("PhaseScale.Limit(current.LimitSeconds").Length.Should().Be(2, "one place compares the limit");
        runner.Should().NotContain("now - pollStart > current.LimitSeconds");
        runner.Should().Contain("phasescale");
    }

    private static string DriverPath(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "HarnessDriver", file)))
            dir = dir.Parent;
        return dir == null
            ? throw new InvalidOperationException("the repository root is not above the tests")
            : Path.Combine(dir.FullName, "Source", "HarnessDriver", file);
    }
}

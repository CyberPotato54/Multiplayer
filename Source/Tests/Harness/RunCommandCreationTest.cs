using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

/// The run options of the creation rows (design-sync 2.7) and the debug mode of the statics rows (14a). Every refusal
/// comes before the check for Windows, so each case ends with exit 3 on any OS.
[TestFixture]
public class RunCommandCreationTest
{
    private string emptyRoot = null!;

    [SetUp]
    public void SetUp()
    {
        emptyRoot = Path.Combine(Path.GetTempPath(), "mp-creation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(emptyRoot);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            Directory.Delete(emptyRoot, true);
        }
        catch (IOException)
        {
        }
    }

    private (int Code, string Text) Run(params string[] args)
    {
        var output = new StringWriter();
        var code = RunCommand.Execute(HarnessArgs.Parse(args.Append("--root").Append(emptyRoot).ToArray()), output);
        return (code, output.ToString());
    }

    [TestCase("--scenario", "TheAnomaly")]
    [TestCase("--ideo", "Unity_Family")]
    [TestCase("--cancel-first", "TheAnomaly")]
    [TestCase("--map-size", "200")]
    public void TheCreationOptions_BelongToSecondColony(string option, string value)
    {
        var (code, text) = Run("run", "pair-run", "--seed", "mf", option, value);

        code.Should().Be(ExitCodes.Error);
        text.Should().Contain("--scenario, --ideo, --structure, --cancel-first, --map-size belong to second-colony");
    }

    [Test]
    public void AMapSizeTheTabDoesNotOffer_IsRefused()
    {
        var (code, text) = Run("run", "second-colony", "--seed", "mf", "--map-size", "300");

        code.Should().Be(ExitCodes.Error);
        text.Should().Contain("--map-size must be one of 200, 225, 250, got '300'");
        Run("run", "second-colony", "--seed", "mf", "--map-size", "200", "--out-seed", "r2-5-200").Text.Should()
            .NotContain("--map-size must").And.NotContain("belong to");
    }

    [Test]
    public void AStructureWithoutAPreset_IsRefused()
    {
        var (code, text) = Run("run", "second-colony", "--seed", "mf", "--structure", "random");

        code.Should().Be(ExitCodes.Error);
        text.Should().Contain("--structure needs --ideo");
    }

    [Test]
    public void TheCreationOptions_PassTheirChecks()
    {
        var (_, text) = Run("run", "second-colony", "--seed", "mf-tribe", "--scenario", "Crashlanded", "--ideo",
            "Unity_Family", "--structure", "random", "--checkpoints", "3000", "--out-seed", "r2-1");

        text.Should().NotContain("usage:").And.NotContain("belong to").And.NotContain("--structure needs");
    }

    [Test]
    public void TheCableRow_NeedsDebugModeForItsGodModeBuild()
    {
        var (code, text) = Run("run", "cable-first-use", "--seed", "two-colony");

        code.Should().Be(ExitCodes.Error);
        text.Should().Contain("cable-first-use needs --debugmode");
        Run("run", "cable-first-use", "--seed", "two-colony", "--debugmode").Text.Should()
            .NotContain("needs --debugmode").And.NotContain("--debugmode applies");
        Run("run", "raid-delay", "--seed", "two-colony").Text.Should().NotContain("needs --debugmode");
        Run("run", "raid-delay", "--seed", "two-colony", "--debugmode").Text.Should().Contain("--debugmode applies");
    }

    [Test]
    public void DebugMode_StillRefusedForTheOtherRigScenarios()
    {
        var (code, text) = Run("run", "pair-run", "--debugmode");

        code.Should().Be(ExitCodes.Error);
        text.Should().Contain("--debugmode applies to hosted and the economy scenarios and cable-first-use");
    }
}

using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;

namespace Tests.Harness;

/// <summary>--culture-b: the rig gives instance B the game argument -mpculture, and the driver applies it only with that argument.</summary>
[TestFixture]
public class CultureOptionTest
{
    private static RunRequest Request(string? cultureB) =>
        new("pair-run", "plain", 600, 3, StandaloneDesyncCheck.Report, LaunchMode.Batch, LaunchMode.Batch, false)
            { CultureB = cultureB };

    [Test]
    public void ExtraArgsFor_GivesOnlyBTheCultureFlag()
    {
        Rig.ExtraArgsFor(Request("de-DE"), "a").Should().BeNull();
        Rig.ExtraArgsFor(Request("de-DE"), "b").Should().Equal("-mpculture=de-DE");
        Rig.ExtraArgsFor(Request(null), "a").Should().BeNull();
        Rig.ExtraArgsFor(Request(null), "b").Should().BeNull();
    }

    [Test]
    public void LaunchArguments_EndWithTheCultureFlag()
    {
        var spec = new InstanceSpec("b", "D", "HarnessB", "127.0.0.1:30512", "P", LaunchMode.Batch,
            Rig.ExtraArgsFor(Request("de-DE"), "b"));

        new LaunchProfile("1.6", "x").Arguments(spec).Last().Should().Be("-mpculture=de-DE");
    }

    [Test]
    public void HarnessBoot_AppliesTheCultureOnlyWithTheFlag()
    {
        var boot = File.ReadAllText(SourcePath("HarnessBoot.cs"));

        boot.Split("CultureOverride.Arg").Length.Should().Be(2, "one command line lookup");
        boot.Should().MatchRegex(@"if \(GenCommandLine\.TryGetCommandLineArg\(CultureOverride\.Arg, out var \w+\)[^\n]*\)\s*CultureOverride\.Apply\(\w+, events\);");
        boot.Split("CultureOverride.Apply(").Length.Should().Be(2, "one call");

        var patch = File.ReadAllText(SourcePath("CultureOverride.cs"));
        patch.Should().Contain("AccessTools.Method(typeof(CultureInfoUtility), nameof(CultureInfoUtility.EnsureEnglish))");
    }

    // T6a final review M7: a name that Mono does not know ends the run with a plan error, so it never goes on in en-US.
    [Test]
    public void AnUnknownCulture_WritesAPlanErrorAndPatchesNothing()
    {
        var patch = File.ReadAllText(SourcePath("CultureOverride.cs"));
        var unknown = System.Text.RegularExpressions.Regex.Match(patch,
            @"catch \(ArgumentException\)\s*\{(?<body>[^}]*)\}").Groups["body"].Value;

        unknown.Should().Contain("events.Write(\"culture\", (\"error\", \"unknown\"), (\"name\", name));");
        unknown.Should().Contain("events.Write(\"planerror\", (\"line\", \"0\"),");
        unknown.Should().Contain("events.Flush();");
        unknown.TrimEnd().Should().EndWith("return;");
        unknown.Should().NotContain("Harmony");
    }

    private static string SourcePath(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "HarnessDriver", file)))
            dir = dir.Parent;
        return dir == null
            ? throw new InvalidOperationException("the repository root is not above the tests")
            : Path.Combine(dir.FullName, "Source", "HarnessDriver", file);
    }
}

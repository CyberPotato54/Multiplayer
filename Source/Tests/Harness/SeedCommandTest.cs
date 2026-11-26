using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class SeedCommandTest
{
    [Test]
    public void MfLw_IsMultifactionAsyncWithLowestWins()
    {
        var run = Path.Combine("runs", "r");

        SeedCommand.Seeds["mf-lw"].Should().Be((true, true));
        SeedCommand.SeedTimeControls["mf-lw"].Should().Be("LowestWins");
        var lw = SeedCommand.SeedPlan(run, "mf-lw").Steps[0];
        lw.Verb.Should().Be("seed");
        lw.Args.Should().HaveCount(7);
        lw.Args[6].Should().Be("LowestWins");
        SeedCommand.SeedPlan(run, "mf").Steps[0].Args.Should().HaveCount(6);
        SeedCommand.SeedPlan(run, "plain").Steps[0].Args.Should().HaveCount(6);
    }
}

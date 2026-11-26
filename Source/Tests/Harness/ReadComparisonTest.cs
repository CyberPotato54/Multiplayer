using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using static Tests.Recordings;

namespace Tests.Harness;

/// The read verbs write what each role reads at the same tick (design-sync 2.7 and 14a). The digest reads neither the
/// scenario nor the ideoligions nor a static, so the verdict compares the reads of a and b: a pair that differs is a
/// desync with the token reads.
[TestFixture]
public class ReadComparisonTest
{
    private static RunFacts WithReads(string[] a, string[] b)
    {
        var run = CleanPairRun();
        return run with
        {
            Instances =
            [
                Instance("a", LaunchMode.Batch, CleanEvents(a)),
                Instance("b", LaunchMode.Batch, CleanEvents(b))
            ]
        };
    }

    [Test]
    public void EqualReads_Pass()
    {
        var v = Verdict.Decide(WithReads(
            ["read what=scenario tick=3000 text=Lost Tribe", "read what=ideo.f16 tick=3000 text=id=1 culture=Corunan"],
            ["read what=scenario tick=3000 text=Lost Tribe", "read what=ideo.f16 tick=3000 text=id=1 culture=Corunan"]),
            Known);

        v.Result.Should().Be("pass");
        v.Findings.Should().BeEmpty();
    }

    [Test]
    public void ADifferentRead_IsADesyncNamingBothValues()
    {
        var facts = WithReads(
            ["read what=scenario tick=3000 text=Lost Tribe", "read what=static.RaidDelayTicks tick=3000 text=300"],
            ["read what=scenario tick=3000 text=Crashlanded", "read what=static.RaidDelayTicks tick=3000 text=480"]);

        var v = Verdict.Decide(facts, Known);

        v.Result.Should().Be("desync");
        v.Reason.Should().Be("reads");
        v.ExitCode.Should().Be(1);
        v.Findings.Should().Equal("read scenario at 3000: a Lost Tribe, b Crashlanded",
            "read static.RaidDelayTicks at 3000: a 300, b 480");
    }

    [Test]
    public void AReadOfOneRoleOnly_OrAtAnotherTick_IsNotCompared()
    {
        Verdict.ReadDifferences(WithReads(["read what=scenario tick=3000 text=Lost Tribe"],
            ["read what=scenario tick=6000 text=Crashlanded"])).Should().BeEmpty();
        Verdict.ReadDifferences(WithReads(["read what=scenario tick=3000 text=Lost Tribe"], [])).Should().BeEmpty();
    }

    [Test]
    public void TheFirstReadOfARoleAtATick_IsTheOneCompared()
    {
        // A role that returns (a rejoin) can read a tick again; its first read is the one the other role's matches.
        Verdict.ReadDifferences(WithReads(["read what=scenario tick=3000 text=X"],
            ["read what=scenario tick=3000 text=X", "read what=scenario tick=3000 text=Y"])).Should().BeEmpty();
    }

    [Test]
    public void TheReadsComeAfterTheOtherDesyncTokens()
    {
        var facts = WithReads(["read what=scenario tick=3000 text=X"], ["read what=scenario tick=3000 text=Y"]) with
        {
            ServerLines = ["Desync reported by HarnessB at tick 3030."]
        };

        Verdict.Decide(facts, Known).Reason.Should().Be("client,reads");
    }
}

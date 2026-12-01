using FluentAssertions;
using Multiplayer.Harness;
using static Tests.Recordings;

namespace Tests.Harness;

/// How the verdict reads the drift healing oracle's result (HealResult).
[TestFixture]
public class VerdictHealTest
{
    private const string Differs =
        "Standalone desync check: HarnessB differs from reference HarnessA in the window starting at tick 3000: Wrong random state for the world.";

    private static readonly DigestDiff FaultDiff = new(3000, 0, "rand", "1", "2", "pair");

    private static VerdictResult Decide(RunFacts facts) => Verdict.Decide(facts, Known);

    private static HealResult Passed(HealKind kind = HealKind.Once) => new(kind, true, [], 3900, 1, 3000);

    private static RunFacts HealRun(HealResult? heal, params string[] lines)
    {
        var diverged = Poll(1, 3600, Block(3570, 1, [Seg(60, 3570, 100, 99, "open")], true, 3000));
        // As the product writes it: the diverged flag of B stays set at the fault tick for the rest of the run.
        var clean = Poll(1, 18000, Block(17970, 1, [Seg(60, 3030, 100, 99, "forget"), Seg(4000, 17970, 400, 399, "open")], true, 3000));
        return CleanPairRun() with
        {
            Polls = [diverged, clean], ServerLines = lines, Digest = Digest(firstDiff: FaultDiff), Heal = heal
        };
    }

    [Test]
    public void Heal_AcceptedDifferences_AreNotFindings_AndTheRunPasses()
    {
        var v = Decide(HealRun(Passed(), Differs));

        v.Result.Should().Be("pass");
        v.Detail.Should().Be("healed at join point 3900");
        v.Findings.Should().BeEmpty();
    }

    [Test]
    public void Heal_ASecondDiffers_IsADesync()
    {
        var second = Differs.Replace("tick 3000", "tick 9000");

        var v = Decide(HealRun(Passed(), Differs, second));

        v.Result.Should().Be("desync");
        v.Reason.Should().Be("monitor");
        v.Findings.Should().Contain(second).And.NotContain(Differs);
    }

    [Test]
    public void Heal_ADivergedFlagOfAnotherTick_IsStillAFinding()
    {
        var other = Poll(1, 9600, Block(9570, 1, [Seg(60, 9570, 100, 99, "open")], true, 9000));
        var run = HealRun(Passed(), Differs);

        var v = Decide(run with { Polls = [run.Polls[0], other, run.Polls[1]] });

        v.Result.Should().Be("desync");
        v.Findings.Should().Contain("HarnessB diverged at tick 9000");
    }

    [Test]
    public void Heal_WithAViolation_AndTheDifferencesStillThere_IsAFailWithTheViolationsAsDetail()
    {
        var heal = new HealResult(HealKind.Once, false, ["no chat line"], null);

        var v = Decide(HealRun(heal, Differs));

        v.Result.Should().Be("fail");
        v.Reason.Should().Be("heal");
        v.ExitCode.Should().Be(ExitCodes.Fail);
        v.Detail.Should().Be("no chat line");
        v.Findings.Should().Contain(Differs).And.Contain("heal: no chat line");
    }

    [Test]
    public void Heal_WithAViolationAndNoOtherFinding_FailsWithReasonHeal()
    {
        var heal = new HealResult(HealKind.Once, false, ["no chat line", "b rejoined twice"], null);
        var run = HealRun(heal);

        var v = Decide(run with { Polls = [run.Polls[1]], Digest = Digest() });

        v.Result.Should().Be("fail");
        v.Reason.Should().Be("heal");
        v.Detail.Should().Be("no chat line (and 1 more)");
    }

    [Test]
    public void NoHealFacts_BehavesAsBefore()
    {
        var v = Decide(HealRun(null, Differs));

        v.Result.Should().Be("desync");
        v.Findings.Should().Contain(Differs);
    }

    [Test]
    public void HealOff_AViolation_IsAFailWithItsOwnReason()
    {
        var heal = new HealResult(HealKind.Off, false, ["the server logged a heal line: x"], null);

        var v = Decide(HealRun(heal, Differs) with { Digest = Digest(), End = RigEnd.Finding });

        v.Result.Should().Be("fail");
        v.Reason.Should().Be("heal-off");
        v.ExitCode.Should().Be(ExitCodes.Fail);
        v.Findings.Should().Contain("heal-off: the server logged a heal line: x");
    }

    [Test]
    public void HealTwice_AViolation_IsAFail_AndTheCapHeldIsDesyncWithTheDetail()
    {
        var second = Differs.Replace("tick 3000", "tick 11000");
        var bad = Decide(HealRun(new HealResult(HealKind.Twice, false, ["no cap line"], null), Differs, second));
        var good = Decide(HealRun(Passed(HealKind.Twice), Differs, second));

        bad.Result.Should().Be("fail");
        bad.ExitCode.Should().Be(ExitCodes.Fail);
        good.Result.Should().Be("desync");
        good.ExitCode.Should().Be(ExitCodes.Desync);
        good.Detail.Should().Be("cap held at second fault");
    }

    [Test]
    public void HealViolation_OnARunThatErrored_StaysTheError()
    {
        var heal = new HealResult(HealKind.Once, false, ["no chat line"], null);

        var v = Decide(HealRun(heal) with { End = RigEnd.StartFailed, EndDetail = "no free port", Polls = [], Digest = Digest() });

        v.Result.Should().Be("error");
        v.Reason.Should().Be("start");
    }

    [Test]
    public void HealViolation_WithAClientDesync_StaysTheDesync()
    {
        var heal = new HealResult(HealKind.Once, false, ["no chat line"], null);
        var run = HealRun(heal, Differs, "Desync reported by HarnessB at tick 3500.");

        var v = Decide(run);

        v.Result.Should().Be("desync");
        v.Reason.Should().Contain("client");
    }

    [Test]
    public void HealOff_NoViolation_ReadsAsTheOrdinaryDesync()
    {
        var heal = new HealResult(HealKind.Off, true, [], null);

        var v = Decide(HealRun(heal, Differs) with { Digest = Digest() });

        v.Result.Should().Be("desync");
        v.Reason.Should().Be("monitor");
        v.Findings.Should().NotContain(f => f.StartsWith("heal"));
    }
}

using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Recordings;

namespace Tests.Harness;

/// <summary>
/// The `precondition` verb and its verdict rule. A row whose precondition did not come about on this run ends `inconclusive`
/// with the event line that says which precondition and its reading: never pass, never fail. A `leg` precondition leaves the
/// other legs of the row to decide (a failed check still fails the run); every other precondition makes the whole run
/// inconclusive, whatever else failed (the dependent checks have no meaning then).
/// </summary>
[TestFixture]
public class PreconditionTest
{
    private const string Header = "role = a\nevents = X:\\harness-root\\runs\\r\\a\\harness\\events.log\n";

    // ---- the verb ----

    [TestCase("caravan-pos 5000 !none caravan-there", null)]
    [TestCase("caravan-pos 5000 !none path-left leg", null)]
    [TestCase("thing-count 1:Human >=2 colonists", null)]
    [TestCase("caravan-pos 5000 !none", "precondition takes 4 to 5 arguments, got 3")]
    [TestCase("caravan-pos 5000 !none a b c", "precondition takes 4 to 5 arguments, got 6")]
    [TestCase("caravan-pos 5000 !none Bad_Name", "precondition: the name must be [a-z0-9-]+, got 'Bad_Name'")]
    [TestCase("caravan-pos 5000 !none ok-name often", "precondition: the fifth argument is leg or absent, got 'often'")]
    [TestCase("caravan-pos 5000 *>keep ok-name", "precondition: a precondition keeps no reading, got '*>keep'")]
    [TestCase("caravan-pos - !none ok-name", "precondition: caravan-pos needs a thing id, got '-'")]
    [TestCase("no-such-key - 1 ok-name", "precondition: the key must be one of")]
    public void TheVerb_TakesAReadAndAName_AndAnOptionalLegScope(string args, string? reason)
    {
        var refusal = DlcChecks.CheckPrecondition(args.Split(' '));
        if (reason == null)
            refusal.Should().BeNull();
        else
            refusal.Should().StartWith(reason);
        var plan = () => PlanParser.Parse(Header + "when playing do precondition " + args + "\n");
        if (reason == null)
            plan.Should().NotThrow();
        else
            plan.Should().Throw<PlanException>();
    }

    [Test]
    public void TheVerb_IsWiredInTheFivePlaces()
    {
        PlanVerbs.ArgCounts["precondition"].Should().Be((4, 5));
        PlanVerbs.ArgCounts.Keys.SkipWhile(k => k != "precondition").Take(2).Should().Equal("precondition", "select-thing"); // appended at the end, select-thing after it
        var root = DriverRulesTest.FindRepositoryRoot();
        File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "Verbs.cs"))
            .Should().Contain("[\"precondition\"] = runner => new PreconditionVerb(runner)");
        File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "DevActionVerbs.cs"))
            .Should().Contain("class PreconditionVerb").And.Contain("Checks.WritePrecondition");
        File.ReadAllText(Path.Combine(root, "docs", "harness.md")).Should().Contain("| `precondition key subject expected name [leg]` |");
    }

    [Test]
    public void TheText_NamesThePreconditionAndItsReading()
    {
        DlcChecks.PreconditionText("path-left", "caravan-path", "5000", ">=3000", "120")
            .Should().Be("path-left: caravan-path 5000: expected >=3000, read 120");
    }

    // ---- the verdict rule ----

    private static string Pre(string name, bool ok, string scope = "run") =>
        $"precondition name={name} ok={(ok ? "true" : "false")} scope={scope} text={name}: reading 4";

    private static RunFacts With(string role, params string[] extra)
    {
        var run = CleanPairRun();
        return run with
        {
            Instances = run.Instances.Select(i => i.Role == role ? Instance(role, i.Mode, CleanEvents(extra)) : i).ToList()
        };
    }

    private static VerdictResult Decide(RunFacts facts) => Verdict.Decide(facts, Known);

    [Test]
    public void AMetPrecondition_ChangesNothing()
    {
        Decide(With("b", Pre("path-left", true))).Result.Should().Be("pass");
    }

    [Test]
    public void AnUnmetPrecondition_EndsInconclusive_NeverPass_AndNamesItAndItsReading()
    {
        var v = Decide(With("b", Pre("path-left", false)));

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("precondition");
        v.ExitCode.Should().Be(2);
        v.Detail.Should().Contain("b").And.Contain("path-left").And.Contain("reading 4");
    }

    [Test]
    public void AnUnmetPrecondition_WinsOverAFailedCheck_AndSaysHowManyFailed()
    {
        var v = Decide(With("b", Pre("control-moves", false), "check verb=expect-read ok=false text=held: equal"));

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("precondition");
        v.Detail.Should().Contain("1 checks failed");
    }

    [Test]
    public void ALegPrecondition_WithNothingElseFailed_EndsInconclusive()
    {
        var v = Decide(With("b", Pre("rot-items", false, "leg")));

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("precondition");
        v.Detail.Should().Contain("rot-items");
    }

    [Test]
    public void ALegPrecondition_LeavesTheOtherLegsToDecide_AFailedCheckStillFailsTheRun()
    {
        var v = Decide(With("b", Pre("rot-items", false, "leg"), "check verb=expect-read ok=false text=held: equal"));

        v.Result.Should().Be("fail");
        v.Reason.Should().Be("check");
    }

    [Test]
    public void AnUnmetPrecondition_OnEitherRole_Counts()
    {
        Decide(With("a", Pre("x", false))).Reason.Should().Be("precondition");
    }

    [Test]
    public void ThePreconditionEvent_IsNotACheck_SoItNeverCountsAsAFailedCheck()
    {
        var facts = With("b", Pre("x", false, "leg"));
        Verdict.Checks(facts)["b"].Failed.Should().BeEmpty();
        Verdict.Checks(facts)["b"].Count.Should().Be(0);
    }

    [Test]
    public void TheUnmetPreconditions_AreFindings_SoTheOperatorSeesThemInTheVerdictFile()
    {
        var v = Decide(With("b", Pre("path-left", false)));

        v.Findings.Should().Contain(f => f.StartsWith("precondition: b ") && f.Contains("path-left"));
    }

    // ---- ported from the colony difficulty rows' require-read tests ----

    [Test]
    public void AMalformedPreconditionLine_CountsAsUnmet()
    {
        var v = Decide(With("a", "precondition text=no ok field"));

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("precondition");
    }

    [Test]
    public void AnUnmetPrecondition_AddsItsTokenToTheOthers_NeverDoubled()
    {
        var v = Decide(With("a", Pre("x", false)) with { End = RigEnd.Paused });

        v.Reason.Should().Contain("paused").And.Contain("precondition");
        v.Reason.Split(',').Count(t => t == "precondition").Should().Be(1);
    }

    [Test]
    public void TheDetail_NamesTheFirstUnmetOne_AndSaysHowManyMore()
    {
        var v = Decide(With("b", Pre("first", false), Pre("second", false), Pre("third", true)));

        v.Detail.Should().Contain("b: precondition first: reading 4").And.EndWith("(and 1 more)");
        v.Findings.Count(f => f.StartsWith("precondition:")).Should().Be(2);
    }

    [Test]
    public void ALegacyEventWithoutNameOrScope_IsAHardPrecondition()
    {
        var v = Decide(With("a", "precondition ok=false text=difficulty-def 16: expected Peaceful, read Custom"));

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("precondition");
    }

    [TestCase("difficulty-def spectator Peaceful pre-a", null)]
    [TestCase("dial spectator:classicMortars false pre-b", null)]
    [TestCase("dial 16:threatScale >$cB pre-c", null)]
    [TestCase("difficulty-def spectator *>keep pre-d", "precondition: a precondition keeps no reading, got '*>keep'")]
    [TestCase("thing-count 1:Human ~5/3 pre-e", "precondition: ~ is for expect-read, got '~5/3'")]
    [TestCase("colour x y pre-f", "precondition: the key must be one of")]
    [TestCase("dial spectator Peaceful pre-g", "precondition: dial needs <colony>:<dial>, got 'spectator'")]
    public void ThePreconditionVerb_TakesTheArgumentsOfExpectRead_WithoutAKeepOrAWithin(string line, string? reason)
    {
        var result = DlcChecks.CheckPrecondition(line.Split(' '));

        if (reason == null) result.Should().BeNull();
        else result.Should().StartWith(reason);
    }

    [Test]
    public void TheRequireReadVerb_IsGone()
    {
        PlanVerbs.ArgCounts.Should().NotContainKey("require-read");
        var root = DriverRulesTest.FindRepositoryRoot();
        File.Exists(Path.Combine(root, "Source", "HarnessDriver", "PreconditionVerbs.cs")).Should().BeFalse();
        File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "Verbs.cs")).Should().NotContain("require-read");
        File.ReadAllText(Path.Combine(root, "Source", "HarnessShared", "PlanParser.cs")).Should().NotContain("require-read");
    }
}

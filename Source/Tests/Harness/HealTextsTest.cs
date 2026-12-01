using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.HealCheckTest;
using static Tests.Recordings;

namespace Tests.Harness;

/// The texts of the merged drift healing (HealTexts) and how the oracle treats the lines it does not expect.
[TestFixture]
public class HealTextsTest
{
    private const string Phrase = "differs from reference";

    [Test]
    public void OnlyTheMonitorLinePattern_ContainsThePhraseDiffersFromReference()
    {
        var holding = HealTexts.Texts.Where(t => t.Value.Contains(Phrase, StringComparison.Ordinal)).Select(t => t.Key);

        holding.Should().Equal("MonitorDiffersPattern");
    }

    [Test]
    public void TheHealLines_AreNotMatchedByTheMonitorPatterns()
    {
        var checking = HealTexts.Checking("HarnessB", "HarnessA", "3000");

        System.Text.RegularExpressions.Regex.IsMatch(checking, HealTexts.MonitorDiffersPattern).Should().BeFalse();
        checking.Should().StartWith(HealTexts.HealPrefix).And.NotContain(HealTexts.MonitorDiffersMarker);
        HealCheck.IsHealLine(checking).Should().BeTrue();
    }

    [Test]
    public void TheVerdict_DoesNotCountAHealLineAsADifferesLine()
    {
        var run = CleanPairRun() with { ServerLines = [Checking] };

        var v = Verdict.Decide(run, Known);

        v.Result.Should().Be("pass");
        v.Findings.Should().BeEmpty();
    }

    private static Type? DriftHealTextsType() =>
        typeof(Multiplayer.Common.ServerTimingText).Assembly.GetType("Multiplayer.Common.DriftHealTexts");

    /// Each text is compared with the product's own function, so a product wording change breaks this test. The class
    /// DriftHealTexts (Source/Common/Standalone/DriftHealTexts.cs) comes with the drift healing: this branch was cut before
    /// it, so the test finds it by name and is ignored until the branch holds it (after the merge of int/v0.1.2).
    [Test]
    public void TheHealTexts_EqualTheProductsOwnTexts()
    {
        var type = DriftHealTextsType();
        if (type == null) Assert.Ignore("Multiplayer.Common.DriftHealTexts is not in this branch yet");

        string Call(string name, params object[] args) => (string)type!.GetMethod(name)!.Invoke(null, args)!;

        HealTexts.Checking("HarnessB", "HarnessA", "3000").Should().Be(Call("Checking", "HarnessB", "HarnessA", 3000, 10));
        HealTexts.Asked("HarnessB", "3900").Should().Be(Call("Asked", "HarnessB", 3900));
        HealTexts.Left("HarnessB").Should().Be(Call("Left", "HarnessB", "it was reloaded 1 time in the last hour"));
        HealTexts.Reload("3000").Should().Be(Call("Reload", 3000));
        HealTexts.Limit("11000").Should().Be(Call("Limit", 11000, 1));
        HealTexts.GaveUp.Should().Be((string)type!.GetField("GaveUp")!.GetRawConstantValue()!);
        Call("Checking", "B", "A", 1, 10).Should().StartWith(HealTexts.HealPrefix);
        Call("AbortedOwn", "HarnessA").Should().StartWith(HealTexts.JoinPointAbortedPrefix);
        ((string)type.GetField("ReasonHeld")!.GetRawConstantValue()!).Should().Be("the player's game differs from the reference and waits for a reload");
    }

    [Test]
    public void TheTimingAndCommandTexts_EqualTheProductsOwnTexts()
    {
        Multiplayer.Common.ServerTimingText.WorldForJoiner("HarnessB", 5, 9).Should()
            .StartWith(HealTexts.WorldForPrefix + "HarnessB built in ");
        HealCheck.IsWorldFor(Multiplayer.Common.ServerTimingText.WorldForJoiner("HarnessB", 5, 9), "HarnessB").Should().BeTrue();
        var timing = Multiplayer.Common.ServerTimingText.JoinPoint(3900, Multiplayer.Common.JoinPointCauses.Desync,
            "HarnessA", 1, 2, 3, Multiplayer.Common.ServerTimingText.Written);
        System.Text.RegularExpressions.Regex.Match(timing, HealTexts.TimingJoinPointPattern).Groups["cause"].Value
            .Should().Be(HealTexts.DesyncCause);
        Multiplayer.Common.LagTexts.L410("Sync", "HarnessB", "x").Should().StartWith(HealTexts.DroppedCommandPrefix);
    }

    // The literals below are the wording of the merged product (Source/Common/Standalone/DriftHealTexts.cs on
    // int/v0.1.2); the test above compares them with the product itself once the branch holds the class.
    [Test]
    public void TheTexts_AreTheMergedWording()
    {
        HealTexts.Checking("HarnessB", "HarnessA", "3000").Should()
            .Be("Desync heal: HarnessB drifted from HarnessA at tick 3000. Checking in 10 seconds.");
        HealTexts.Left("HarnessB").Should().Be("Desync heal: HarnessB is left as it is: it was reloaded 1 time in the last hour.");
        HealTexts.Limit("9000").Should().Contain("reloaded it 1 time in the last hour");
    }

    [Test]
    public void AnUnknownWhy_IsAFailureWithItsTextShown()
    {
        var lines = GoodLines();
        lines.Insert(lines.IndexOf(Checking) + 1, $"Desync heal: {B} is left as it is: the heal failed with InvalidOperationException.");

        var r = HealCheck.Judge(Facts(lines));

        r.Healed.Should().BeFalse();
        r.Violations.Should().Contain(x => x.Contains("the heal failed with InvalidOperationException"));
    }

    [Test]
    public void TheMajorityGuardLine_IsAFailureWithItsTextShown()
    {
        var lines = GoodLines();
        lines.Insert(lines.IndexOf(Checking) + 1, "Desync heal: 2 of 2 other players differ from reference HarnessA, so the reference is the likely one that drifted. Nobody is reloaded.");

        HealCheck.Judge(Facts(lines)).Violations.Should().Contain(x => x.Contains("an unexpected heal line") && x.Contains("2 of 2"));
    }

    [Test]
    public void TheGaveUpChat_IsAViolation()
    {
        var b = GoodB();
        b.Add(Ev("chat", (EventLine.TextKey, HealTexts.GaveUp)));

        HealCheck.Judge(Facts(b: b)).Violations.Should().ContainSingle(x => x.Contains("could not reload"));
    }

    [TestCase("Sync"), TestCase("Designator"), TestCase("DebugTools")]
    public void ADroppedCommandLine_OfAnyHeldType_IsAllowed(string type)
    {
        var lines = GoodLines();
        lines.Insert(lines.IndexOf(Checking) + 1, $"Command policy: dropped {type} from {B}: the player's game differs from the reference and waits for a reload.");

        HealCheck.Judge(Facts(lines)).Healed.Should().BeTrue();
        HealCheck.IsHealLine(lines[2]).Should().BeTrue();
    }

    [Test]
    public void AHoldNoticeInTheChat_IsNotAViolation()
    {
        var b = GoodB();
        b.Insert(3, Ev("chat", (EventLine.TextKey, "Your order was not sent: the server is checking your game against the others. Try again in a few seconds.")));

        HealCheck.Judge(Facts(b: b)).Healed.Should().BeTrue();
    }

    [Test]
    public void Twice_AnUnknownHealLineAfterTheSecondFault_IsAViolation()
    {
        var lines = new List<string>(GoodLines())
        {
            Differs.Replace("tick 3000:", "tick 11000:"),
            Checking.Replace("tick 3000.", "tick 11000."),
            $"Desync heal: {B} is left as it is: it was reloaded 1 time in the last hour.",
            $"Desync heal: {B} is left as it is: the heal failed with InvalidOperationException."
        };

        var r = HealCheck.JudgeTwice(new HealFacts(lines, A, B, GoodA(), GoodB(), DigestA(14000), DigestB(14000), [Poll()], GoodStatus()));

        r.Violations.Should().Contain(x => x.Contains("unexpected heal line after the second fault") &&
                                           x.Contains("InvalidOperationException"));
    }
}

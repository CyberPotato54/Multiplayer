using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.HealCheckTest;
using static Tests.Recordings;

namespace Tests.Harness;

/// The cap row (R-HEAL3): the first fault heals, the second is left as it is.
[TestFixture]
public class HealTwiceTest
{
    private const int T2 = 11000;

    private static readonly string Differs2 =
        Differs.Replace($"tick {T}:", $"tick {T2}:");

    private static readonly string Checking2 =
        Checking.Replace($"tick {T}.", $"tick {T2}.");

    private static readonly string Cap =
        $"Desync heal: {B} is left as it is: it was reloaded 1 time in the last hour.";

    private static readonly string ChatLimit =
        $"Your game drifted from the server's at tick {T2}. The server has reloaded it 1 time in the last hour, so it leaves it as it is now. Leave to the main menu and join again to reload it yourself.";

    private static List<string> Lines() => [..GoodLines(), Differs2, Checking2, Cap];

    private static List<HarnessEvent> EventsB()
    {
        var b = GoodB();
        b.Add(Ev("chat", (EventLine.TextKey, ChatLimit)));
        return b;
    }

    /// B equals A from the reload to 9,000 and differs after the second fault.
    private static string DigestBTwice() =>
        Level0(1, 2999, t => "a" + t) + "\n" + Level0(3000, 4200, t => "x" + t) + "\n" +
        Level0(J, 10999, t => "a" + t) + "\n" + Level0(T2, 14000, t => "y" + t);

    private static HealFacts Twice(List<string>? lines = null, List<HarnessEvent>? b = null, string? digestB = null,
        string? status = "good") =>
        new(lines ?? Lines(), A, B, GoodA(), b ?? EventsB(), DigestA(14000), digestB ?? DigestBTwice(),
            [Poll()], status == "good" ? GoodStatus() : status);

    // R-HEAL3 leaves the second fault as it is, so B is diverged again at the end by design: the check must not need the flag
    // to clear, and passes with the sticky flag of a 0.1.2 server and with a flag that stands at the second fault.
    [Test]
    public void JudgeTwice_DoesNotRequireTheFlagToClear()
    {
        var facts = Twice() with { Polls = [Poll(cleared: false)] };

        HealCheck.JudgeTwice(facts).Violations.Should().BeEmpty();
    }

    [Test]
    public void JudgeTwice_TheCapHolds_Passes()
    {
        var r = HealCheck.JudgeTwice(Twice());

        r.Violations.Should().BeEmpty();
        r.Healed.Should().BeTrue();
        r.Kind.Should().Be(HealKind.Twice);
        r.HealTick.Should().Be(J);
        r.AcceptedDiffers.Should().Be(1);
    }

    [Test]
    public void JudgeTwice_ASecondRejoin_IsAViolation()
    {
        var lines = Lines();
        lines.Add($"Desync heal: asked {B} to reload from the join point at tick 11900.");
        lines.Add(WorldB);

        var r = HealCheck.JudgeTwice(Twice(lines));

        r.Healed.Should().BeFalse();
        r.Violations.Should().Contain(x => x.Contains("a second time")).And.Contain(x => x.Contains("its world 2 times"));
        r.AcceptedDiffers.Should().Be(0);
    }

    [Test]
    public void JudgeTwice_NoCapLine_IsAViolation()
    {
        var lines = Lines();
        lines.Remove(Cap);

        HealCheck.JudgeTwice(Twice(lines)).Violations.Should().ContainSingle(x => x.Contains("cap line"));
    }

    [Test]
    public void JudgeTwice_NoCapChat_IsAViolation()
    {
        HealCheck.JudgeTwice(Twice(b: GoodB())).Violations.Should().ContainSingle(x => x.Contains("cap chat line"));
    }

    [Test]
    public void JudgeTwice_ACapChatWithTheWrongCount_IsAViolation()
    {
        var b = EventsB();
        b[^1] = Ev("chat", (EventLine.TextKey, ChatLimit.Replace("1 time ", "2 times ")));

        HealCheck.JudgeTwice(Twice(b: b)).Violations.Should().ContainSingle(x => x.Contains("cap chat line"));
    }

    [Test]
    public void JudgeTwice_NoSecondDiffersLine_IsAViolation()
    {
        var lines = GoodLines();

        var r = HealCheck.JudgeTwice(Twice(lines));

        r.Violations.Should().Contain(x => x.Contains("expected exactly 2 differs lines"));
    }

    [Test]
    public void JudgeTwice_ASecondFaultOutsideTheWindow_IsAViolation()
    {
        var lines = Lines().Select(l => l.Replace($"tick {T2}", "tick 10500")).ToList();

        HealCheck.JudgeTwice(Twice(lines)).Violations.Should().Contain(x => x.Contains("second differs line names tick 10500"));
    }

    [Test]
    public void JudgeTwice_DigestsDifferBetweenTheReloadAndTheSecondFault_IsAViolation()
    {
        var wrong = Level0(1, 2999, t => "a" + t) + "\n" + Level0(3000, 14000, t => "x" + t);

        HealCheck.JudgeTwice(Twice(digestB: wrong)).Violations.Should().Contain(x => x.Contains("differ after the reload"));
    }

    [Test]
    public void ModeRefusal_FaultHealTwiceNeedsLog() =>
        HealCheck.ModeRefusal("fault-heal-twice", Multiplayer.Common.StandaloneDesyncCheck.Report).Should()
            .Contain("fault-heal-twice needs --mode Log");

    [Test]
    public void Verdict_TheCapHeld_IsDesyncMonitorWithTheCapDetail()
    {
        var run = CleanPairRun() with
        {
            ServerLines = [Differs, Differs2],
            Digest = Digest(firstDiff: new DigestDiff(3000, 0, "rand", "1", "2", "pair")),
            Heal = new HealResult(HealKind.Twice, true, [], J, 1, T)
        };

        var v = Verdict.Decide(run, Known);

        v.Result.Should().Be("desync");
        v.Reason.Should().Be("monitor");
        v.Detail.Should().Be("cap held at second fault");
        v.Findings.Should().Contain(Differs2).And.NotContain(Differs);
    }
}

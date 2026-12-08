using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Recordings;

namespace Tests.Harness;

/// The drift healing oracle (HealCheck) on literal lines, events and digests: no rig.
[TestFixture]
public class HealCheckTest
{
    internal const string A = "HarnessA", B = "HarnessB";
    internal const int T = 3000, J = 3900;

    internal static readonly string Differs =
        $"Standalone desync check: {B} differs from reference {A} in the window starting at tick {T}: Wrong random state for the world.";

    internal static readonly string Checking = $"Desync heal: {B} drifted from {A} at tick {T}. Checking in 10 seconds.";
    internal static readonly string Started = $"Join point started at tick {J} by {A}.";
    internal static readonly string Completed = $"Join point completed at tick {J}.";
    internal static readonly string Timing = $"Timing: join point at tick {J} (desync, issuer {A}): upload after 40 ms, world bytes 9, write 3 ms (written).";
    internal static readonly string Asked = $"Desync heal: asked {B} to reload from the join point at tick {J}.";
    internal static readonly string Matches = $"Standalone desync check: {B} matches reference {A} at tick 4300 (120 bytes).";
    internal static readonly string ChatToB = $"Your game drifted from the server's at tick {T}. The server reloads it now from the world it has stored. Keep the game open.";

    internal static HarnessEvent Ev(string name, params (string, string)[] fields) =>
        HarnessEvent.Create(EventTime, name, fields);

    internal static readonly string WorldA = $"Timing: world for {A} built in 40 ms, bytes 900.";
    internal static readonly string WorldB = $"Timing: world for {B} built in 40 ms, bytes 900.";

    internal static List<string> GoodLines() =>
        [WorldA, WorldB, Differs, Checking, Started, Timing, Completed, Asked, WorldB, Matches];

    internal static List<HarnessEvent> GoodA() => [Ev("boot"), Ev("playing", ("timer", "0"))];

    internal static List<HarnessEvent> GoodB() =>
    [
        Ev("boot"), Ev("playing", ("timer", "0")), Ev("chat", (EventLine.TextKey, ChatToB)),
        Ev("playing", ("timer", J.ToString()))
    ];

    /// Level 0 lines for ticks from..to, with a level 1 line at every multiple of 600.
    internal static string Level0(int from, int to, Func<int, string> value)
    {
        var lines = new List<string>();
        for (var t = from; t <= to; t++)
        {
            lines.Add($"t={t} rand={value(t)}");
            if (t % 600 == 0) lines.Add($"s t={t} items={value(t)}");
        }

        return string.Join("\n", lines);
    }

    internal static string DigestA(int to = 9000) => Level0(1, to, t => "a" + t);

    /// B drifts from 3000, runs on to 4200, is reloaded to J and then equals A (unless healed is false).
    internal static string DigestB(int to = 9000, bool healed = true) =>
        Level0(1, 2999, t => "a" + t) + "\n" + Level0(3000, 4200, t => "x" + t) + "\n" +
        Level0(J, to, t => healed ? "a" + t : "x" + t);

    internal static string GoodStatus() => "{\"desync\":{\"mode\":\"Log\",\"heal\":true,\"healed\":1}}";

    /// A poll as the v0.1.3 server writes it after a heal: B's segment opened after the join point has compared a window and
    /// the stats book has cleared B's diverged flag (`diverged=false`), keeping the tick of the last divergence as `at`.
    /// healthy false has no such segment. cleared false is the 0.1.2 book, which never clears the flag (the control input of
    /// the R-HEAL1 check that reads the cleared flag).
    internal static SyncStatsPoll Poll(bool healthy = true, bool cleared = true) =>
        Recordings.Poll(1, 9000, Block(8970, 1,
            healthy
                ? [Seg(60, 3030, 100, 99, "forget"), Seg(4000, 8970, 160, 159, "open")]
                : [Seg(60, 3030, 100, 99, "forget")], !cleared, T));

    internal static HealFacts Facts(List<string>? lines = null, List<HarnessEvent>? a = null, List<HarnessEvent>? b = null,
        string? digestA = null, string? digestB = null, SyncStatsPoll? poll = null, string? status = "good") =>
        new(lines ?? GoodLines(), A, B, a ?? GoodA(), b ?? GoodB(), digestA ?? DigestA(), digestB ?? DigestB(),
            [poll ?? Poll()], status == "good" ? GoodStatus() : status);

    [Test]
    public void Judge_ACompleteHeal_Passes()
    {
        var r = HealCheck.Judge(Facts());

        r.Violations.Should().BeEmpty();
        r.Healed.Should().BeTrue();
        r.HealTick.Should().Be(J);
        r.AcceptedDiffers.Should().Be(1);
        r.AcceptedAt.Should().Be(T);
    }

    private static void One(HealResult r, string text)
    {
        r.Healed.Should().BeFalse();
        r.Violations.Should().ContainSingle(x => x.Contains(text), string.Join(" | ", r.Violations));
        r.AcceptedDiffers.Should().Be(0);
    }

    [Test]
    public void NoDiffersLine()
    {
        var lines = GoodLines();
        lines.Remove(Differs);

        HealCheck.Judge(Facts(lines)).Violations.Should().Contain(x => x.Contains($"no differs line for {B}"));
    }

    [Test]
    public void TwoDiffersLines()
    {
        var lines = GoodLines();
        lines.Add(Differs.Replace("tick 3000", "tick 3600"));

        One(HealCheck.Judge(Facts(lines)), "expected exactly 1 differs line");
    }

    [Test]
    public void DiffersForA()
    {
        var lines = GoodLines();
        lines.Add(Differs.Replace(B + " differs", A + " differs").Replace("reference " + A, "reference " + B));

        One(HealCheck.Judge(Facts(lines)), $"a differs line for {A}");
    }

    [Test]
    public void TickOutsideTheWindow()
    {
        var lines = GoodLines().Select(l => l.Replace($"tick {T}", "tick 3100")).ToList();
        var b = GoodB();
        b[2] = Ev("chat", (EventLine.TextKey, ChatToB.Replace($"tick {T}", "tick 3100")));

        One(HealCheck.Judge(Facts(lines, b: b)), "outside 2971 to 3030");
    }

    [Test]
    public void MissingChatLine()
    {
        var b = GoodB();
        b.RemoveAt(2);

        One(HealCheck.Judge(Facts(b: b)), "expected exactly one chat line");
    }

    [Test]
    public void ChatLineToA()
    {
        var a = GoodA();
        a.Insert(1, Ev("chat", (EventLine.TextKey, ChatToB)));

        One(HealCheck.Judge(Facts(a: a)), "was told its game drifted");
    }

    [Test]
    public void ChatAfterTheReload()
    {
        var b = GoodB();
        var chat = b[2];
        b.RemoveAt(2);
        b.Add(chat);

        One(HealCheck.Judge(Facts(b: b)), "no playing event after the chat line");
    }

    [Test]
    public void TwoRejoinsOfB()
    {
        var lines = GoodLines();
        lines.Insert(lines.IndexOf(Matches), WorldB);

        One(HealCheck.Judge(Facts(lines)), $"sent {B} its world 2 times");
    }

    [Test]
    public void ACatchUp_AddsPlayingEventsButNoWorldLine_AndStillPasses()
    {
        var b = GoodB();
        b.Add(Ev("playing", ("timer", "4100")));
        var a = GoodA();
        a.Add(Ev("playing", ("timer", "4000")));

        HealCheck.Judge(Facts(a: a, b: b)).Healed.Should().BeTrue();
    }

    [Test]
    public void ARejoined()
    {
        var lines = GoodLines();
        lines.Insert(lines.IndexOf(Matches), WorldA);

        One(HealCheck.Judge(Facts(lines)), $"sent {A}, the reference, its world 1 times");
    }

    [Test]
    public void ProcessRestartOfB()
    {
        var b = GoodB();
        b.Insert(3, Ev("boot"));

        One(HealCheck.Judge(Facts(b: b)), $"{B} restarted its process");
    }

    [Test]
    public void HealSkippedLine()
    {
        var lines = GoodLines();
        lines.Insert(lines.IndexOf(Checking) + 1, $"Desync heal: {B} is left as it is: it was reloaded 3 times in the last hour.");

        var r = HealCheck.Judge(Facts(lines));

        r.Violations.Should().Contain(x => x.Contains("left the player as it is"));
        r.Healed.Should().BeFalse();
    }

    [Test]
    public void NoJoinPointWithCauseDesync()
    {
        var lines = GoodLines();
        lines[lines.IndexOf(Timing)] = Timing.Replace("(desync,", "(command,");

        One(HealCheck.Judge(Facts(lines)), "no join point with the cause 'desync'");
    }

    [Test]
    public void ARollbackAcrossTheJoinPoint()
    {
        var a = Level0(1, 4200, t => "a" + t) + "\n" + Level0(J, 9000, t => "a" + t);

        var r = HealCheck.Judge(Facts(digestA: a));

        r.Violations.Should().Contain(x => x.Contains("the reference was rolled back"));
    }

    [Test]
    public void DigestDiffersAfterTheHeal()
    {
        One(HealCheck.Judge(Facts(digestB: DigestB(healed: false))), "the digests differ after the reload");
    }

    [Test]
    public void TooFewComparedTicksAfterTheHeal()
    {
        var r = HealCheck.Judge(Facts(digestA: DigestA(4500), digestB: DigestB(4500)));

        r.Violations.Should().ContainSingle(x => x.Contains("ticks were compared after the reload"));
    }

    [Test]
    public void NoSegmentOfBAfterTheJoinPointInTheLastPoll()
    {
        One(HealCheck.Judge(Facts(poll: Poll(healthy: false))), "holds no segment of HarnessB that compared a window");
    }

    // The control: the 0.1.2 server never clears the flag, so the last poll still says `diverged=true at=<fault tick>` after a
    // heal that worked. The check reads RED on that server by design (the operator runs the row once against it).
    [Test]
    public void TheStickyFlagOfA012Server_FailsTheCheck_EvenWithTheSegmentOfAHealthyHeal()
    {
        var r = HealCheck.Judge(Facts(poll: Poll(cleared: false)));

        One(r, "the last syncstats poll still shows HarnessB diverged after the heal");
    }

    [Test]
    public void TheClearedFlag_WithTheSegment_IsWhatAHealthyHealLooksLike()
    {
        var poll = Poll();

        poll.Players.Single(p => p.Player == "HarnessB").Diverged.Should().BeFalse();
        poll.Players.Single(p => p.Player == "HarnessB").At.Should().Be(T, "the book keeps the tick of the last divergence");
        HealCheck.Judge(Facts(poll: poll)).Violations.Should().BeEmpty();
    }

    // The flag clears and the segment is missing: both conditions are needed (a flag that cleared with no compared window after
    // the join point is no evidence that B was compared again).
    [Test]
    public void ACleanFlag_WithNoSegmentAfterTheJoinPoint_Fails_AndBothViolationsAreNamedWhenBothHold()
    {
        One(HealCheck.Judge(Facts(poll: Poll(healthy: false, cleared: true))), "holds no segment of HarnessB");
        var both = HealCheck.Judge(Facts(poll: Poll(healthy: false, cleared: false)));
        both.Violations.Should().Contain(x => x.Contains("holds no segment of HarnessB"))
            .And.Contain(x => x.Contains("still shows HarnessB diverged"));
    }

    [Test]
    public void ARunWithNoPollForB_FailsInsteadOfPassing()
    {
        var facts = Facts() with
        {
            Polls = [Recordings.Poll(1, 9000, Block(8970, 1, [Seg(60, 3030, 100, 99, "forget"), Seg(4000, 8970, 160, 159, "open")])
                .Replace("player=HarnessB reference=false", "player=HarnessC reference=false"))]
        };

        HealCheck.Judge(facts).Violations.Should().Contain(x => x.Contains("holds no player line for HarnessB"));
    }

    [TestCase("tick 3899", false)]
    [TestCase("tick 3900", true)]
    [TestCase("tick 3901", true)]
    [TestCase("tick 4300", true)]
    public void TheMatchesLine_IsAcceptedAtTheJoinPointTickOrLater(string tick, bool accepted)
    {
        var lines = GoodLines();
        lines[lines.IndexOf(Matches)] = Matches.Replace("tick 4300", tick);

        var r = HealCheck.Judge(Facts(lines));

        r.Healed.Should().Be(accepted, string.Join(" | ", r.Violations));
        if (!accepted) r.Violations.Should().ContainSingle(x => x.Contains("earlier than the join point"));
    }

    [Test]
    public void AJoinPointAbortedLine_IsAViolationShowingItsText()
    {
        var lines = GoodLines();
        lines.Insert(lines.IndexOf(Started), $"Join point aborted: the issuer {B} differs from the reference and its world is not stored.");

        var r = HealCheck.Judge(Facts(lines));

        r.Healed.Should().BeFalse();
        r.Violations.Should().Contain(x => x.Contains("a join point was aborted: Join point aborted: the issuer HarnessB"));
    }

    [Test]
    public void StatusWithoutTheHealCount()
    {
        One(HealCheck.Judge(Facts(status: "{\"desync\":{\"heal\":true,\"healed\":0}}")), "desync.healed is not 1");
    }

    [Test]
    public void StatusMissing()
    {
        One(HealCheck.Judge(Facts(status: null)), "status.json was not written");
    }

    [Test]
    public void TwoMatchLinesAfterTheReload()
    {
        var lines = GoodLines();
        lines.Add(Matches.Replace("4300", "4900"));

        One(HealCheck.Judge(Facts(lines)), "exactly one 'matches reference' line");
    }

    [Test]
    public void Judge_TheDroppedCommandLine_IsAllowed()
    {
        var lines = GoodLines();
        lines.Insert(lines.IndexOf(Checking) + 1, $"Command policy: dropped Sync from {B}: the player's game differs from the reference and waits for a reload.");

        HealCheck.Judge(Facts(lines)).Healed.Should().BeTrue();
    }

    // ---- The off switch (R-HEAL2) ----

    [Test]
    public void JudgeOff_NoHealLines_Passes()
    {
        var facts = Facts([WorldB, Differs], b: [Ev("boot"), Ev("playing", ("timer", "0"))], status: "{\"desync\":{\"heal\":false}}");

        var r = HealCheck.JudgeOff(facts);

        r.Violations.Should().BeEmpty();
        r.Kind.Should().Be(HealKind.Off);
    }

    [Test]
    public void JudgeOff_AStatusFileWithoutTheField_IsAViolation() =>
        HealCheck.JudgeOff(Facts([WorldB, Differs], b: [Ev("playing", ("timer", "0"))], status: "{}")).Violations
            .Should().ContainSingle(x => x.Contains("has no desync.heal"));

    [Test]
    public void JudgeOff_NoStatusFile_IsAViolation() =>
        HealCheck.JudgeOff(Facts([WorldB, Differs], b: [Ev("playing", ("timer", "0"))], status: null)).Violations
            .Should().ContainSingle(x => x.Contains("has no desync.heal"));

    [Test]
    public void JudgeOff_AHealLine_IsAViolation()
    {
        var r = HealCheck.JudgeOff(Facts([WorldB, Differs, Checking], status: "{\"desync\":{\"heal\":false}}"));

        r.Violations.Should().ContainSingle(x => x.Contains("logged a heal line"));
    }

    [Test]
    public void JudgeOff_ASecondWorldOfB_IsAViolation_ButExtraPlayingEventsAreNot()
    {
        var r = HealCheck.JudgeOff(Facts([WorldB, Differs, WorldB], b: GoodB(), status: "{\"desync\":{\"heal\":false}}"));
        r.Violations.Should().ContainSingle(x => x.Contains("its world 2 times"));

        HealCheck.JudgeOff(Facts([WorldB, Differs], b: GoodB(), status: "{\"desync\":{\"heal\":false}}")).Violations
            .Should().BeEmpty();
    }

    [Test]
    public void JudgeOff_HealTrueInTheStatus_IsAViolation()
    {
        var r = HealCheck.JudgeOff(Facts([WorldB, Differs], status: GoodStatus()));

        r.Violations.Should().ContainSingle(x => x.Contains("is true"));
    }

    // ---- The mode refusal and the line filter ----

    [TestCase(StandaloneDesyncCheck.Report, true)]
    [TestCase(StandaloneDesyncCheck.Off, true)]
    [TestCase(StandaloneDesyncCheck.Log, false)]
    public void ModeRefusal_FaultHealNeedsLog(StandaloneDesyncCheck mode, bool refused) =>
        (HealCheck.ModeRefusal("fault-heal", mode) != null).Should().Be(refused);

    [Test]
    public void ModeRefusal_OtherScenarios_NeverRefuse() =>
        HealCheck.ModeRefusal("fault-count", StandaloneDesyncCheck.Report).Should().BeNull();

    [TestCase("Desync heal: x", true)]
    [TestCase("Join point started at tick 5 by HarnessA.", true)]
    [TestCase("Join point completed at tick 5.", true)]
    [TestCase("Timing: join point at tick 5 (desync, issuer HarnessA): upload", true)]
    [TestCase("Standalone desync check: HarnessB matches reference HarnessA at tick 5 (1 bytes).", true)]
    [TestCase("Standalone desync check: HarnessB differs from reference HarnessA in the window starting at tick 5: x.", true)]
    [TestCase("Standalone desync check: reference is now HarnessA.", false)]
    [TestCase("Timing: command log (x) written", false)]
    public void IsHealLine_Table(string text, bool expected) => HealCheck.IsHealLine(text).Should().Be(expected);
}

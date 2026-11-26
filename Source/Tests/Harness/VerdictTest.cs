using System.Text.Json;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using static Tests.Recordings;

namespace Tests.Harness;

[TestFixture]
public class VerdictTest
{
    private const string Differs =
        "Standalone desync check: HarnessB differs from reference HarnessA in the window starting at tick 3000: hash.";

    private static VerdictResult Decide(RunFacts facts) => Verdict.Decide(facts, Known);

    private static RunFacts WithPoll(string block, int tick = 18000) =>
        CleanPairRun() with { Polls = [Poll(1, tick, block)] };

    private static RunFacts WithExtraErrors(string role, params string[] extraEvents)
    {
        var run = CleanPairRun();
        var instances = run.Instances.Select(i => i.Role == role
            ? Instance(role, i.Mode, CleanEvents(extraEvents)) : i).ToList();
        return run with { Instances = instances };
    }

    private static RunFacts WithoutAtlasOn(string role, LaunchMode mode)
    {
        var run = CleanPairRun();
        var bare = Instance(role, mode, "boot version=0.11.5 mode=batch", "playing timer=0", "mark name=end timer=18000");
        return run with { Instances = run.Instances.Select(i => i.Role == role ? bare : i).ToList() };
    }

    [Test]
    public void Pass_WhenEveryWindowWasCompared()
    {
        var v = Decide(CleanPairRun());

        v.Result.Should().Be("pass");
        v.Reason.Should().Be("");
        v.ExitCode.Should().Be(0);
        v.EndTick.Should().Be(18000);
    }

    [Test]
    public void Desync_WhenAPollShowsADivergedPlayer()
    {
        var v = Decide(WithPoll(Block(17970, 1, [Seg(60, 17970, 598, 596, "open")], diverged: true, at: 3000)));

        v.Result.Should().Be("desync");
        v.Reason.Should().Be("monitor");
        v.ExitCode.Should().Be(1);
        v.Findings.Should().Contain("HarnessB diverged at tick 3000");
    }

    [Test]
    public void Desync_WhenAnInstanceReportsDesynced()
    {
        var run = WithExtraErrors("b", @"desynced tick=3030 zip=<data>\MpDesyncs\Desync-00.zip");

        var v = Decide(run);

        v.Result.Should().Be("desync");
        v.Reason.Should().Be("client");
        v.Findings.Should().Contain(@"b desynced at tick 3030, zip <data>\MpDesyncs\Desync-00.zip");
    }

    [Test]
    public void Desync_FromTheServersLines()
    {
        var run = CleanPairRun() with
        {
            ServerLines = [Differs, "Desync reported by HarnessB at tick 3030."]
        };

        var v = Decide(run);

        v.Result.Should().Be("desync");
        v.Reason.Should().Be("monitor,client");
        v.ExitCode.Should().Be(1);
    }

    [Test]
    public void Desync_AfterAJoinPoint_NamesTheIssuer()
    {
        var run = CleanPairRun() with
        {
            ServerLines = ["Join point started at tick 1800 by HarnessA.", Differs]
        };

        var v = Decide(run);

        v.Result.Should().Be("desync");
        v.Findings.Should().Contain("after: Join point started at tick 1800 by HarnessA.");
    }

    [Test]
    public void Desync_WinsOverAnInstanceThatDidNotReachTheEnd()
    {
        var run = WithPoll(Block(17970, 1, [Seg(60, 17970, 598, 596, "open")], diverged: true, at: 3000)) with
        {
            End = RigEnd.Finding,
            Instances = [Instance("a", LaunchMode.Batch, "boot version=1 mode=batch"),
                Instance("b", LaunchMode.Batch, "boot version=1 mode=batch")]
        };

        Decide(run).Result.Should().Be("desync");
    }

    [Test]
    public void Error_WhenAnInstanceDidNotStart()
    {
        var run = CleanPairRun() with { End = RigEnd.StartFailed, EndDetail = "b did not reach playing within 120 s" };

        var v = Decide(run);

        v.Result.Should().Be("error");
        v.Reason.Should().Be("start");
        v.ExitCode.Should().Be(3);
        v.Detail.Should().Be("b did not reach playing within 120 s");
    }

    [Test]
    public void Inconclusive_WhenTheOwnersGameStoppedTheRun_WithNoOtherReason()
    {
        var run = CleanPairRun() with { End = RigEnd.OwnersGame, EndDetail = "the owner's game runs: C:/x/RimWorldWin64.exe" };

        var v = Decide(run);

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("owners-game");
        v.ExitCode.Should().Be(2);
        v.Detail.Should().Be("the owner's game runs: C:/x/RimWorldWin64.exe");
    }

    [TestCase(100, 90, "pass")]
    [TestCase(100, 89, "coverage")]
    [TestCase(30, 26, "pass")]
    [TestCase(30, 25, "coverage")]
    public void Coverage_Tolerance(int expected, int compared, string outcome)
    {
        var v = Decide(WithPoll(Block(17970, 1, [Seg(60, 17970, expected, compared, "open")])));

        if (outcome == "pass")
            v.Result.Should().Be("pass");
        else
        {
            v.Result.Should().Be("inconclusive");
            v.Reason.Should().Be("coverage");
        }
    }

    [Test]
    public void Pass_AfterARejoin_WithAForgetSegmentAndANewOne()
    {
        var run = WithPoll(RejoinBlock) with
        {
            Events = [new RunEvent(1, 0, "join", "HarnessA"), new RunEvent(1, 61, "join", "HarnessB"),
                new RunEvent(1, 6000, "rejoin", "HarnessB")]
        };

        Decide(run).Result.Should().Be("pass");
    }

    [Test]
    public void Inconclusive_WhenNoSegmentComparedAfterARejoin()
    {
        var run = WithPoll(Block(17970, 1, [Seg(60, 5970, 199, 198, "forget")])) with
        {
            Events = [new RunEvent(1, 0, "join", "HarnessA"), new RunEvent(1, 61, "join", "HarnessB"),
                new RunEvent(1, 6000, "rejoin", "HarnessB")]
        };

        var v = Decide(run);

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("coverage");
        v.CoverageMessages.Should().Contain("no comparison of HarnessB after rejoin at tick 6000 (epoch 1)");
    }

    [Test]
    public void CoverageRule2_SoloGap_IsSkipped()
    {
        // B leaves at 3,000, A reconnects alone at 6,000, the server restarts at 9,000 and B returns at 9,100.
        var run = RestartRun() with
        {
            Polls = [Poll(1, 9000, Block(8970, 1, [Seg(60, 2970, 99, 98, "open")])),
                Poll(2, 18000, RestartBlocks[1])],
            Events = [new RunEvent(1, 0, "join", "HarnessA"), new RunEvent(1, 61, "join", "HarnessB"),
                new RunEvent(1, 6000, "connect", "HarnessA"), new RunEvent(2, 9000, "restart", "server"),
                new RunEvent(2, 9100, "connect", "HarnessB")],
            Played = [new PlaySpan("HarnessA", 1, 0, 9000), new PlaySpan("HarnessB", 1, 61, 3000),
                new PlaySpan("HarnessA", 2, 9000, 18000), new PlaySpan("HarnessB", 2, 9100, 18000)]
        };

        var v = Decide(run);

        v.CoverageMessages.Should().NotContain(m => m.Contains("(epoch 1)"));
        Coverage.Skipped(run).Should().Contain(
            "HarnessB after connect at tick 6000 (epoch 1): played less than 600 ticks after it");
        var json = VerdictJson.Write(v, run, new RunInfo("pair-run", "m", "s", "g", LaunchMode.Batch, LaunchMode.Batch,
            1, []));
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var written = doc.RootElement.GetProperty("coverageSkipped").EnumerateArray().Select(e => e.GetString());
        written.Should().Equal(Coverage.Skipped(run));
        written.Should().Contain("HarnessB after connect at tick 6000 (epoch 1): played less than 600 ticks after it");
    }

    private static RunFacts RejoinWithBSpanEndingAt(int to) =>
        WithPoll(Block(17970, 1, [Seg(60, 5970, 199, 198, "forget")])) with
        {
            Events = [new RunEvent(1, 0, "join", "HarnessA"), new RunEvent(1, 61, "join", "HarnessB"),
                new RunEvent(1, 6000, "rejoin", "HarnessB")],
            Played = [new PlaySpan("HarnessA", 1, 0, 18000), new PlaySpan("HarnessB", 1, 61, to)]
        };

    [Test]
    public void CoverageRule2_PlayedFewerThanRestartGraceTicks_IsSkipped()
    {
        var run = RejoinWithBSpanEndingAt(6599);

        Decide(run).CoverageMessages.Should().NotContain(m => m.Contains("no comparison of HarnessB"));
        Coverage.Skipped(run).Should().ContainSingle(m => m.StartsWith("HarnessB after rejoin"));
    }

    [Test]
    public void CoverageRule2_ASpanThatStartsAfterTheEventCountsOnlyItsOwnLength()
    {
        var run = RejoinWithBSpanEndingAt(0) with
        {
            Played = [new PlaySpan("HarnessA", 1, 0, 18000), new PlaySpan("HarnessB", 1, 6400, 6700)]
        };

        Decide(run).CoverageMessages.Should().NotContain(m => m.Contains("no comparison of HarnessB"));
        Coverage.Skipped(run).Should().ContainSingle(m => m.StartsWith("HarnessB after rejoin"));
    }

    [Test]
    public void CoverageSkipped_ListsNoPairOfAnEventNearTheEpochsLastPoll()
    {
        // The reference plays 100 ticks after the rejoin, so it is listed for that. A second event at 17500 is within
        // 600 ticks of the poll at 17970, so no pair of it is judged and none is listed.
        var run = WithPoll(Block(17970, 1, [Seg(60, 5970, 199, 198, "forget")])) with
        {
            Events = [new RunEvent(1, 0, "join", "HarnessA"), new RunEvent(1, 61, "join", "HarnessB"),
                new RunEvent(1, 6000, "rejoin", "HarnessB"), new RunEvent(1, 17500, "rejoin", "HarnessB")],
            Played = [new PlaySpan("HarnessA", 1, 0, 6100), new PlaySpan("HarnessB", 1, 61, 17600)]
        };

        // B played alone for all but 100 ticks after the rejoin at 6000, so that pair is an exemption and is listed.
        Coverage.Skipped(run).Should().Equal(
            "HarnessA after join at tick 0 (epoch 1): the reference of the epoch's last poll",
            "HarnessA after join at tick 61 (epoch 1): the reference of the epoch's last poll",
            "HarnessA after rejoin at tick 6000 (epoch 1): played less than 600 ticks after it",
            "HarnessB after rejoin at tick 6000 (epoch 1): the reference or alone for all but under 600 ticks of its " +
            "time after it");
    }

    private const string ReferenceText = ": the reference of the epoch's last poll";

    [Test]
    public void CoverageSkipped_ListsTheReferenceOfTheEpochsLastPoll()
    {
        // A is the reference of the one segment, so the rule never asks whether the monitor compared it.
        var run = CleanPairRun() with
        {
            Events = [new RunEvent(1, 0, "join", "HarnessA"), new RunEvent(1, 61, "join", "HarnessB"),
                new RunEvent(1, 6000, "rejoin", "HarnessB")],
            Played = [new PlaySpan("HarnessA", 1, 0, 18000), new PlaySpan("HarnessB", 1, 61, 18000)]
        };

        Decide(run).CoverageMessages.Should().BeEmpty();
        Coverage.Skipped(run).Should().Equal(
            "HarnessA after join at tick 0 (epoch 1)" + ReferenceText,
            "HarnessA after join at tick 61 (epoch 1)" + ReferenceText,
            "HarnessA after rejoin at tick 6000 (epoch 1)" + ReferenceText);
    }

    [Test]
    public void CoverageSkipped_DoesNotListAReferenceThatComparedAWindowAfterTheEvent()
    {
        // B is the reference of the last poll but was compared to A in a segment that ends after the join at 61.
        var run = CleanPairRun() with
        {
            Polls = [Poll(1, 18000, Block(17970, 1, [Seg(60, 17970, 598, 596, "open")], reference: "HarnessB"))],
            Events = [new RunEvent(1, 61, "join", "HarnessB")]
        };

        Coverage.Skipped(run).Should().NotContain(m => m.StartsWith("HarnessB"));
    }

    [Test]
    public void CoverageSkipped_ListsAPlayerThatWasTheReferenceForAllItsTime_WithoutPlaySpans()
    {
        // A's time from its join at 9,106 to the poll at 18,221 is the reference segment of B: nothing was left for the
        // monitor to compare. Without play spans that time runs from the event to the poll.
        var run = CleanPairRun() with
        {
            Polls = [Poll(1, 18221, Block(18181, 4, [Seg(9106, 18221, 182, 182, "reference")], reference: "none"))],
            Events = [new RunEvent(1, 9106, "join", "HarnessA")],
            Played = null
        };

        Decide(run).CoverageMessages.Should().BeEmpty();
        Coverage.Skipped(run).Should().Equal(
            "HarnessA after join at tick 9106 (epoch 1): the reference or alone for all but under 600 ticks of its " +
            "time after it");
    }

    [Test]
    public void CoverageSkipped_DoesNotListAPairThatComparedAWindowAfterTheEvent()
    {
        // B compared 300 ticks after the join at 9,106, then was the reference of A to the poll: its time left over is
        // under 600 ticks, an exemption, but it compared a window after the event, so nothing was left out.
        var run = CleanPairRun() with
        {
            Polls = [Poll(1, 18221, Block(18181, 4,
                [Seg(9100, 9400, 6, 6, "forget"), Seg(9400, 18221, 176, 176, "reference", "HarnessA", "HarnessB")],
                reference: "none"))],
            Events = [new RunEvent(1, 9106, "join", "HarnessA")],
            Played = null
        };

        Coverage.Skipped(run).Should().BeEmpty();
    }

    [Test]
    public void CoverageRule2_PlayedExactlyRestartGraceTicks_Counts()
    {
        var run = RejoinWithBSpanEndingAt(6600);

        Decide(run).CoverageMessages.Should()
            .Contain("no comparison of HarnessB after rejoin at tick 6000 (epoch 1)");
        Coverage.Skipped(run).Should().OnlyContain(m => m.EndsWith(ReferenceText));
    }

    [Test]
    public void CoverageRule2_SoloGap_WithoutSpans_IsStillAMessage()
    {
        var run = RestartRun() with
        {
            Polls = [Poll(1, 9000, Block(8970, 1, [Seg(60, 2970, 99, 98, "open")])),
                Poll(2, 18000, RestartBlocks[1])],
            Events = [new RunEvent(1, 0, "join", "HarnessA"), new RunEvent(1, 6000, "connect", "HarnessA"),
                new RunEvent(2, 9000, "restart", "server")]
        };

        Decide(run).CoverageMessages.Should()
            .Contain("no comparison of HarnessB after connect at tick 6000 (epoch 1)");
    }

    /// The last poll of an epoch in which A played alone, was then the reference for all of B's time, and left first;
    /// B stays and the monitor holds no reference (hold-refuse-restart, Night 1 rows 5, 9 and 10).
    private static RunFacts ReferenceForAllItsTimeRun(params PlaySpan[] played) =>
        CleanPairRun() with
        {
            Polls = [Poll(1, 18221, Block(18181, 4, [Seg(10681, 15061, 146, 147, "reference")], reference: "none"))],
            Events = [new RunEvent(1, 9106, "join", "HarnessA"), new RunEvent(1, 10705, "join", "HarnessB")],
            Played = played
        };

    [Test]
    public void CoverageRule2_ThePlayerThatWasTheReferenceForAllItsTime_IsNotFlagged()
    {
        // A played 9,106 to 15,105: alone until B arrived, then the reference of the segment 10,681 to 15,061.
        var run = ReferenceForAllItsTimeRun(new PlaySpan("HarnessA", 1, 9106, 15105),
            new PlaySpan("HarnessB", 1, 10705, 18221));

        Decide(run).CoverageMessages.Should().NotContain(m => m.Contains("no comparison of HarnessA"));
    }

    [Test]
    public void CoverageRule2_ThePlayerThatWasTheReferenceForAllItsTime_IsNotFlagged_WithoutSpans()
    {
        // Without spans the player's time runs from the event to the poll; the reference segment covers only part of
        // it, so the message stands: the rule skips nothing it cannot account for.
        var run = ReferenceForAllItsTimeRun() with { Played = null };

        Decide(run).CoverageMessages.Should().Contain("no comparison of HarnessA after join at tick 9106 (epoch 1)");
    }

    [Test]
    public void CoverageRule2_APlayerThatPlayedWithAnotherAndWasNeverCompared_IsStillFlagged()
    {
        // A kept playing 3,000 more ticks after the segment ended, while B played: that time had no comparison.
        var run = ReferenceForAllItsTimeRun(new PlaySpan("HarnessA", 1, 9106, 18000),
            new PlaySpan("HarnessB", 1, 10705, 18221));

        Decide(run).CoverageMessages.Should().Contain("no comparison of HarnessA after join at tick 9106 (epoch 1)");
    }

    [Test]
    public void CoverageRule2_SpansOfAnotherEpochDoNotCountAsPlayingWithAnother()
    {
        // The server was killed and restarted: epoch 2 reuses the timers of epoch 1, and B played 9,106 to 15,105
        // in it. That says nothing about epoch 1, where A was alone for 1,575 ticks and the reference for the rest.
        var run = ReferenceForAllItsTimeRun(new PlaySpan("HarnessA", 1, 9106, 15105),
            new PlaySpan("HarnessB", 1, 10705, 18221), new PlaySpan("HarnessB", 2, 9106, 15105)) with
        {
            Epochs = 2,
            Polls = [Poll(1, 18221, Block(18181, 4, [Seg(10681, 15061, 146, 147, "reference")], reference: "none")),
                Poll(2, 16000, Block(15970, 1, [Seg(9106, 15970, 100, 100, "open")]))]
        };

        Decide(run).CoverageMessages.Should().NotContain(m => m.Contains("no comparison of HarnessA"));
    }

    [Test]
    public void CoverageRule2_TimeBeforeTheEventDoesNotCount()
    {
        // A's span starts at 5,000, long before the rejoin at 15,000, and B plays all that time. After the event A is
        // the reference of every segment, so it has nothing left to compare.
        var run = CleanPairRun() with
        {
            Polls = [Poll(1, 16300, Block(16260, 4, [Seg(10681, 15700, 146, 147, "reference")], reference: "none"))],
            Events = [new RunEvent(1, 15000, "rejoin", "HarnessA")],
            Played = [new PlaySpan("HarnessA", 1, 5000, 15700), new PlaySpan("HarnessB", 1, 5000, 15700)]
        };

        Decide(run).CoverageMessages.Should().NotContain(m => m.Contains("no comparison of HarnessA"));
    }

    /// Row 10 of Night 1 (solo-cycles): the poll has no segments at all, because A and B never played together.
    private static RunFacts AloneInTurnsRun() =>
        CleanPairRun() with
        {
            Epochs = 2,
            Polls = [Poll(1, 18000, CleanBlock), Poll(2, 34400, Block(-1, 0, [], reference: "none"))],
            Events = [new RunEvent(2, 22339, "join", "HarnessA"), new RunEvent(2, 28353, "join", "HarnessB")],
            Played = [new PlaySpan("HarnessA", 2, 22339, 28306), new PlaySpan("HarnessB", 2, 28353, 34348)]
        };

    [Test]
    public void CoverageRule2_TwoPlayersThatPlayedAloneInTurns_AreNotFlagged()
    {
        var run = AloneInTurnsRun();

        Decide(run).CoverageMessages.Should().NotContain(m => m.Contains("(epoch 2)"));
        const string alone = ": the reference or alone for all but under 600 ticks of its time after it";
        Coverage.Skipped(run).Should().Equal(
            "HarnessA after join at tick 22339 (epoch 2)" + alone,
            "HarnessB after join at tick 22339 (epoch 2)" + alone,
            "HarnessA after join at tick 28353 (epoch 2): played less than 600 ticks after it",
            "HarnessB after join at tick 28353 (epoch 2)" + alone);
    }

    [Test]
    public void CoverageRule2_TwoPlayersThatPlayedTogetherInTurns_AreStillFlagged()
    {
        // B joins while A is still playing, for 1,000 ticks, and no segment compared them.
        var run = AloneInTurnsRun() with
        {
            Played = [new PlaySpan("HarnessA", 2, 22339, 29353), new PlaySpan("HarnessB", 2, 28353, 34348)]
        };

        Decide(run).CoverageMessages.Should().Contain("no comparison of HarnessA after join at tick 22339 (epoch 2)");
        Coverage.Skipped(run).Should().BeEmpty();
    }

    [Test]
    public void CoverageRule2_Rejoin_Unchanged()
    {
        var events = new[]
        {
            new RunEvent(1, 0, "join", "HarnessA"), new RunEvent(1, 61, "join", "HarnessB"),
            new RunEvent(1, 6000, "rejoin", "HarnessB")
        };
        var played = new[] { new PlaySpan("HarnessA", 1, 0, 18000), new PlaySpan("HarnessB", 1, 61, 18000) };

        var missing = WithPoll(Block(17970, 1, [Seg(60, 5970, 199, 198, "forget")])) with
        {
            Events = events, Played = played
        };
        var found = Decide(missing);
        found.Result.Should().Be("inconclusive");
        found.CoverageMessages.Should().Contain("no comparison of HarnessB after rejoin at tick 6000 (epoch 1)");
        Coverage.Skipped(missing).Should().OnlyContain(m => m.EndsWith(ReferenceText));

        var compared = WithPoll(Block(17970, 1, [Seg(60, 17970, 598, 596, "open")])) with
        {
            Events = events, Played = played
        };
        Decide(compared).Result.Should().Be("pass");
    }

    [Test]
    public void Pass_WhenTheRejoinCameLessThan600TicksBeforeTheEnd()
    {
        var run = WithPoll(Block(17970, 1, [Seg(60, 17000, 565, 564, "forget")])) with
        {
            Events = [new RunEvent(1, 0, "join", "HarnessA"), new RunEvent(1, 61, "join", "HarnessB"),
                new RunEvent(1, 17500, "rejoin", "HarnessB")]
        };

        Decide(run).Result.Should().Be("pass");
    }

    [Test]
    public void Pass_AfterAReferenceChange()
    {
        var run = WithPoll(Block(17970, 2, [Seg(60, 8970, 298, 297, "reference"), Seg(9030, 17970, 297, 296, "open")]));

        Decide(run).Result.Should().Be("pass");
    }

    private static RunFacts RestartRun(bool withEpochOnePoll = true)
    {
        var polls = new List<SyncStatsPoll>();
        if (withEpochOnePoll) polls.Add(Poll(1, 9000, RestartBlocks[0]));
        polls.Add(Poll(2, 18000, RestartBlocks[1]));
        return CleanPairRun() with
        {
            Epochs = 2,
            Polls = polls,
            Events = [new RunEvent(1, 0, "join", "HarnessA"), new RunEvent(1, 61, "join", "HarnessB"),
                new RunEvent(2, 9000, "restart", "server")]
        };
    }

    [Test]
    public void Pass_AfterAServerRestart_SummingTwoEpochs() => Decide(RestartRun()).Result.Should().Be("pass");

    [Test]
    public void Pass_WhenAJoinPointLostOneWindow() =>
        Decide(WithPoll(Block(17970, 1, [Seg(60, 17970, 598, 597, "open")]))).Result.Should().Be("pass");

    [Test]
    public void Inconclusive_WhenTheLastReferenceOpinionIsStale()
    {
        var v = Decide(WithPoll(Block(17600, 1, [Seg(60, 17970, 598, 596, "open")])));

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("coverage");
        v.CoverageMessages.Should()
            .Contain("the last reference opinion (tick 17600) is 400 ticks older than the clock (18000)");
    }

    [Test]
    public void Inconclusive_WhenNoPollWasParsed()
    {
        var run = CleanPairRun() with { Polls = [], Epochs = 1 };

        var v = Decide(run);

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("coverage");
        v.ExitCode.Should().Be(2);
        v.CoverageMessages.Should().Equal("no syncstats poll in epoch 1", "no final syncstats poll");
        var json = JsonDocument.Parse(VerdictJson.Write(v, run, Info()));
        json.RootElement.GetProperty("ticks").GetProperty("end").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Test]
    public void Inconclusive_WhenAnEpochHasNoPoll()
    {
        var v = Decide(RestartRun(withEpochOnePoll: false));

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("coverage");
        v.CoverageMessages.Should().Contain("no syncstats poll in epoch 1");
    }

    [Test]
    public void Inconclusive_Paused()
    {
        const string detail = "the last reference opinion stood at 9000 for 60 s while the clock moved to 12180";
        var v = Decide(CleanPairRun() with { End = RigEnd.Paused, EndDetail = detail });

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("paused");
        v.Detail.Should().Be(detail);
    }

    [Test]
    public void Inconclusive_UnknownError()
    {
        var v = Decide(WithExtraErrors("a", "error key=00000000000000b2 text=Something new"));

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("error-unknown,error-one-sided");
        v.Errors.ByRole["a"].Unknown.Should().Be(1);
        v.Errors.ByRole["a"].Known.Should().Be(1);
    }

    [Test]
    public void Inconclusive_OneSidedKnownError()
    {
        var v = Decide(WithoutAtlasOn("a", LaunchMode.Batch));

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("error-one-sided");
        v.Errors.OneSided.Should().Equal("b: " + AtlasError);
    }

    [Test]
    public void MixedRun_ExemptsBatchOnlyErrors()
    {
        var run = WithoutAtlasOn("a", LaunchMode.Windowed);

        Decide(run).Result.Should().Be("pass");
    }

    private const string SimText = "HarnessB 4200 Map cmd exception (Designator): boom";

    [Test]
    public void Inconclusive_OneSidedSimulationError_KeepsTheLines()
    {
        var v = Decide(WithExtraErrors("b", "error key=00000000000000c3 text=" + SimText));

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("sim-error-one-sided,error-unknown,error-one-sided");
        v.Errors.SimErrorLines.Should().Equal("b: " + SimText);
    }

    [Test]
    public void Desync_KeepsSimulationErrorLines()
    {
        var run = WithExtraErrors("b", "error key=00000000000000c3 text=" + SimText) with
        {
            ServerLines = [Differs]
        };

        var v = Decide(run);

        v.Result.Should().Be("desync");
        v.Errors.SimErrorLines.Should().Equal("b: " + SimText);
    }

    [Test]
    public void Inconclusive_LogLimit()
    {
        var v = Decide(WithExtraErrors("a", "loglimit"));

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("loglimit");
        v.Errors.LogLimit.Should().BeTrue();
    }

    [Test]
    public void ServerErrors_UseTheServerScope()
    {
        var known = CleanPairRun() with
        {
            ServerErrors = ["SendRaw() called with invalid connection state (127.0.0.1:1): Disconnected"]
        };
        var unknown = CleanPairRun() with { ServerErrors = ["Exception in tick"] };

        Decide(known).Result.Should().Be("pass");
        var v = Decide(unknown);
        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("error-unknown");
        v.Errors.Server.Unknown.Should().Be(1);
    }

    /// A stop share of 3.04 % must not read as 3 % (the threshold FeelMetrics flags), so the block keeps five decimals.
    [Test]
    public void SoakHoursBlock_KeepsTheStopShareAtFiveDecimals()
    {
        var hour = new SoakHour(0, 600, new KindFigure(0, 0, 0), new KindFigure(0, 0, 0), new KindFigure(0, 0, 0),
            new KindFigure(0, 0, 0), 0.0304, 12.3456, new KindFigure(0, 0, 0), null, 0, null, null, [], 0, 0, 0, 0);
        var run = CleanPairRun() with { Soak = new SoakTable([hour], []) };

        var root = JsonDocument.Parse(VerdictJson.Write(Decide(run), run, Info())).RootElement;

        var written = root.GetProperty("soakHours").GetProperty("hours")[0];
        written.GetProperty("stopShare").GetDouble().Should().Be(0.0304);
        written.GetProperty("timerRate").GetDouble().Should().Be(12.35);
    }

    private static RunInfo Info() =>
        new("restart-run", "abc1234", "def5678", "1.6.4871 rev590", LaunchMode.Batch, LaunchMode.Batch, 420, []);

    [Test]
    public void VerdictJson_PinsEachResourceAndWorldByteField()
    {
        var start = new DateTime(2026, 11, 15, 9, 30, 0, DateTimeKind.Utc);
        var block = new ResourceBlock(
            [new ProcessFigures("b", 2, start, 7, new Medians(11, 12), new Medians(21, 22), new Medians(31, 32), 1.4545,
                1.3636)],
            [new HourBaseline("b", 3, 4, new Medians(41, 42))],
            [new DirFigure("server/Saved", 51, 52)]);
        var sizes = new[] { new WorldSizeLine(1800, "manual", "HarnessA", 61, 62, 63, "ok") };
        var run = CleanPairRun() with { Resources = block, WorldSizes = sizes };

        var root = JsonDocument.Parse(VerdictJson.Write(Decide(run), run, Info())).RootElement;

        var p = root.GetProperty("resources").GetProperty("processes")[0];
        p.GetProperty("role").GetString().Should().Be("b");
        p.GetProperty("process").GetInt32().Should().Be(2);
        p.GetProperty("samples").GetInt32().Should().Be(7);
        p.GetProperty("baseline").GetProperty("workingSet").GetInt64().Should().Be(11);
        p.GetProperty("baseline").GetProperty("privateBytes").GetInt64().Should().Be(12);
        p.GetProperty("firstTen").GetProperty("workingSet").GetInt64().Should().Be(21);
        p.GetProperty("firstTen").GetProperty("privateBytes").GetInt64().Should().Be(22);
        p.GetProperty("lastTen").GetProperty("workingSet").GetInt64().Should().Be(31);
        p.GetProperty("lastTen").GetProperty("privateBytes").GetInt64().Should().Be(32);
        p.GetProperty("workingSetRatio").GetDouble().Should().Be(1.4545);
        p.GetProperty("privateRatio").GetDouble().Should().Be(1.3636);
        var h = root.GetProperty("resources").GetProperty("hours")[0];
        h.GetProperty("role").GetString().Should().Be("b");
        h.GetProperty("hour").GetInt32().Should().Be(3);
        h.GetProperty("processes").GetInt32().Should().Be(4);
        h.GetProperty("baseline").GetProperty("workingSet").GetInt64().Should().Be(41);
        h.GetProperty("baseline").GetProperty("privateBytes").GetInt64().Should().Be(42);
        var d = root.GetProperty("resources").GetProperty("dirs")[0];
        d.GetProperty("name").GetString().Should().Be("server/Saved");
        d.GetProperty("last").GetInt64().Should().Be(51);
        d.GetProperty("max").GetInt64().Should().Be(52);
        var w = root.GetProperty("worldBytes")[0];
        w.GetProperty("tick").GetInt32().Should().Be(1800);
        w.GetProperty("cause").GetString().Should().Be("manual");
        w.GetProperty("issuer").GetString().Should().Be("HarnessA");
        w.GetProperty("uploadMs").GetInt64().Should().Be(61);
        w.GetProperty("bytes").GetInt64().Should().Be(62);
        w.GetProperty("writeMs").GetInt64().Should().Be(63);
        w.GetProperty("result").GetString().Should().Be("ok");
    }

    [Test]
    public void VerdictJson_FollowsTheSpecSchema()
    {
        var run = RestartRun();
        var v = Decide(run);

        var root = JsonDocument.Parse(VerdictJson.Write(v, run, Info())).RootElement;

        root.GetProperty("schema").GetInt32().Should().Be(2);
        root.GetProperty("result").GetString().Should().Be("pass");
        root.GetProperty("build").GetProperty("protocol").GetInt32().Should().Be(MpVersion.Protocol);
        root.GetProperty("profile").GetProperty("a").GetString().Should().Be("batch");
        root.GetProperty("ticks").GetProperty("end").GetInt32().Should().Be(18000);
        var oracle = root.GetProperty("oracle");
        oracle.GetProperty("epochs").GetInt32().Should().Be(2);
        oracle.GetProperty("referenceChanges").GetInt32().Should().Be(2);
        var b = oracle.GetProperty("players").EnumerateArray()
            .Single(p => p.GetProperty("name").GetString() == "HarnessB");
        b.GetProperty("expected").GetInt32().Should().Be(595);
        b.GetProperty("compared").GetInt32().Should().Be(593);
        b.GetProperty("segments").EnumerateArray().Select(s => s.GetProperty("epoch").GetInt32())
            .Should().Equal(1, 2);
        root.GetProperty("digest").ValueKind.Should().Be(JsonValueKind.Null);
        root.GetProperty("checkpoints").ValueKind.Should().Be(JsonValueKind.Null);
        root.GetProperty("errors").GetProperty("oneSided").GetArrayLength().Should().Be(0);
    }

    [Test]
    public void VerdictJson_ProfileCarriesDebugAndDevMode()
    {
        var run = RestartRun();
        var info = new RunInfo("hosted", "abc1234", "def5678", "1.6.4871 rev590", LaunchMode.Batch, LaunchMode.Batch, 420,
            [], DebugMode: true, DevModeA: true);

        var profile = JsonDocument.Parse(VerdictJson.Write(Decide(run), run, info)).RootElement.GetProperty("profile");

        profile.GetProperty("debugMode").GetBoolean().Should().BeTrue();
        profile.GetProperty("devMode").GetProperty("a").GetBoolean().Should().BeTrue();
        profile.GetProperty("devMode").GetProperty("b").GetBoolean().Should().BeFalse();
    }

    private static readonly DigestDiff Level1Diff = new(3600, 1, "m0.things", "5:a:b", "5:c:d", "pair");

    [Test]
    public void Desync_WhenDigestsDiffer()
    {
        var v = Decide(CleanPairRun() with { Digest = Digest(firstDiff: Level1Diff) });

        v.Result.Should().Be("desync");
        v.Reason.Should().Be("digest");
        v.ExitCode.Should().Be(1);
        v.Findings.Should().Contain(f => f.StartsWith("digest: tick 3600 level 1 m0.things:", StringComparison.Ordinal));
    }

    [Test]
    public void Desync_TokensKeepTheirOrder()
    {
        var run = WithPoll(Block(17970, 1, [Seg(60, 17970, 598, 596, "open")], diverged: true, at: 3000));
        run = run with
        {
            Instances = run.Instances.Select(i => i.Role == "a"
                ? Instance("a", i.Mode, CleanEvents(@"desynced tick=3030 zip=<data>\MpDesyncs\Desync-00.zip")) : i)
                .ToList(),
            Digest = Digest(firstDiff: Level1Diff)
        };

        Decide(run).Reason.Should().Be("monitor,client,digest");
    }

    [Test]
    public void Inconclusive_WhenBothDigestsWereOnAndNoTickWasCompared()
    {
        var v = Decide(CleanPairRun() with { Digest = Digest(level0Ticks: 0) });

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("digest-missing");
    }

    [Test]
    public void DigestMissing_StandsBetweenCoverageAndTheRigEnd()
    {
        // No poll gives a coverage message; a paused end adds its token after digest-missing (G56).
        var run = CleanPairRun() with
        {
            Polls = [], End = RigEnd.Paused, Digest = Digest(level0Ticks: 0)
        };

        Decide(run).Reason.Should().Be("coverage,digest-missing,paused");
    }

    [Test]
    public void Pass_WithADigestOnOneSideOnly()
    {
        Decide(CleanPairRun() with { Digest = Digest(level0Ticks: 0, onB: false) }).Result.Should().Be("pass");
        Decide(CleanPairRun() with { Digest = Digest(level0Ticks: 0, onA: false) }).Result.Should().Be("pass");
    }

    [Test]
    public void Pass_WithEqualDigests()
    {
        Decide(CleanPairRun() with { Digest = Digest() }).Result.Should().Be("pass");
    }

    [Test]
    public void VerdictJson_WritesTheDigestBlock()
    {
        // Every number differs from every other, so a key written from the wrong field fails.
        var summary = new DigestSummary(17950, 29, 18001, 17999, 3, 5, 7, Level1Diff, 11);
        var run = CleanPairRun() with { Digest = new DigestFacts(true, true, 600, 300, summary) };
        var v = Decide(run);

        var d = JsonDocument.Parse(VerdictJson.Write(v, run, Info())).RootElement.GetProperty("digest");

        d.GetProperty("a").GetProperty("on").GetBoolean().Should().BeTrue();
        d.GetProperty("a").GetProperty("lines").GetInt32().Should().Be(18001);
        d.GetProperty("b").GetProperty("on").GetBoolean().Should().BeTrue();
        d.GetProperty("b").GetProperty("lines").GetInt32().Should().Be(17999);
        d.GetProperty("sample").GetProperty("a").GetInt32().Should().Be(600);
        d.GetProperty("sample").GetProperty("b").GetInt32().Should().Be(300);
        d.GetProperty("comparedTicks").GetInt32().Should().Be(17950);
        d.GetProperty("sampledTicks").GetInt32().Should().Be(29);
        d.GetProperty("badLines").GetInt32().Should().Be(3);
        d.GetProperty("repeatsUnchecked").GetInt32().Should().Be(11);
        var diff = d.GetProperty("firstDiff");
        diff.GetProperty("tick").GetInt32().Should().Be(3600);
        diff.GetProperty("level").GetInt32().Should().Be(1);
        diff.GetProperty("field").GetString().Should().Be("m0.things");
        diff.GetProperty("a").GetString().Should().Be("5:a:b");
        diff.GetProperty("b").GetString().Should().Be("5:c:d");
        diff.GetProperty("kind").GetString().Should().Be("pair");
    }

    [Test]
    public void VerdictJson_ShowsNoSampleForARoleWithoutADigest()
    {
        var run = CleanPairRun() with { Digest = Digest(onB: false, sampleB: 0) };

        var d = JsonDocument.Parse(VerdictJson.Write(Decide(run), run, Info())).RootElement.GetProperty("digest");

        d.GetProperty("b").GetProperty("on").GetBoolean().Should().BeFalse();
        d.GetProperty("sample").GetProperty("a").GetInt32().Should().Be(600);
        d.GetProperty("sample").GetProperty("b").ValueKind.Should().Be(JsonValueKind.Null);
    }

    private static CheckpointFacts Checkpoints(bool trusted, params CheckpointItem[] items) => new(trusted, items);

    private static CheckpointItem Differing(int tick, params string[] paths) => new(tick, false, null, paths);

    [Test]
    public void Desync_WhenATrustedCheckpointDiffers()
    {
        var run = CleanPairRun() with { Checkpoints = Checkpoints(true, Differing(6000, "world/factionManager")) };

        var v = Decide(run);

        v.Result.Should().Be("desync");
        v.Reason.Should().Be("checkpoint");
        v.ExitCode.Should().Be(1);
        v.Findings.Should().Contain("checkpoint 6000: world/factionManager");
    }

    [Test]
    public void Inconclusive_WhenAnUntrustedCheckpointDiffers()
    {
        var run = CleanPairRun() with { Checkpoints = Checkpoints(false, Differing(6000, "world/factionManager")) };

        var v = Decide(run);

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("checkpoint-untrusted");
        v.ExitCode.Should().Be(2);
        v.Findings.Should().Contain("checkpoint 6000: world/factionManager");
    }

    [Test]
    public void Inconclusive_WhenACheckpointIsMissingOnOneSide()
    {
        var run = CleanPairRun() with { Checkpoints = Checkpoints(true, new CheckpointItem(6000, false, "b", [])) };

        var v = Decide(run);

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("checkpoint-missing");
        v.Findings.Should().Contain("checkpoint 6000: missing on b");
    }

    [Test]
    public void Checkpoints_EqualItemsPass_AndTokensKeepTheirOrder()
    {
        Decide(CleanPairRun() with { Checkpoints = Checkpoints(true, new CheckpointItem(6000, true, null, [])) })
            .Result.Should().Be("pass");

        var both = CleanPairRun() with
        {
            Digest = Digest(firstDiff: Level1Diff),
            Checkpoints = Checkpoints(true, Differing(6000, "game/info"))
        };
        Decide(both).Reason.Should().Be("digest,checkpoint");

        var inconclusive = CleanPairRun() with
        {
            Digest = Digest(level0Ticks: 0),
            Checkpoints = Checkpoints(false, Differing(6000, "game/info"), new CheckpointItem(12000, false, "a", []))
        };
        Decide(inconclusive).Reason.Should().Be("digest-missing,checkpoint-untrusted,checkpoint-missing");
    }

    [Test]
    public void VerdictJson_WritesTheCheckpointsBlock()
    {
        var run = CleanPairRun() with
        {
            Checkpoints = Checkpoints(true, Differing(6000, "world/factionManager", "session"),
                new CheckpointItem(12000, true, null, []), new CheckpointItem(18000, false, "b", []))
        };

        var c = JsonDocument.Parse(VerdictJson.Write(Decide(run), run, Info())).RootElement.GetProperty("checkpoints");

        c.GetProperty("trusted").GetBoolean().Should().BeTrue();
        var items = c.GetProperty("items").EnumerateArray().ToList();
        items.Should().HaveCount(3);
        items[0].GetProperty("tick").GetInt32().Should().Be(6000);
        items[0].GetProperty("equal").GetBoolean().Should().BeFalse();
        items[0].GetProperty("missing").ValueKind.Should().Be(JsonValueKind.Null);
        items[0].GetProperty("differs").EnumerateArray().Select(p => p.GetString())
            .Should().Equal("world/factionManager", "session");
        items[1].GetProperty("equal").GetBoolean().Should().BeTrue();
        items[2].GetProperty("missing").GetString().Should().Be("b");
        items[2].GetProperty("differs").GetArrayLength().Should().Be(0);
    }

    [Test]
    public void VerdictJson_DigestIsNullWithoutDigests()
    {
        var run = CleanPairRun();
        JsonDocument.Parse(VerdictJson.Write(Decide(run), run, Info())).RootElement.GetProperty("digest").ValueKind
            .Should().Be(JsonValueKind.Null);
        var off = CleanPairRun() with { Digest = Digest(onA: false, onB: false) };
        JsonDocument.Parse(VerdictJson.Write(Decide(off), off, Info())).RootElement.GetProperty("digest").ValueKind
            .Should().Be(JsonValueKind.Null);
        var equal = CleanPairRun() with { Digest = Digest() };
        JsonDocument.Parse(VerdictJson.Write(Decide(equal), equal, Info())).RootElement.GetProperty("digest")
            .GetProperty("firstDiff").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Test]
    public void Evidence_CopiesTheDigestLogs()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mp-evidence-" + Guid.NewGuid().ToString("N"));
        try
        {
            var harness = RunLayout.HarnessDir(dir, "a");
            Directory.CreateDirectory(harness);
            File.WriteAllText(Path.Combine(harness, "digest.log"), "t=1 w=1:2\n");

            var copied = Evidence.Collect(dir);

            copied.Should().Contain("a/digest.log");
            File.ReadAllText(Path.Combine(dir, "evidence", "a", "digest.log")).Should().Be("t=1 w=1:2\n");
            copied.Should().NotContain("b/digest.log");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private const string VerseTextLine =
        "Root level exception in Update(): System.TypeInitializationException: The type initializer for 'Verse.Text' threw an exception. ---> System.ArgumentException: You can only call GUI functions from inside OnGUI.";

    private const string VerseTextKey = "00000000000000d4";

    private static KnownErrors WithVerseText(bool oneSided) => KnownErrors.Parse(
        @"batch | atlas | ^Could not execute post-long-event action\. Exception: System\.NullReferenceException" + "\n" +
        (oneSided ? "batch, one-sided" : "batch") + @" | text | ^Root level exception in Update\(\)");

    /// A windowed instance has no atlas error, so its events are built without CleanEvents.
    private static string[] VerseTextEvents(bool present, LaunchMode mode)
    {
        string[] extra = present ? [$"error key={VerseTextKey} text={VerseTextLine}"] : [];
        return mode == LaunchMode.Batch
            ? CleanEvents(extra)
            : ["boot version=0.11.5 mode=windowed", "playing timer=0", .. extra, "mark name=end timer=18000"];
    }

    private static RunFacts VerseTextOn(string role, LaunchMode modeA = LaunchMode.Batch, LaunchMode modeB = LaunchMode.Batch) =>
        CleanPairRun() with
        {
            Instances =
            [
                Instance("a", modeA, VerseTextEvents(role == "a", modeA)),
                Instance("b", modeB, VerseTextEvents(role == "b", modeB))
            ]
        };

    [Test]
    public void OneSidedModifier_LetsTheEntryAppearOnOneInstance()
    {
        var v = Verdict.Decide(VerseTextOn("b"), WithVerseText(oneSided: true));

        v.Result.Should().Be("pass");
        v.Reason.Should().NotContain("error-unknown").And.NotContain("error-one-sided");
        v.Errors.OneSided.Should().BeEmpty();
        v.Errors.ByRole["b"].Known.Should().Be(2);
        v.Errors.ByRole["b"].Unknown.Should().Be(0);
        v.Errors.ByRole["a"].Known.Should().Be(1);
    }

    [Test]
    public void OneSidedModifier_AbsentStillGivesErrorOneSided()
    {
        var v = Verdict.Decide(VerseTextOn("b"), WithVerseText(oneSided: false));

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("error-one-sided");
        v.Errors.OneSided.Should().Equal("b: " + VerseTextLine);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OneSidedModifier_NeverExemptsASimulationText(bool oneSided)
    {
        var run = WithExtraErrors("b", "error key=00000000000000c3 text=" + SimText);
        var known = KnownErrors.Parse(
            @"batch | atlas | ^Could not execute post-long-event action\. Exception: System\.NullReferenceException" + "\n" +
            (oneSided ? "batch, one-sided" : "batch") + " | all | ^HarnessB");

        var v = Verdict.Decide(run, known);

        v.Reason.Should().Contain("sim-error-one-sided");
        v.Errors.OneSided.Should().Contain("b: " + SimText);
    }

    [Test]
    public void OneSidedModifier_MixedRun_BatchEntryOnTheBatchSideIsClean()
    {
        var v = Verdict.Decide(VerseTextOn("a", LaunchMode.Batch, LaunchMode.Windowed), WithVerseText(oneSided: true));

        v.Reason.Should().NotContain("error-one-sided").And.NotContain("error-unknown");
    }

    [Test]
    public void OneSidedModifier_MixedRun_BatchEntryOnTheWindowedSideIsUnknown()
    {
        var v = Verdict.Decide(VerseTextOn("b", LaunchMode.Batch, LaunchMode.Windowed), WithVerseText(oneSided: true));

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Contain("error-unknown");
        v.Errors.ByRole["b"].Unknown.Should().Be(1);
    }

    private static KnownErrors RepositoryList() =>
        KnownErrors.Load(Path.Combine(AppContext.BaseDirectory, KnownErrors.FileName));

    [Test]
    public void OneSidedModifier_TheShippedListAcceptsTheRealLineOnOneBatchInstance()
    {
        var v = Verdict.Decide(VerseTextOn("b"), RepositoryList());

        v.Reason.Should().NotContain("error-unknown").And.NotContain("error-one-sided");
        v.Errors.OneSided.Should().BeEmpty();
        v.Errors.ByRole["b"].Unknown.Should().Be(0);
    }

    [Test]
    public void OneSidedModifier_TwoWindowedInstances_TheBatchEntryDoesNotCoverThem()
    {
        var v = Verdict.Decide(VerseTextOn("b", LaunchMode.Windowed, LaunchMode.Windowed), RepositoryList());

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Contain("error-unknown").And.Contain("error-one-sided");
        v.Errors.OneSided.Should().Equal("b: " + VerseTextLine);
    }

    [Test]
    public void OneSidedModifier_TwoWindowedInstances_AnOverlappingWindowedEntryStaysOneSided()
    {
        var known = KnownErrors.Parse(
            @"windowed | w | ^Root level exception in Update\(\)" + "\n" +
            @"batch, one-sided | b | ^Root level exception in Update\(\)");

        var v = Verdict.Decide(VerseTextOn("b", LaunchMode.Windowed, LaunchMode.Windowed), known);

        v.Reason.Should().Be("error-one-sided");
        v.Errors.OneSided.Should().Equal("b: " + VerseTextLine);
    }

    // The check events of economy plan Task 10: the fail result.

    private const string FailedCheck =
        "check verb=expect-allowed ok=false text=thing 7 on map 0 for faction 17: expected not allowed, found allowed";

    private const string PassedCheck = "check verb=expect-allowed ok=true text=thing 7 on map 0: as expected";

    private static JsonElement ChecksOf(VerdictResult v, RunFacts run) =>
        JsonDocument.Parse(VerdictJson.Write(v, run, Info())).RootElement.GetProperty("checks");

    [Test]
    public void FailedCheck_GivesFail()
    {
        var run = WithExtraErrors("b", PassedCheck, FailedCheck);

        var v = Decide(run);

        v.Result.Should().Be("fail");
        v.Reason.Should().Be("check");
        v.ExitCode.Should().Be(5);
        v.Detail.Should().Be("b: thing 7 on map 0 for faction 17: expected not allowed, found allowed");
        v.Findings.Should().BeEmpty();
    }

    [Test]
    public void FailedCheck_TheFirstFailureNamesTheDetail_AInstanceOrderThenEventOrder()
    {
        var run = WithExtraErrors("b", "check verb=x ok=false text=second");
        var instances = run.Instances.Select(i => i.Role == "a"
            ? Instance("a", i.Mode, CleanEvents("check verb=x ok=false text=first on a")) : i).ToList();

        var v = Decide(run with { Instances = instances });

        v.Detail.Should().Be("a: first on a");
        ChecksOf(v, run with { Instances = instances }).GetProperty("a").GetProperty("failed").GetArrayLength()
            .Should().Be(1);
    }

    [Test]
    public void Desync_WinsOverFail()
    {
        var run = WithExtraErrors("b", FailedCheck) with { ServerLines = [Differs] };

        var v = Decide(run);

        v.Result.Should().Be("desync");
        v.ExitCode.Should().Be(1);
    }

    [Test]
    public void Error_WinsOverFail_AndCountsTheChecks()
    {
        var run = WithExtraErrors("b", FailedCheck) with
        {
            End = RigEnd.Hang, EndDetail = "b wrote nothing for 60 s"
        };

        var v = Decide(run);

        v.Result.Should().Be("error");
        v.Reason.Should().Be("hang");
        v.ExitCode.Should().Be(3);
        v.Detail.Should().Be("b wrote nothing for 60 s; 1 checks failed");
    }

    [Test]
    public void Paused_WinsOverFail()
    {
        var run = WithExtraErrors("b", FailedCheck) with { End = RigEnd.Paused, EndDetail = "every instance plays" };

        var v = Decide(run);

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("paused");
        v.ExitCode.Should().Be(2);
        v.Detail.Should().EndWith("; 1 checks failed");
        var checks = ChecksOf(v, run);
        checks.GetProperty("b").GetProperty("count").GetInt32().Should().Be(1);
        checks.GetProperty("b").GetProperty("failed").EnumerateArray().Select(e => e.GetString()).Should()
            .Equal("thing 7 on map 0 for faction 17: expected not allowed, found allowed");
    }

    [Test]
    public void Inconclusive_WhenTheOwnersGameStoppedTheRun_StillCountsTheFailedChecks()
    {
        var run = WithExtraErrors("a", FailedCheck) with
        {
            End = RigEnd.OwnersGame, EndDetail = "the owner's game runs: C:/x/RimWorldWin64.exe"
        };

        var v = Decide(run);

        v.Reason.Should().Be("owners-game");
        v.Detail.Should().Be("the owner's game runs: C:/x/RimWorldWin64.exe; 1 checks failed");
    }

    [Test]
    public void Inconclusive_WithoutAnEndDetail_StillCountsTheFailedChecks()
    {
        var run = WithExtraErrors("a", FailedCheck, FailedCheck) with
        {
            Polls = [], Epochs = 1
        };

        var v = Decide(run);

        v.Result.Should().Be("inconclusive");
        v.Detail.Should().EndWith("; 2 checks failed");
    }

    [Test]
    public void PassedChecks_StillPass()
    {
        var run = WithExtraErrors("b", PassedCheck, PassedCheck);

        var v = Decide(run);

        v.Result.Should().Be("pass");
        v.ExitCode.Should().Be(0);
        v.Detail.Should().BeNull();
        var checks = ChecksOf(v, run);
        checks.GetProperty("b").GetProperty("count").GetInt32().Should().Be(2);
        checks.GetProperty("b").GetProperty("failed").GetArrayLength().Should().Be(0);
        checks.GetProperty("a").GetProperty("count").GetInt32().Should().Be(0);
    }

    [Test]
    public void ACheckWithoutAnOkField_IsAFailure()
    {
        // A malformed check line must not read as a pass.
        var run = WithExtraErrors("b", "check verb=expect-allowed text=no ok field");

        var v = Decide(run);

        v.Result.Should().Be("fail");
        v.Detail.Should().Be("b: no ok field");
    }

    [Test]
    public void ACheckWithOkTrue_IsNotAFailure_WhateverItsText()
    {
        var run = WithExtraErrors("b", "check verb=x ok=true text=ok=false in the text");

        Decide(run).Result.Should().Be("pass");
    }

    [Test]
    public void Profile_ShowsTheDebugMode()
    {
        var run = CleanPairRun();
        var on = new RunInfo("pods-usable", "abc1234", "def5678", "1.6.4871 rev590", LaunchMode.Batch, LaunchMode.Batch,
            420, [], DebugMode: true);

        JsonDocument.Parse(VerdictJson.Write(Decide(run), run, on)).RootElement.GetProperty("profile")
            .GetProperty("debugMode").GetBoolean().Should().BeTrue();
        JsonDocument.Parse(VerdictJson.Write(Decide(run), run, Info())).RootElement.GetProperty("profile")
            .GetProperty("debugMode").GetBoolean().Should().BeFalse();
    }

    private static FeelReport FeelWith(params string[] findings) =>
        new([], [], [], [], [], [], [], [], null, findings);

    [Test]
    public void HoldViolation_IsFailHold()
    {
        var run = CleanPairRun() with
        {
            Hold = new HoldResult(["H2r: map 1 rose from 70 to 71 across the join point at 7200"], [], [], [])
        };

        var v = Decide(run);

        v.Result.Should().Be("fail");
        v.Reason.Should().Be("hold");
        v.ExitCode.Should().Be(5);
        v.Detail.Should().StartWith("H2r: map 1");
    }

    [Test]
    public void HoldViolations_NameTheFirstAndCountTheRest()
    {
        var run = CleanPairRun() with { Hold = new HoldResult(["H1: first", "H2: second", "H2: third"], [], [], []) };

        Decide(run).Detail.Should().Be("H1: first (and 2 more)");
    }

    [Test]
    public void FailedCheck_ComesBeforeAHoldViolation()
    {
        var run = WithExtraErrors("b", FailedCheck) with { Hold = new HoldResult(["H1: first"], [], [], []) };

        Decide(run).Reason.Should().Be("check");
    }

    [Test]
    public void HoldViolation_YieldsToInconclusiveAndFindings()
    {
        var hold = new HoldResult(["H1: map 1 had no pause between 6000 and 8000"], [], [], []);

        Decide(CleanPairRun() with { Hold = hold, End = RigEnd.Paused }).Result.Should().Be("inconclusive");
        Decide(CleanPairRun() with { Hold = hold, ServerLines = [Differs] }).Result.Should().Be("desync");
    }

    [Test]
    public void HoldMissing_IsInconclusive()
    {
        var run = CleanPairRun() with
        {
            Hold = new HoldResult([], [], [], ["H4 missing: held hash of a for map 1 has no hash file for 7200"])
        };

        var v = Decide(run);

        v.Result.Should().Be("inconclusive");
        v.Reason.Should().Be("hold-missing");
    }

    [Test]
    public void FeelMiss_KeepsTheResult()
    {
        const string miss = "feel: M3 stop 6.0 s at join point 12000 (threshold 5 s)";
        var run = CleanPairRun() with { Feel = FeelWith(miss) };

        var v = Decide(run);

        v.Result.Should().Be("pass");
        v.Findings.Should().Equal(miss);
    }

    [Test]
    public void HoldAndFeel_AreBlocksOfTheJson()
    {
        var run = CleanPairRun() with
        {
            Hold = new HoldResult(["H1: map 1 had no pause between 6000 and 8000"],
                [new HoldFigure("b", 1, 6000, 8000, 6100, 100)], ["H4 skipped: x"], []),
            Feel = FeelWith("feel: M3 stop 6.0 s at join point 12000 (threshold 5 s)") with
            {
                M1 = [new JoinStops("b", new DateTime(2026, 11, 17, 3, 0, 0, DateTimeKind.Utc), 2, 7, 4, true)],
                M5 = [new JoinTime("b", new DateTime(2026, 11, 17, 3, 0, 0, DateTimeKind.Utc), 9, 20, 1)]
            }
        };
        var root = JsonDocument.Parse(VerdictJson.Write(Decide(run), run, Info())).RootElement;

        root.GetProperty("hold").GetProperty("violations")[0].GetString().Should().StartWith("H1:");
        root.GetProperty("hold").GetProperty("figures")[0].GetProperty("leak").GetInt32().Should().Be(100);
        root.GetProperty("hold").GetProperty("skipped").GetArrayLength().Should().Be(1);
        root.GetProperty("feel").GetProperty("findings").GetArrayLength().Should().Be(1);
        var m = root.GetProperty("feel");
        m.GetProperty("m1")[0].GetProperty("max").GetDouble().Should().Be(4);
        m.GetProperty("m1")[0].GetProperty("sum").GetDouble().Should().Be(7);
        m.GetProperty("m5")[0].GetProperty("limit").GetDouble().Should().Be(20);
        m.GetProperty("m5")[0].GetProperty("seconds").GetDouble().Should().Be(9);
        root.GetProperty("hold").GetProperty("figures")[0].GetProperty("role").GetString().Should().Be("b");
        var bare = CleanPairRun();
        var plain = JsonDocument.Parse(VerdictJson.Write(Decide(bare), bare, Info())).RootElement;
        plain.GetProperty("hold").ValueKind.Should().Be(JsonValueKind.Null);
        plain.GetProperty("feel").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Test]
    public void LinkViolation_IsFailLink_OneFindingPerViolation()
    {
        var link = new LinkResult([new LinkViolation("LK-eq", "linked", "e: a=1 b=2"),
            new LinkViolation("LK-expect", "steady", "a: expected 1 edges, read 0")], ["pre"]);
        var v = Decide(CleanPairRun() with { Link = link });

        v.Result.Should().Be("fail");
        v.Reason.Should().Be("link");
        v.ExitCode.Should().Be(5);
        v.Detail.Should().Be("LK-eq linked: e: a=1 b=2 (and 1 more)");
        v.Findings.Should().Contain("link: LK-eq linked: e: a=1 b=2");
        v.Findings.Should().Contain("link: LK-expect steady: a: expected 1 edges, read 0");
        v.Findings.Should().Contain(x => x.Contains("pre") && x.Contains("mixed"));
    }

    [Test]
    public void LinkViolation_OneViolationIsEnoughToFail()
    {
        var link = new LinkResult([new LinkViolation("LK-eq", "linked", "e: a=1 b=2")], []);
        var v = Decide(CleanPairRun() with { Link = link });
        v.Result.Should().Be("fail");
        v.Reason.Should().Be("link");
        v.Detail.Should().Be("LK-eq linked: e: a=1 b=2");
    }

    [Test]
    public void LinkViolation_YieldsToInconclusiveAndDesync()
    {
        var link = new LinkResult([new LinkViolation("LK-eq", "linked", "e: a=1 b=2")], []);

        Decide(CleanPairRun() with { Link = link, End = RigEnd.Paused }).Result.Should().Be("inconclusive");
        Decide(CleanPairRun() with { Link = link, ServerLines = [Differs] }).Result.Should().Be("desync");
        Decide(CleanPairRun() with { Link = new LinkResult([], ["pre"]) }).Result.Should().Be("pass");
    }

    [Test]
    public void LinkJson_HoldsTheViolations_AndIsNullWithoutALink()
    {
        var run = CleanPairRun() with
        {
            Link = new LinkResult([new LinkViolation("LK-eq", "linked", "e: a=1 b=2")], ["pre"])
        };
        var root = JsonDocument.Parse(VerdictJson.Write(Decide(run), run, Info())).RootElement;
        var link = root.GetProperty("link");
        link.GetProperty("violations")[0].GetProperty("check").GetString().Should().Be("LK-eq");
        link.GetProperty("violations")[0].GetProperty("detail").GetString().Should().Be("e: a=1 b=2");
        link.GetProperty("mixed")[0].GetString().Should().Be("pre");

        var bare = CleanPairRun();
        JsonDocument.Parse(VerdictJson.Write(Decide(bare), bare, Info())).RootElement.GetProperty("link").ValueKind
            .Should().Be(JsonValueKind.Null);
    }
}

using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// solo-cycles (solo sessions plan, section 3.3 and Task 11): the alternating sessions of two colonies.
[TestFixture]
public class SoloScenariosTest
{
    private const string RunDir = "/runs/r";

    private static readonly SeedInfo TwoColony = new("two-colony", true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(18, 1)]);

    private static ScenarioPlan Build(SoloOptions? solo = null, SeedInfo? seed = null) =>
        Scenarios.Build(new ScenarioOptions("solo-cycles", seed ?? TwoColony, RunDir, Solo: solo));

    private static string[] Lines(Plan plan) =>
        plan.Steps.Select(s => $"when {s.Condition} do {s.Verb}{(s.Args.Count > 0 ? " " + string.Join(" ", s.Args) : "")}")
            .ToArray();

    private static RestartInstanceAfterQuit[] Restarts(ScenarioPlan p, string role) =>
        p.Actions.OfType<RestartInstanceAfterQuit>().Where(r => r.Role == role).ToArray();

    private static readonly SoloOptions SoakOptions = new(Cycles: 28, Stretch: 18000, RestartEvery: 4, KillEvery: 8,
        IdleGaps: [new IdleGap(60, 14)]);

    [Test]
    public void Defaults()
    {
        var p = Build();

        new SoloOptions().Ticks.Should().Be(32400);
        p.EndTick.Should().Be(32400);
        p.Name.Should().Be("solo-cycles");

        // The plan of each process in order: A's stretch 1, B's opening, then the returns.
        var a = Restarts(p, "a");
        var b = Restarts(p, "b");
        a.Should().HaveCount(2, "A returns for stretch 3 and for the final segment");
        b.Should().HaveCount(3, "B returns for stretches 2 and 4 and for the final segment");

        // Stretch ends 7,200 to 25,200, roles A, B, A, B, speeds 3, 1, 2, 3.
        Lines(p.PlanA).Should().Contain("when timer >= 7200 do quit-save").And.Contain("when menu do quit");
        Lines(p.PlanA).Should().Contain("when playing do speed 3 0");
        Lines(b[0].Plan).Should().Contain("when timer >= 13200 do quit").And.NotContain(l => l.Contains("quit-save"));
        Lines(b[0].Plan).Should().Contain("when timer += 600 do speed 1 1");
        Lines(a[0].Plan).Should().Contain("when timer >= 19200 do quit-save").And.Contain("when menu do quit");
        Lines(a[0].Plan).Should().Contain("when timer += 600 do speed 2 0");
        Lines(b[1].Plan).Should().Contain("when timer >= 25200 do quit").And.NotContain(l => l.Contains("quit-save"));
        Lines(b[1].Plan).Should().Contain("when timer += 600 do speed 3 1");

        // Odd stretches end with quit-save and `when menu do quit`, even ones with quit.
        Lines(p.PlanA).TakeLast(2).Should().Equal("when timer >= 7200 do quit-save", "when menu do quit");
        Lines(a[0].Plan).TakeLast(2).Should().Equal("when timer >= 19200 do quit-save", "when menu do quit");
        Lines(b[0].Plan).Last().Should().Be("when timer >= 13200 do quit");
        Lines(b[1].Plan).Last().Should().Be("when timer >= 25200 do quit");

        // One rejoin in stretch 3.
        p.Actions.OfType<RestartInstanceAfterQuit>().SelectMany(r => Lines(r.Plan)).Concat(Lines(p.PlanA))
            .Concat(Lines(p.PlanB)).Count(l => l.Contains("do rejoin")).Should().Be(1);
        Lines(a[0].Plan).Should().Contain(l => l.Contains("do rejoin"));

        // A server restart after stretches 2 and 4.
        p.Actions.OfType<RestartServerInGap>().Should().Equal(new RestartServerInGap(2), new RestartServerInGap(4));

        // Both roles checkpoint at N - 1,800 and N - 600 in the final segment.
        p.CheckpointTicks.Should().Equal(30600, 31800);
        Lines(a[1].Plan).Should().Contain("when tick == 30600 do savehash").And.Contain("when tick == 31800 do savehash");
        Lines(b[2].Plan).Should().Contain("when tick == 30600 do savehash").And.Contain("when tick == 31800 do savehash");
        Lines(a[1].Plan).TakeLast(2).Should().Equal("when timer >= 32400 do mark end", "when event end do quit");
        Lines(b[2].Plan).TakeLast(2).Should().Equal("when timer >= 32400 do mark end", "when event end do quit");

        Scenarios.PlannedMinutes("solo-cycles", 32400).Should().Be(22);
        Scenarios.PlannedMinutes("solo-cycles", 32400, new SoloOptions()).Should().Be(22);
    }

    [Test]
    public void Opening_BLeavesAfterItsOwnPlayingAndAStartsStretch1()
    {
        var p = Build();

        Lines(p.PlanA).Should().Equal(
            "when playing do join-faction 16", "when playing do speed 3", "when playing do speed 3 0",
            "when playing do resume-paused 0 3", "when timer += 900 do yard-build 0 Wall Steel nowait",
            "when timer += 900 do world-view on", "when timer += 300 do world-view off",
            "when timer >= 7200 do quit-save", "when menu do quit");
        Lines(p.PlanB).Should().Equal(
            "when playing do join-faction 18", "when playing do speed 3", "when playing do speed 3 1",
            "when playing do resume-paused 1 3", "when timer += 1200 do quit-save", "when menu do quit");
    }

    [Test]
    public void ReturnStretch_FollowsTheOffsetsFromPlaying()
    {
        var p = Build();

        Lines(Restarts(p, "b")[0].Plan).Should().Equal(
            "when playing do join-faction 18", "when timer += 600 do speed 1 1", "when playing do speed 1",
            "when playing do resume-paused 1 1", "when timer += 300 do yard-build 1 Wall Steel nowait",
            "when timer += 900 do world-view on", "when timer += 300 do world-view off",
            "when timer >= 13200 do quit");
    }

    [Test]
    public void Stretch3_HoldsTheRejoinAndTheSpeedAgain()
    {
        var p = Build();

        Lines(Restarts(p, "a")[0].Plan).Should().Equal(
            "when playing do join-faction 16", "when timer += 600 do speed 2 0", "when playing do speed 2",
            "when playing do resume-paused 0 2", "when timer += 300 do yard-build 0 Wall Steel nowait",
            "when timer += 900 do world-view on", "when timer += 300 do world-view off",
            "when timer += 900 do rejoin", "when timer += 600 do speed 2 0", "when playing do resume-paused 0 2",
            "when timer >= 19200 do quit-save", "when menu do quit");
    }

    [Test]
    public void Restarts_FollowTheHandOffs()
    {
        var p = Build();

        var a = Restarts(p, "a");
        var b = Restarts(p, "b");
        // B returns after A's exit, A after B's exit, each 30 s later.
        b[0].Should().Match<RestartInstanceAfterQuit>(r => r.AfterExitOf == "a" && r.DelaySeconds == 30
                                                           && r.AfterPlayingOf == null);
        a[0].Should().Match<RestartInstanceAfterQuit>(r => r.AfterExitOf == "b" && r.DelaySeconds == 30
                                                           && r.AfterPlayingOf == null);
        b[1].Should().Match<RestartInstanceAfterQuit>(r => r.AfterExitOf == "a" && r.DelaySeconds == 30);
        // The final segment: A returns after B's exit, B after A plays, with no delay.
        a[1].Should().Match<RestartInstanceAfterQuit>(r => r.AfterExitOf == "b" && r.DelaySeconds == 30);
        b[2].Should().Match<RestartInstanceAfterQuit>(r => r.AfterPlayingOf == "a" && r.DelaySeconds == 0
                                                           && r.AfterExitOf == null);
        Lines(a[1].Plan).Should().Equal(
            "when playing do join-faction 16", "when timer += 600 do speed 3 0", "when playing do speed 3",
            "when playing do resume-paused 0 3", "when tick == 30600 do savehash", "when tick == 31800 do savehash",
            "when timer >= 32400 do mark end", "when event end do quit");
    }

    [Test]
    public void Soak()
    {
        var p = Build(SoakOptions);

        new SoloOptions(Cycles: 28, Stretch: 18000).Ticks.Should().Be(1_016_400);
        p.EndTick.Should().Be(1_016_400);
        var gaps = p.Actions.OfType<RestartServerInGap>().ToList();
        gaps.Should().HaveCount(14);
        gaps.Count(g => g.Kill).Should().Be(7);
        gaps.Select(g => g.Gap).Should().Equal(Enumerable.Range(1, 14).Select(i => i * 4));
        gaps.Where(g => g.Kill).Select(g => g.Gap).Should().Equal(8, 16, 24, 32, 40, 48, 56);

        // 56 stretches: A and B each return 28 times (A's first stretch is the start) plus the final segment.
        Restarts(p, "a").Should().HaveCount(28);
        Restarts(p, "b").Should().HaveCount(29);

        // One gap lasts an hour: the return after gap 14 is stretch 15, which is A's.
        var hour = p.Actions.OfType<RestartInstanceAfterQuit>().Where(r => r.DelaySeconds == 3600).ToList();
        hour.Should().ContainSingle().Which.Role.Should().Be("a");
        Restarts(p, "a")[6].DelaySeconds.Should().Be(3600, "stretch 15 is A's seventh return");
        Scenarios.PlannedMinutes("solo-cycles", 1_016_400, SoakOptions).Should().Be(500);
    }

    [Test]
    public void PlannedMinutes_AtTheStretchOf9000_Is26()
    {
        var solo = new SoloOptions(Stretch: 9000);

        solo.Ticks.Should().Be(44400);
        Scenarios.PlannedMinutes("solo-cycles", 44400, solo).Should().Be(26);
    }

    [Test]
    public void EveryPlan_ParsesBack()
    {
        foreach (var solo in new[]
                 {
                     new SoloOptions(), SoakOptions, new SoloOptions(Factions: "Owned", Hold: false, Autosave: "off"),
                     new SoloOptions(Cycles: 1, Stretch: 4200, RestartEvery: 0), new SoloOptions(Cycles: 3, KillEvery: 3)
                 })
        {
            var p = Build(solo);
            foreach (var plan in new[] { p.PlanA, p.PlanB }.Concat(p.Actions.OfType<RestartInstanceAfterQuit>()
                         .Select(r => r.Plan)))
            {
                var text = PlanText.Format(plan);
                PlanText.Format(PlanParser.Parse(text)).Should().Be(text);
            }
        }
    }

    [Test]
    public void SoloSettings_AndOwnMaps()
    {
        var p = Build(new SoloOptions(Factions: "Owned", Hold: false));

        p.Settings.ExtraToml.Should().Be(Scenarios.SoloToml("Owned", false));
        p.ClientSaveOnQuit.Should().Be("WhenLast");
        p.Actions[0].Should().Be(new ConsoleAt(0, "faction add HarnessA 16"));
        p.OwnMaps!["a"].Should().Equal(0);
        p.OwnMaps["b"].Should().Equal(1);
        p.HeldHashes.Should().BeNull();
    }

    [Test]
    public void StartShift_MovesEveryMark()
    {
        var p = Build(seed: TwoColony with { StartTimer = 9119 });

        Lines(p.PlanA).Should().Contain("when timer >= 16319 do quit-save");
        Lines(Restarts(p, "b")[0].Plan).Should().Contain("when timer >= 22319 do quit");
        p.CheckpointTicks.Should().Equal(39719, 40919);
        Lines(Restarts(p, "a")[1].Plan).Should().Contain("when tick == 39719 do savehash");
        p.Actions[0].Should().Be(new ConsoleAt(9119, "faction add HarnessA 16"));
        p.EndTick.Should().Be(32400);
    }

    [Test]
    public void Trade_IsRefusedUntilTheEconomyRows()
    {
        var act = () => Build(new SoloOptions(Trade: true));

        act.Should().Throw<ArgumentException>().WithMessage("--trade needs the economy rows of the solo plan (Task 11b)*");
    }

    [TestCase("--idle-gap", "60@14", 60, 14)]
    [TestCase("--idle-gap", "5@1", 5, 1)]
    public void IdleGap_Parses(string option, string text, int minutes, int gap)
    {
        SoloOptions.ParseIdleGaps(text).Should().Equal(new IdleGap(minutes, gap));
        option.Should().StartWith("--");
    }

    [TestCase("")]
    [TestCase("60")]
    [TestCase("@3")]
    [TestCase("0@3")]
    [TestCase("60@0")]
    [TestCase("a@b")]
    public void IdleGap_RefusesABadText(string text)
    {
        SoloOptions.ParseIdleGaps(text).Should().BeNull();
    }

    [Test]
    public void Refusal_OfTheOptions()
    {
        new SoloOptions().Refusal().Should().BeNull();
        new SoloOptions(Cycles: 0).Refusal().Should().Be("--cycles needs a positive number");
        new SoloOptions(Stretch: 4199).Refusal().Should().Be("--stretch needs at least 4200");
        new SoloOptions(GapSeconds: 0).Refusal().Should().Be("--gap needs a positive number");
        new SoloOptions(RestartEvery: -1).Refusal().Should().Be("--restart-every needs 0 or a positive number");
        new SoloOptions(KillEvery: -1).Refusal().Should().Be("--kill-every needs 0 or a positive number");
        new SoloOptions(IdleGaps: [new IdleGap(60, 9)]).Refusal().Should()
            .Be("--idle-gap names gap 9, the run has gaps 1 to 4");
        new SoloOptions(Factions: "Fixed").Refusal().Should().Be("--factions needs Remember or Owned");
        new SoloOptions(Autosave: "week").Refusal().Should()
            .Be("--autosave needs day, off or a number of minutes");
        new SoloOptions(SpeedB: 4).Refusal().Should().Be("--speed-b needs 1, 2 or 3");
    }
}

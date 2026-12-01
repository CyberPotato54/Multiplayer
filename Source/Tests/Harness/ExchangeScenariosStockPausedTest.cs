using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The scenario stock-paused (economy item 6, design-econ.md section 8, row R1), split by colony. Beacon half: A makes
/// a stockpile over its beacon's goods and loses the beacon's power cell; B checks A's window. Readout half: B makes a
/// stockpile over its own meals and pauses its own map; A checks B's window while B's map runs, after the join point
/// and after the rejoin.
public partial class ExchangeScenariosTest
{
    [Test]
    public void StockPaused_IsAnEconomyScenarioThatNeedsDebugModeAndAnAsyncSeed()
    {
        ExchangeScenarios.Names.Should().Contain("stock-paused");
        ExchangeScenarios.NeedsDebugMode("stock-paused").Should().BeTrue();
        ExchangeScenarios.DefaultTicks("stock-paused").Should().Be(12000);
        ExchangeScenarios.MinTicks("stock-paused").Should().Be(10600);
        Scenarios.TicksRefusal("stock-paused", 10599).Should().NotBeNull();
        Scenarios.TicksRefusal("stock-paused", 10600).Should().BeNull();
        Scenarios.Refusal("stock-paused", TradeSync).Should().Be("stock-paused needs a seed with async time");
        Scenarios.Refusal("stock-paused", Trade).Should().BeNull();
    }

    [Test]
    public void StockPaused_ReadsTheFactsOfTheBeaconAndTheBeaconMustHavePower()
    {
        ExchangeScenarios.MissingFact("stock-paused", AllFacts()).Should().BeNull();
        ExchangeScenarios.MissingFact("stock-paused", null).Should().Be("aFaction");
        var without = new SeedFacts(AllFacts().Values.Where(p => p.Key != "aBeacon").ToDictionary(p => p.Key, p => p.Value));
        ExchangeScenarios.MissingFact("stock-paused", without).Should().Be("aBeacon");
        var dark = new SeedFacts(AllFacts().Values.ToDictionary(p => p.Key, p => p.Key == "beaconPowered" ? "false" : p.Value));
        var act = () => Build("stock-paused", facts: dark, debug: true);
        act.Should().Throw<ArgumentException>().WithMessage("*not powered*");
    }

    [Test]
    public void StockPaused_PlanA_MakesTheStockpileThenDarkensTheBeaconThenChecksBsMapWhileItRunsAndWhilePaused()
    {
        var a = Lines(Build("stock-paused", debug: true).PlanA);

        a.Should().Equal("when playing do speed 3", "when playing do speed 3 0", "when playing do speed 3 1",
            "when playing do resume-paused 0 3", "when playing do god-mode on", "when playing do stock-read 17 30",
            "when timer >= 3000 do stockpile 0 7002", "when timer >= 3600 do deconstruct 0 VanometricPowerCell",
            "when timer >= 4100 do wait-stock 17 1 0 9000", "when timer >= 5400 do wait-stock 17 1 0 9000",
            "when timer >= 9600 do wait-stock 17 1 0 9000",
            "when timer >= 12000 do mark end", "when event end do quit");
    }

    [Test]
    public void StockPaused_PlanA_HasNoWatcherForBsMapAndNeverPausesItsOwn()
    {
        var plan = Build("stock-paused", debug: true).PlanA;

        Resumes(plan).Should().Equal("when playing do resume-paused 0 3");
        Lines(plan).Should().NotContain(l => l.Contains("do speed 0"));
    }

    [Test]
    public void StockPaused_PlanB_MakesItsStockpilePausesItsOwnMapAndHoldsItAfterTheRejoin()
    {
        var p = Build("stock-paused", debug: true);

        Lines(p.PlanB).Should().Equal("when playing do join-faction 17", "when playing do stock-read 16 30",
            "when timer >= 3000 do stockpile 1 goods:MealSurvivalPack", "when timer >= 4100 do expect-stock 16 1 0",
            "when timer >= 4100 do expect-stock 16 1 1 1", "when timer >= 4200 do speed 0 1",
            "when timer >= 5400 do expect-stock 16 1 1 1", "when timer >= 9000 do rejoin", "when playing do speed 3",
            "when playing do speed 3 0", "when playing do speed 0 1", "when timer >= 9600 do expect-stock 16 1 1 1",
            "when timer >= 12000 do mark end", "when event end do quit");
        p.Actions.Should().Equal(new ConsoleAt(4500, "joinpoint"));
        p.Settings.DebugMode.Should().BeTrue();
        p.Settings.AsyncTime.Should().BeTrue();
        p.Settings.AutosaveUnit.Should().Be(AutosaveUnit.Minutes);
    }

    [Test]
    public void StockPaused_BsChecksOfAFallBeforeAndAfterTheJoinPointAndTheRejoin()
    {
        var checks = Lines(Build("stock-paused", debug: true).PlanB)
            .Where(l => l.Contains("expect-stock")).Select(l => int.Parse(l.Split(' ')[3])).ToArray();

        checks.Should().Equal(4100, 4100, 5400, 9600);
        checks[0].Should().BeInRange(3600 + 1, 4500);
    }

    [Test]
    public void StockPaused_AsChecksOfBFallWhileBsMapRunsAndAfterTheJoinPointAndTheRejoin()
    {
        var checks = Lines(Build("stock-paused", debug: true).PlanA)
            .Where(l => l.Contains("wait-stock")).Select(l => int.Parse(l.Split(' ')[3])).ToArray();

        checks.Should().Equal(4100, 5400, 9600);
        checks[0].Should().BeInRange(3000 + 1, 4200 - 1, "B's map runs and holds its zone: the goods form counts");
        checks[1].Should().BeGreaterThan(4500, "B's map is paused at 4,200 and the join point reloads it at 4,500");
        checks[2].Should().BeGreaterThan(9000, "B has rejoined");
    }

    [Test]
    public void StockPaused_TheReadoutChecksAskForNoBeaconGroupsAndTheBeaconChecksAskForTheDarkBeacon()
    {
        var p = Build("stock-paused", debug: true);

        Lines(p.PlanA).Where(l => l.Contains("wait-stock")).Should().OnlyContain(l => l.EndsWith(" 1 0 9000"));
        Lines(p.PlanA).Should().NotContain(l => l.Contains("expect-stock"));
        Lines(p.PlanB).Where(l => l.Contains("expect-stock")).Count(l => l.EndsWith(" 1 0")).Should().Be(1);
        Lines(p.PlanB).Where(l => l.Contains("expect-stock") && !l.EndsWith(" 1 0"))
            .Should().OnlyContain(l => l.EndsWith(" 1 1 1"));
    }

    [Test]
    public void StockPaused_BReadsTheFactsOfItsMap()
    {
        var without = new SeedFacts(AllFacts().Values.Where(p => p.Key != "bMap").ToDictionary(p => p.Key, p => p.Value));
        ExchangeScenarios.MissingFact("stock-paused", without).Should().Be("bMap");
    }

    // Rig round 1 (B7): on the slow rig B plays about 90 s after A, so A's read of B's readout at the absolute timer 4,100
    // came before B had made its stockpile and read 0 (NoBeacon). A waits for B's goods (up to 9,000 timers) instead of
    // judging at once, and a read that holds at once passes at once, as on the fast rig.
    [Test]
    public void StockPaused_AsReadsOfBWaitForBsStockpile()
    {
        var waits = Lines(Build("stock-paused", debug: true).PlanA).Where(l => l.Contains("wait-stock")).ToList();
        waits.Should().HaveCount(3).And.OnlyContain(l => l.Contains(" 17 1 0 "));
        ExchangeScenarios.PausedJoinSlack.Should().BeGreaterThan(5000);
    }
}


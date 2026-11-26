using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

// Item 4 part 2, row P2-2: B leaves first with an empty list; A opens a split of the seed's caravan, reads the list and
// leaves as the last player. Each role ends at the main menu with its end mark, so the run reaches its end: a role
// whose process exits before every role marked end is a crash in the rig.
public partial class ExchangeScenariosTest
{
    [Test]
    public void LeaveSplit_OpensTheSplit_ReadsTheList_AndLeavesLast()
    {
        var p = Build("leave-split");
        Lines(p.PlanA).TakeLast(5).Should().Equal("when timer >= 4800 do split-open 21", "when playing do leavecheck",
            "when playing do quit-save", "when menu do mark end", "when event end do quit");
        Lines(p.PlanB).Should().ContainInOrder("when playing do join-faction 17", "when timer += 600 do quit-save",
            "when menu do mark end", "when event end do quit");
        p.ClientSaveOnQuit.Should().Be("WhenLast");
        p.Actions.Should().BeEmpty();
    }

    [Test]
    public void LeaveSplit_NeedsTheCaravanFact()
    {
        ExchangeScenarios.MissingFact("leave-split", null).Should().Be("aFaction");
        var without = new SeedFacts(AllFacts().Values.Where(kv => kv.Key != "caravan").ToDictionary(kv => kv.Key, kv => kv.Value));
        ExchangeScenarios.MissingFact("leave-split", without).Should().Be("caravan");
        ExchangeScenarios.DefaultTicks("leave-split").Should().Be(6000);
        ExchangeScenarios.NeedsDebugMode("leave-split").Should().BeFalse();
    }

    // The step 0 spike (docs/harness.md, quit-window): B leaves first; A, the last player, marks its end and then asks
    // the game to quit with Application.Quit(), so the client's wantsToQuit gate decides. Its quit save then ends the
    // process after the rig has read every end mark.
    [Test]
    public void QuitWindowSpike_PutsQuitWindowIntoAsPlan_AfterItsEndMark()
    {
        var p = Build("quit-window-spike");
        Lines(p.PlanA).TakeLast(2).Should().Equal("when timer >= 4800 do mark end", "when playing do quit-window");
        Lines(p.PlanA).Should().NotContain(l => l.EndsWith("do quit"));
        Lines(p.PlanB).Should().ContainInOrder("when playing do join-faction 17", "when timer += 600 do quit-save",
            "when menu do mark end", "when event end do quit");
        p.ClientSaveOnQuit.Should().Be("WhenLast");
        ExchangeScenarios.DefaultTicks("quit-window-spike").Should().Be(4800);
        ExchangeScenarios.MissingFact("quit-window-spike", null).Should().Be("aFaction");
        ExchangeScenarios.NeedsDebugMode("quit-window-spike").Should().BeFalse();
    }

    [Test]
    public void QuitWindowSpike_Windowed_KeepsThePlan()
    {
        var p = Build("quit-window-spike", modeA: LaunchMode.Windowed);
        Lines(p.PlanA).TakeLast(2).Should().Equal("when timer >= 4800 do mark end", "when playing do quit-window");
    }
}

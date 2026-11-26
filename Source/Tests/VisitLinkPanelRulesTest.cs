using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class VisitLinkPanelRulesTest
{
    // Maps 1 (faction 10, Ben), 2 (faction 20, Ana), 3 (faction 30, Cy), 9 (a second map of Ben nobody linked).
    // The spectator is 99.
    private static readonly Dictionary<int, int> Parents = new() { [1] = 10, [2] = 20, [3] = 30, [9] = 10 };

    private static readonly Dictionary<int, string> Names = new()
        { [10] = "Ben", [20] = "Ana", [30] = "Cy", [99] = "Spec" };

    private static VisitLinkState AnaVisitsBen(int running = 0, bool suspended = false)
    {
        var state = new VisitLinkState();
        state.Edges[new VisitKey(1, 20)] = new VisitEdge
            { HomeMapIds = new[] { 2 }, RunningTicks = running, Suspended = suspended };
        return state;
    }

    private static StripInput Input(VisitLinkState state, int viewer, int viewedMap, bool known = true,
        Dictionary<VisitKey, int>? visitors = null) =>
        new(state, viewer, viewedMap, Parents.Where(p => p.Value == viewer).Select(p => p.Key).ToList(),
            m => Parents.TryGetValue(m, out var f) ? f : null, f => Names[f],
            visitors ?? new Dictionary<VisitKey, int> { [new VisitKey(1, 20)] = 3 }, 72000, 7200, known);

    [Test]
    public void NoEdge_NotVisible() =>
        VisitLinkPanelRules.Build(Input(new VisitLinkState(), 10, 1)).Visible.Should().BeFalse();

    [Test]
    public void Linked_Host_SeesEndAndKeep()
    {
        var model = VisitLinkPanelRules.Build(Input(AnaVisitsBen(), 10, 1));
        model.Visible.Should().BeTrue();
        var row = model.Edges.Should().ContainSingle().Subject;
        row.CanEnd.Should().BeTrue();
        row.CanKeep.Should().BeTrue();
        model.SuspendedLine.Should().BeNull();
        model.CardLine.Should().Be("Ana (3). About 20 min left.");
        model.Title.Should().Be("Linked with Ana's colony");
    }

    [Test]
    public void Linked_Visitor_SeesEndOnly()
    {
        var model = VisitLinkPanelRules.Build(Input(AnaVisitsBen(), 20, 2));
        var row = model.Edges.Should().ContainSingle().Subject;
        row.CanEnd.Should().BeTrue();
        row.CanKeep.Should().BeFalse();
        model.Title.Should().Be("Linked with Ben's colony");
    }

    [Test]
    public void Spectator_ViewingALinkedMap_SeesNoButtons()
    {
        var model = VisitLinkPanelRules.Build(Input(AnaVisitsBen(), 99, 1));
        model.Visible.Should().BeTrue();
        var row = model.Edges.Should().ContainSingle().Subject;
        row.CanEnd.Should().BeFalse();
        row.CanKeep.Should().BeFalse();
        model.Title.Should().Be("Linked with Ben's colony and 1 more");
    }

    [Test]
    public void Spectator_NotViewingALinkedMap_SeesNothing() =>
        VisitLinkPanelRules.Build(Input(AnaVisitsBen(), 99, 9)).Visible.Should().BeFalse();

    [Test]
    public void Chain_ListsEveryEdgeAndNamesTheOthers()
    {
        var state = AnaVisitsBen();
        state.Edges[new VisitKey(2, 30)] = new VisitEdge { HomeMapIds = new[] { 3 } };
        var model = VisitLinkPanelRules.Build(Input(state, 20, 2));
        model.Edges.Should().HaveCount(2);
        model.Edges.Should().OnlyContain(e => e.CanEnd);
        model.Title.Should().Be("Linked with Ben's colony and 1 more");
        model.Edges[0].Key.Should().Be(new VisitKey(1, 20));
    }

    [Test]
    public void Warn_IsSetWhenTwoMinutesAreLeft()
    {
        VisitLinkPanelRules.Build(Input(AnaVisitsBen(72000 - 7200), 10, 1)).Warn.Should().BeTrue();
        VisitLinkPanelRules.Build(Input(AnaVisitsBen(72000 - 7201), 10, 1)).Warn.Should().BeFalse();
    }

    [Test]
    public void VisitorsNotKnown_GivesACountOfMinusOne()
    {
        var unknown = VisitLinkPanelRules.Build(Input(AnaVisitsBen(), 10, 1, known: false));
        unknown.Edges.Should().OnlyContain(e => e.Visitors == -1);
        unknown.Detail.Should().Be("One speed and one pause. Visitors: Ana. About 20 min left.");
        var known = VisitLinkPanelRules.Build(Input(AnaVisitsBen(), 10, 1));
        known.Edges.Single().Visitors.Should().Be(3);
        known.Detail.Should().Be("One speed and one pause. Visitors: Ana (3). About 20 min left.");
    }

    [Test]
    public void Suspended_HostHeld_GivesTheVisitorsLine()
    {
        var state = AnaVisitsBen(suspended: true);
        state.HeldMaps.Add(1);
        var model = VisitLinkPanelRules.Build(Input(state, 20, 2));
        model.SuspendedLine.Should().Be(VisitLinkTexts.SuspendedLine(true, "Ben", "Ana"));
        model.Edges.Single().Suspended.Should().BeTrue();
    }

    [Test]
    public void Suspended_HomeHeld_GivesTheHostsLine()
    {
        var state = AnaVisitsBen(suspended: true);
        state.HeldMaps.Add(2);
        VisitLinkPanelRules.Build(Input(state, 10, 1)).SuspendedLine
            .Should().Be(VisitLinkTexts.SuspendedLine(false, "Ben", "Ana"));
    }

    [Test]
    public void Declined_WithVisitors_ShowsLinkAgainToTheHostOnly()
    {
        var state = new VisitLinkState();
        state.Declined.Add(new VisitKey(1, 20));
        var host = VisitLinkPanelRules.Build(Input(state, 10, 1));
        host.Visible.Should().BeTrue();
        var row = host.Declined.Should().ContainSingle().Subject;
        row.CanLinkAgain.Should().BeTrue();
        row.VisitorName.Should().Be("Ana");
        VisitLinkPanelRules.Build(Input(state, 20, 2)).Declined.Should().BeEmpty();
    }

    [Test]
    public void Declined_WithoutVisitors_HasNoRow()
    {
        var state = new VisitLinkState();
        state.Declined.Add(new VisitKey(1, 20));
        var model = VisitLinkPanelRules.Build(Input(state, 10, 1, visitors: new Dictionary<VisitKey, int>()));
        model.Declined.Should().BeEmpty();
        model.Visible.Should().BeFalse();
        VisitLinkPanelRules.Build(Input(state, 10, 1, known: false)).Declined.Should().BeEmpty();
    }

    [Test]
    public void TwoEdges_OnlyTheSecondWarns_TheCardIsAmber_AndTheDetailNamesTheFirstEdge()
    {
        var state = AnaVisitsBen();
        state.Edges[new VisitKey(2, 30)] = new VisitEdge { HomeMapIds = new[] { 3 }, RunningTicks = 72000 - 7200 };
        var visitors = new Dictionary<VisitKey, int> { [new VisitKey(1, 20)] = 3, [new VisitKey(2, 30)] = 5 };
        var model = VisitLinkPanelRules.Build(Input(state, 20, 2, visitors: visitors));
        model.Edges.Select(e => e.Warn).Should().Equal(false, true);
        model.Warn.Should().BeTrue();
        model.Detail.Should().Contain("Visitors: Ana (3).");
        model.CardLine.Should().Be("Ana (3). About 20 min left.");
    }

    [Test]
    public void Spectator_ViewingTheHostMapOfASuspendedEdge_SeesNothing()
    {
        var state = AnaVisitsBen(suspended: true);
        state.HeldMaps.Add(2);
        VisitLinkPanelRules.Build(Input(state, 99, 1)).Visible.Should().BeFalse();
    }

    [Test]
    public void Suspended_CardLineIsTheFirstSentence_ActiveEdgeHasNoSuspendedLine()
    {
        var state = AnaVisitsBen(suspended: true);
        state.HeldMaps.Add(1);
        var model = VisitLinkPanelRules.Build(Input(state, 20, 2));
        model.CardLine.Should().Be("Link paused: Ben is offline.");
        VisitLinkPanelRules.Build(Input(AnaVisitsBen(), 20, 2)).SuspendedLine.Should().BeNull();
    }

    [Test]
    public void Declined_CardLineIsTheFirstSentence()
    {
        var state = new VisitLinkState();
        state.Declined.Add(new VisitKey(1, 20));
        VisitLinkPanelRules.Build(Input(state, 10, 1)).CardLine.Should().Be("Ana's colonists are on your map.");
    }

    [Test]
    public void Declined_WithZeroVisitors_HasNoRow()
    {
        var state = new VisitLinkState();
        state.Declined.Add(new VisitKey(1, 20));
        var visitors = new Dictionary<VisitKey, int> { [new VisitKey(1, 20)] = 0 };
        VisitLinkPanelRules.Build(Input(state, 10, 1, visitors: visitors)).Visible.Should().BeFalse();
    }
}

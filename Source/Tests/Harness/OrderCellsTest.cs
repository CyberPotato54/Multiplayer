using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>The cell of the claim rows' Goto order: a fixed scan over offsets, the first one the driver accepts (standable
/// and reachable). A Goto to a cell the pawn cannot reach ends in the tick it starts, and the watcher never sees it.</summary>
[TestFixture]
public class OrderCellsTest
{
    [Test]
    public void Offsets_AreTheFourAxesThenTheFourDiagonals_InAFixedOrder()
    {
        OrderCells.Offsets(5).Should().Equal((5, 0), (-5, 0), (0, 5), (0, -5), (5, 5), (-5, 5), (5, -5), (-5, -5));
        OrderCells.Offsets(5).Should().Equal(OrderCells.Offsets(5));
    }

    [Test]
    public void Distance_IsFiveCells()
    {
        OrderCells.Distance.Should().Be(5);
    }

    [Test]
    public void Pick_TakesTheFirstOffsetTheTestAccepts_AndAsksNoFurther()
    {
        var asked = new List<(int, int)>();
        var picked = OrderCells.Pick(5, o => { asked.Add(o); return o is (0, 5); });

        picked.Should().Be((0, 5));
        asked.Should().Equal((5, 0), (-5, 0), (0, 5));
    }

    [Test]
    public void Pick_GivesTheSameOffsetForTheSameAnswers()
    {
        OrderCells.Pick(5, o => o.Dx < 0).Should().Be(OrderCells.Pick(5, o => o.Dx < 0));
        OrderCells.Pick(5, o => o.Dx < 0).Should().Be((-5, 0));
    }

    [Test]
    public void Pick_ReturnsNull_WhenNoOffsetIsAccepted()
    {
        OrderCells.Pick(5, _ => false).Should().BeNull();
    }

    [Test]
    public void Offsets_RefuseADistanceBelowOne()
    {
        var act = () => OrderCells.Offsets(0);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Test]
    public void TheOrderVerb_UsesThePickedCell_ForBothVerbs_AndWritesAnOrderEvent()
    {
        var claim = File.ReadAllText(SourcePath("ClaimVerbs.cs"));
        var order = claim[claim.IndexOf("public static string OrderPawn(", StringComparison.Ordinal)..];
        order = order[..order.IndexOf("The claim table as id=name", StringComparison.Ordinal)];

        order.Should().Contain("OrderCells.Pick(OrderCells.Distance");
        order.Should().Contain(".Standable(");
        order.Should().Contain("CanReach(");
        order.Should().Contain("no reachable cell");
        order.Should().NotContain("new IntVec3(3, 0, 0)");

        var verb = claim[claim.IndexOf("class OrderPawnVerb", StringComparison.Ordinal)..];
        verb = verb[..verb.IndexOf("internal static partial class Mp", StringComparison.Ordinal)];
        verb.Should().Contain("Events.Write(\"order\"");
        verb.Should().Contain("Mp.OrderPawn(");

        var verbs = File.ReadAllText(SourcePath("Verbs.cs"));
        verbs.Should().Contain("[\"forge-order\"] = runner => new OrderPawnVerb(runner, forge: true)");
        verbs.Should().Contain("[\"order-pawn\"] = runner => new OrderPawnVerb(runner, forge: false)");
    }

    private static string SourcePath(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "HarnessDriver", file)))
            dir = dir.Parent;
        return dir == null
            ? throw new InvalidOperationException("the repository root is not above the tests")
            : Path.Combine(dir.FullName, "Source", "HarnessDriver", file);
    }
}

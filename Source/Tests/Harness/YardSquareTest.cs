using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The square yard-build picks: free cells all over, and a wall that every border cell accepts (ledger ruling A91).
[TestFixture]
public class YardSquareTest
{
    private const int Width = 20;
    private const int Height = 20;

    private static int Cell(int x, int z) => z * Width + x;

    // Centers outward from (10,10) by distance, ties in scan order: the order of the driver's radial list.
    private static List<int> Centers()
    {
        var list = new List<(int Cell, int D)>();
        for (var z = 0; z < Height; z++)
            for (var x = 0; x < Width; x++)
                list.Add((Cell(x, z), (x - 10) * (x - 10) + (z - 10) * (z - 10)));
        return list.OrderBy(t => t.D).Select(t => t.Cell).ToList();
    }

    private static bool InGrid(int c) => c >= 0 && c < Width * Height;

    [Test]
    public void AnAllGoodGrid_KeepsTheFirstCenter()
    {
        var centers = Centers();

        YardSquare.Find(centers, Width, InGrid, InGrid).Should().Be(Cell(10, 10));
    }

    [Test]
    public void AMarshBorderCellAtTheCenterSquare_GivesTheNextSquare()
    {
        var marsh = Cell(13, 13);
        var centers = Centers();

        var found = YardSquare.Find(centers, Width, InGrid, c => InGrid(c) && c != marsh);

        found.Should().Be(centers[1]);
        found.Should().NotBe(Cell(10, 10));
        YardSquare.Border(found!.Value, Width).Should().NotContain(marsh);
    }

    [Test]
    public void AMarshCellInTheInterior_DoesNotRefuseTheWall()
    {
        // The wall test asks the border only; the interior needs just to be free.
        var marsh = Cell(10, 10);

        YardSquare.Find(Centers(), Width, InGrid, c => c != marsh).Should().Be(Cell(10, 10));
    }

    [Test]
    public void ANonFreeCell_RefusesTheSquare()
    {
        var blocked = Cell(10, 12);

        var found = YardSquare.Find(Centers(), Width, c => InGrid(c) && c != blocked, InGrid);

        found.Should().NotBe(Cell(10, 10));
        found.Should().NotBeNull();
    }

    [Test]
    public void NoSquare_ReturnsNullAndTheStepKeepsItsMessage()
    {
        YardSquare.Find(Centers(), Width, InGrid, _ => false).Should().BeNull();
        YardSquare.NoSquareMessage(1).Should().Be("no empty 7 by 7 square on map 1");
    }

    [Test]
    public void ASquareThatWrapsTheEdgeOfARow_IsRefused()
    {
        // Center x 1 with half 3 would read x -2 as the end of the row above.
        YardSquare.Find([Cell(1, 10)], Width, InGrid, InGrid).Should().BeNull();
        YardSquare.Find([Cell(18, 10)], Width, InGrid, InGrid).Should().BeNull();
        YardSquare.Find([Cell(10, 1)], Width, InGrid, InGrid).Should().BeNull();
    }

    [Test]
    public void TheBorderHasTwentyFourCellsRowByRow()
    {
        var border = YardSquare.Border(Cell(10, 10), Width);

        border.Should().HaveCount(24);
        border[0].Should().Be(Cell(7, 7));
        border[6].Should().Be(Cell(13, 7));
        border[7].Should().Be(Cell(7, 8));
        border[8].Should().Be(Cell(13, 8));
        border[23].Should().Be(Cell(13, 13));
    }

    // Night 1 row 17 (pair-long on two-colony): the radius-50 list of the game ran out after four yards per map, so
    // the search goes on past it, ring by ring, to the edge of the map.
    [Test]
    public void Ring_CoversTheCellsFromTheInnerRadiusOutward_InDistanceOrder()
    {
        var ring = YardSquare.Ring(30, 30, 61, 61, 20).ToList();

        ring.Should().OnlyHaveUniqueItems();
        ring.Should().OnlyContain(c => Dist2(c, 61, 30, 30) >= 400);
        ring.Select(c => Dist2(c, 61, 30, 30)).Should().BeInAscendingOrder();
        ring.Should().Contain(30 * 61 + 50).And.NotContain(30 * 61 + 30).And.NotContain(30 * 61 + 49 - 30);
    }

    [Test]
    public void Ring_StaysWhereASquareCanFit()
    {
        var ring = YardSquare.Ring(10, 10, 21, 21, 0).ToList();

        // Centers keep half cells from every edge: x and z from 3 to 17.
        ring.Should().OnlyContain(c => c % 21 >= 3 && c % 21 <= 17 && c / 21 >= 3 && c / 21 <= 17);
        ring.Should().HaveCount(15 * 15);
        ring[0].Should().Be(10 * 21 + 10);
    }

    [Test]
    public void Ring_BreaksADistanceTieByRowThenColumn()
    {
        var ring = YardSquare.Ring(10, 10, 21, 21, 1).Take(4).ToList();

        ring.Should().Equal(9 * 21 + 10, 10 * 21 + 9, 10 * 21 + 11, 11 * 21 + 10);
    }

    // A map of 75 cells has a radial radius of 33.5: the radial list stops there and the ring starts at the whole
    // radius below it, so no cell falls between the two (a duplicate in both lists is harmless to the search).
    [Test]
    public void Ring_StartsAtTheWholeRadiusBelowAFractionalOne()
    {
        var ring = YardSquare.Ring(37, 37, 75, 75, 33.5).ToList();

        ring.Should().Contain(37 * 75 + 37 + 33, "the lists overlap by under a cell");
        ring.Should().NotContain(37 * 75 + 37 + 32);
        ring.Select(c => Dist2(c, 75, 37, 37)).Should().OnlyContain(d => d >= 33 * 33);
    }

    [Test]
    public void ASquareFarFromTheCenter_IsFoundOnceTheNearOnesAreTaken()
    {
        // Only the columns 52 to 58 hold a free square: the near list alone finds none, the ring after it finds it.
        const int w = 61;
        bool Free(int c) => c % w >= 52 && c % w <= 58 && c >= 0 && c < w * w;
        var near = Enumerable.Range(0, w * w).Where(c => Dist2(c, w, 30, 30) < 400).OrderBy(c => c).ToList();

        YardSquare.Find(near, w, Free, Free).Should().BeNull();
        YardSquare.Find(near.Concat(YardSquare.Ring(30, 30, w, w, 20)), w, Free, Free).Should().NotBeNull();
    }

    private static int Dist2(int cell, int width, int cx, int cz)
    {
        var dx = cell % width - cx;
        var dz = cell / width - cz;
        return dx * dx + dz * dz;
    }
}

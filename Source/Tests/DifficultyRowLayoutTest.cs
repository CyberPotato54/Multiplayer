using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>The admin controls of the Factions window fit their column: nothing overlaps and nothing leaves it.</summary>
[TestFixture]
public class DifficultyRowLayoutTest
{
    private static IEnumerable<(string Name, IReadOnlyList<ControlBox> Boxes)> Cases(float width)
    {
        yield return ("own", DifficultyRowLayout.ForColony(width, true, false));
        yield return ("admin", DifficultyRowLayout.ForColony(width, false, true));
        yield return ("own+admin", DifficultyRowLayout.ForColony(width, true, true));
        yield return ("world", DifficultyRowLayout.ForWorldDefault(width));
    }

    private static bool Overlap(ControlBox a, ControlBox b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    [TestCase(320f)]
    [TestCase(400f)]
    [TestCase(700f)]
    [TestCase(120f)]
    public void NothingOverlapsAndEverythingLiesInsideTheColumn(float width)
    {
        foreach (var (name, boxes) in Cases(width))
        {
            boxes.Should().NotBeEmpty(name);
            foreach (var b in boxes)
            {
                b.X.Should().BeGreaterThanOrEqualTo(0f, name);
                (b.X + b.Width).Should().BeLessThanOrEqualTo(width + 0.001f, name);
                b.Y.Should().BeGreaterThanOrEqualTo(0f, name);
                b.Width.Should().BeGreaterThan(0f, name);
            }

            for (var i = 0; i < boxes.Count; i++)
                for (var j = i + 1; j < boxes.Count; j++)
                    Overlap(boxes[i], boxes[j]).Should().BeFalse($"{name} {i} {j}");
        }
    }

    [Test]
    public void TheWorldDefaultRowOf404DoesNotFitAColumnOf320SoTheCheckboxHasItsOwnLine()
    {
        var boxes = DifficultyRowLayout.ForWorldDefault(320f);
        boxes.Select(b => b.Row).Should().Equal(0, 1);
        boxes[0].Width.Should().Be(180f);
        boxes[1].Width.Should().Be(220f);
        boxes[1].X.Should().Be(0f);
    }

    [Test]
    public void ARoomyColumnKeepsTheColonyButtonsOnOneRow()
    {
        DifficultyRowLayout.ForColony(320f, true, true).Select(b => b.Row).Should().Equal(0, 0);
        DifficultyRowLayout.ForColony(200f, true, true).Select(b => b.Row).Should().Equal(0, 1);
    }

    [Test]
    public void TheHeightCountsEveryRowAndNoneWhenThereIsNoControl()
    {
        DifficultyRowLayout.HeightOf(DifficultyRowLayout.ForColony(320f, false, false)).Should().Be(0f);
        DifficultyRowLayout.HeightOf(DifficultyRowLayout.ForColony(320f, true, false)).Should().Be(24f);
        DifficultyRowLayout.HeightOf(DifficultyRowLayout.ForWorldDefault(320f)).Should().Be(49f);
    }
}

using Multiplayer.Common;

namespace Tests;

// Item 3: the join check's list compare, with and without the content source.
[TestFixture]
public class ModListCompareTest
{
    private const int Workshop = 3, ModsFolder = 2;

    private static IReadOnlyList<(string, int)> List(params (string, int)[] mods) => mods;

    [Test]
    public void SameListsAndSources_Match()
    {
        var list = List(("ludeon.rimworld", 1), ("brrainz.harmony", Workshop));
        Assert.That(ModListCompare.Compare(list, list, false), Is.EqualTo(ModListDiff.None));
        Assert.That(ModListCompare.Compare(list, list, true), Is.EqualTo(ModListDiff.None));
    }

    [Test]
    public void OneModFromAnotherSource_FailsWhenSourcesCount_AndPassesWhenSourceBlind()
    {
        var server = List(("ludeon.rimworld", 1), ("brrainz.harmony", Workshop));
        var local = List(("ludeon.rimworld", 1), ("brrainz.harmony", ModsFolder));
        Assert.That(ModListCompare.Compare(server, local, false), Is.EqualTo(ModListDiff.NoMatchAsSets));
        Assert.That(ModListCompare.Compare(server, local, true), Is.EqualTo(ModListDiff.None));
    }

    [Test]
    public void ADifferentPackageId_IsADifferentSet_EvenWhenSourceBlind()
    {
        var server = List(("ludeon.rimworld", 1), ("brrainz.harmony", Workshop));
        var local = List(("ludeon.rimworld", 1), ("other.mod", Workshop));
        Assert.That(ModListCompare.Compare(server, local, true), Is.EqualTo(ModListDiff.NoMatchAsSets));
    }

    [Test]
    public void AMissingAndAnExtraMod_AreDifferentSets()
    {
        var server = List(("ludeon.rimworld", 1), ("brrainz.harmony", Workshop));
        Assert.That(ModListCompare.Compare(server, List(("ludeon.rimworld", 1)), true), Is.EqualTo(ModListDiff.NoMatchAsSets));
        Assert.That(ModListCompare.Compare(List(("ludeon.rimworld", 1)), server, true), Is.EqualTo(ModListDiff.NoMatchAsSets));
    }

    [Test]
    public void SameModsInAnotherOrder_AreWrongOrder_WithAndWithoutSources()
    {
        var server = List(("a", Workshop), ("b", Workshop), ("c", ModsFolder));
        var local = List(("b", Workshop), ("a", Workshop), ("c", ModsFolder));
        Assert.That(ModListCompare.Compare(server, local, false), Is.EqualTo(ModListDiff.WrongOrder));
        Assert.That(ModListCompare.Compare(server, local, true), Is.EqualTo(ModListDiff.WrongOrder));
    }

    [Test]
    public void SourceBlind_StillComparesOrderByPackageId()
    {
        var server = List(("a", Workshop), ("b", Workshop));
        var local = List(("b", ModsFolder), ("a", ModsFolder));
        Assert.That(ModListCompare.Compare(server, local, true), Is.EqualTo(ModListDiff.WrongOrder));
    }

    [Test]
    public void EmptyListsMatch() =>
        Assert.That(ModListCompare.Compare(List(), List(), true), Is.EqualTo(ModListDiff.None));
}

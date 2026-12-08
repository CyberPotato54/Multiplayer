using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>The once-only record of a colony (Stage 2, O1): colony id to the incident defs it was already offered.</summary>
[TestFixture]
public class ColonyOnceTableTest
{
    [Test]
    public void MarkAndHas_PerColonyAndDef()
    {
        var table = new ColonyOnceTable();
        table.Mark(16, "GiveQuest_Intro_Deserter");

        Assert.That(table.Has(16, "GiveQuest_Intro_Deserter"), Is.True);
        Assert.That(table.Has(16, "GiveQuest_Intro_Wimp"), Is.False);
        Assert.That(table.Has(18, "GiveQuest_Intro_Deserter"), Is.False);
    }

    [Test]
    public void TwoColoniesDoNotShareAMark()
    {
        var table = new ColonyOnceTable();
        table.Mark(16, "GiveQuest_Intro_Wimp");
        table.Mark(18, "GiveQuest_Intro_Deserter");

        Assert.That(table.Has(18, "GiveQuest_Intro_Wimp"), Is.False);
        Assert.That(table.Has(16, "GiveQuest_Intro_Deserter"), Is.False);
        Assert.That(table.Count, Is.EqualTo(2));
    }

    [Test]
    public void MarkingTwiceKeepsOneEntry()
    {
        var table = new ColonyOnceTable();
        table.Mark(16, "GiveQuest_Intro_Wimp");
        table.Mark(16, "GiveQuest_Intro_Wimp");

        Assert.That(table.Count, Is.EqualTo(1));
    }

    [Test]
    public void SavingGivesAscendingStringsSortedByIdThenName()
    {
        var table = new ColonyOnceTable();
        table.Mark(18, "GiveQuest_Intro_Wimp");
        table.Mark(16, "GiveQuest_Intro_Wimp");
        table.Mark(16, "GiveQuest_Intro_Deserter");
        table.Mark(9, "GiveQuest_Intro_Wimp");

        Assert.That(table.ToSaved(), Is.EqualTo(new[]
        {
            "9:GiveQuest_Intro_Wimp",
            "16:GiveQuest_Intro_Deserter",
            "16:GiveQuest_Intro_Wimp",
            "18:GiveQuest_Intro_Wimp",
        }));
    }

    [Test]
    public void ASaveRoundTrips()
    {
        var table = new ColonyOnceTable();
        table.Mark(16, "GiveQuest_Intro_Deserter");
        table.Mark(18, "GiveQuest_Intro_Wimp");

        var loaded = ColonyOnceTable.FromSaved(table.ToSaved());

        Assert.That(loaded.Count, Is.EqualTo(2));
        Assert.That(loaded.Has(16, "GiveQuest_Intro_Deserter"), Is.True);
        Assert.That(loaded.Has(18, "GiveQuest_Intro_Wimp"), Is.True);
        Assert.That(loaded.ToSaved(), Is.EqualTo(table.ToSaved()));
    }

    [Test]
    public void ASaveWithoutTheNodeIsEmpty()
    {
        Assert.That(ColonyOnceTable.FromSaved(null).Count, Is.EqualTo(0));
        Assert.That(ColonyOnceTable.FromSaved(new List<string>()).Count, Is.EqualTo(0));
    }

    [Test]
    public void AMalformedStringIsSkippedAndTheRestLoad()
    {
        var loaded = ColonyOnceTable.FromSaved(new List<string>
        {
            "x", "16", ":a", "16:", "", "abc:GiveQuest_Intro_Wimp", "16:GiveQuest_Intro_Deserter",
        });

        Assert.That(loaded.Count, Is.EqualTo(1));
        Assert.That(loaded.Has(16, "GiveQuest_Intro_Deserter"), Is.True);
    }

    [Test]
    public void ANullEntryIsSkipped()
    {
        var loaded = ColonyOnceTable.FromSaved(new List<string?> { null, "18:GiveQuest_Intro_Wimp" }!);

        Assert.That(loaded.Count, Is.EqualTo(1));
        Assert.That(loaded.Has(18, "GiveQuest_Intro_Wimp"), Is.True);
    }

    [Test]
    public void DropWhereRemovesTheOtherColoniesEntries()
    {
        var table = new ColonyOnceTable();
        table.Mark(16, "GiveQuest_Intro_Wimp");
        table.Mark(16, "GiveQuest_Intro_Deserter");
        table.Mark(18, "GiveQuest_Intro_Wimp");
        table.Mark(20, "GiveQuest_Intro_Deserter");

        table.DropWhere(id => id != 16);

        Assert.That(table.Count, Is.EqualTo(2));
        Assert.That(table.Has(16, "GiveQuest_Intro_Wimp"), Is.True);
        Assert.That(table.Has(18, "GiveQuest_Intro_Wimp"), Is.False);
        Assert.That(table.Has(20, "GiveQuest_Intro_Deserter"), Is.False);
    }
}

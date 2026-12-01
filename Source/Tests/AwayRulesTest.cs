using Multiplayer.Common.Presence;

namespace Tests;

[TestFixture]
public class AwayRulesTest
{
    private static ColonySnapshot Snap(int colonists = 4, int graves = 1, int age = 40, bool held = false, int history = 0,
        string name = "Benburg", int id = 2) => new(id, name, colonists, graves, age, held, history);

    [TestCase(599L, true, true, false)]
    [TestCase(600L, true, true, true)]
    [TestCase(5000L, false, true, false)]
    [TestCase(5000L, true, false, false)]
    public void ShouldOpen_NeedsTenMinutesContentAndTheSetting(long away, bool content, bool setting, bool expected) =>
        Assert.That(AwayRules.ShouldOpen(away, content, setting), Is.EqualTo(expected));

    [Test]
    public void ReadyToOpen_WaitsForQuietTime_AndNoDialog()
    {
        Assert.That(AwayRules.ReadyToOpen(2.9, 10, false), Is.False);
        Assert.That(AwayRules.ReadyToOpen(5, 1.9, false), Is.False);
        Assert.That(AwayRules.ReadyToOpen(5, 2.1, false), Is.True);
        Assert.That(AwayRules.ReadyToOpen(5, 10, true), Is.False);
        Assert.That(AwayRules.ReadyToOpen(90, 0.5, false), Is.True);
        Assert.That(AwayRules.ReadyToOpen(90, 0.5, true), Is.False);
    }

    [Test]
    public void MoreColonists_FewerColonists_AndEqual()
    {
        Assert.That(AwayRules.Compare(Snap(colonists: 3), Snap(colonists: 4)).Lines, Does.Contain("Colonists: 4 (was 3)"));
        Assert.That(AwayRules.Compare(Snap(colonists: 5), Snap(colonists: 4)).Lines, Does.Contain("Colonists: 4 (was 5)"));
        Assert.That(AwayRules.Compare(Snap(colonists: 4, graves: 1), Snap(colonists: 4, graves: 2)).Lines,
            Does.Contain("Colonists: 4 (no change)"));
    }

    [Test]
    public void Graves_AreCountedWhenTheyGrow()
    {
        Assert.That(AwayRules.Compare(Snap(graves: 1), Snap(graves: 2)).Lines, Does.Contain("Graves: 2 (1 new)"));
        Assert.That(AwayRules.Compare(Snap(graves: 1), Snap(graves: 1, colonists: 5)).Lines, Does.Contain("Graves: 1"));
    }

    [Test]
    public void HeldToPlaying_AndPlayingToHeld()
    {
        var changed = AwayRules.Compare(Snap(held: true), Snap(held: false, colonists: 5));
        Assert.That(changed.Lines, Does.Contain("playing now"));
        Assert.That(AwayRules.Compare(Snap(held: false), Snap(held: true, colonists: 5)).Lines, Does.Contain("held"));
    }

    [Test]
    public void ANewColony_AndAGoneColony()
    {
        var added = AwayRules.Compare(null, Snap());
        Assert.That(added.Lines, Does.Contain("New since your last visit"));
        Assert.That(added.Changed, Is.True);
        var gone = AwayRules.Compare(Snap(), null);
        Assert.That(gone.Lines, Is.EqualTo(new[] { "No longer in the world" }));
        Assert.That(gone.Changed, Is.True);
    }

    [Test]
    public void NoChange_PrintsTheNoChangeLine()
    {
        var same = AwayRules.Compare(Snap(), Snap());
        Assert.That(same.Changed, Is.False);
        Assert.That(same.Lines, Is.EqualTo(new[] { "No change since your visit." }));
    }

    [Test]
    public void ColonyAge_ShowsDaysOlder_AndNeverANegativeDifference()
    {
        Assert.That(AwayRules.Compare(Snap(age: 40), Snap(age: 46, colonists: 5)).Lines, Does.Contain("Colony age: day 46 (6 days older)"));
        Assert.That(AwayRules.Compare(Snap(age: 40), Snap(age: 41, colonists: 5)).Lines, Does.Contain("Colony age: day 41 (1 day older)"));
        var back = AwayRules.Compare(Snap(age: 40), Snap(age: 30, colonists: 5)).Lines;
        Assert.That(back.Any(l => l.StartsWith("Colony age")), Is.False);
    }

    [Test]
    public void TheWords_AreAsSpecified()
    {
        Assert.That(AwayTexts.Title, Is.EqualTo("While you were away"));
        Assert.That(AwayTexts.LastHere("12 minutes ago"), Is.EqualTo("You were last here 12 minutes ago."));
        Assert.That(AwayTexts.BlockServer, Is.EqualTo("From the server"));
        Assert.That(AwayTexts.BlockOwn, Is.EqualTo("Your colony"));
        Assert.That(AwayTexts.BlockOthers, Is.EqualTo("Other colonies"));
        Assert.That(AwayTexts.Choices(2), Is.EqualTo("Choice letters waiting: 2"));
        Assert.That(AwayTexts.Held, Is.EqualTo("Your colony is held."));
        Assert.That(AwayTexts.Colonists(5, 6), Is.EqualTo("Colonists: 5 (was 6)"));
        Assert.That(AwayTexts.Colonists(5, 5), Is.EqualTo("Colonists: 5 (no change)"));
        Assert.That(AwayTexts.Graves(3, 2), Is.EqualTo("Graves: 3 (2 new)"));
        Assert.That(AwayTexts.Graves(3, 0), Is.EqualTo("Graves: 3"));
        Assert.That(AwayTexts.Age(52, 6), Is.EqualTo("Colony age: day 52 (6 days older)"));
        Assert.That(AwayTexts.Age(52, 1), Is.EqualTo("Colony age: day 52 (1 day older)"));
        Assert.That(AwayTexts.Age(52, 0), Is.EqualTo("Colony age: day 52"));
        Assert.That(AwayTexts.History(4), Is.EqualTo("History: 4 new entries"));
        Assert.That(AwayTexts.History(1), Is.EqualTo("History: 1 new entry"));
        Assert.That(AwayTexts.Playing, Is.EqualTo("playing now"));
        Assert.That(AwayTexts.NotOnline, Is.EqualTo("nobody is on"));
        Assert.That(AwayTexts.NewColony, Is.EqualTo("New since your last visit"));
        Assert.That(AwayTexts.GoneColony, Is.EqualTo("No longer in the world"));
        Assert.That(AwayTexts.NoChange, Is.EqualTo("No change since your visit."));
        Assert.That(AwayTexts.ShowAgainButton, Is.EqualTo("While you were away"));
        Assert.That(AwayTexts.NeverTick, Is.EqualTo("Do not open this window at a join"));
        Assert.That(AwayTexts.CloseButton, Is.EqualTo("Close"));
        Assert.That(AwayTexts.NoEarlierVisit, Is.EqualTo("No earlier visit on this PC."));
    }

    [Test]
    public void TheOwnColony_GetsChoicesHeldColonistsHistoryAndAge()
    {
        var own = AwayRules.Own(Snap(colonists: 6, age: 46, history: 9), Snap(colonists: 5, age: 40, history: 4), 2);
        Assert.That(own, Is.EqualTo(new[]
        {
            "Choice letters waiting: 2", "Colonists: 6 (was 5)", "History: 5 new entries", "Colony age: day 46 (6 days older)"
        }));
        Assert.That(AwayRules.Own(Snap(held: true), Snap(held: true), 0), Does.Contain("Your colony is held."));
        Assert.That(AwayRules.Own(Snap(), null, 0), Does.Contain("No earlier visit on this PC."));
    }

    [Test]
    public void TheBound_KeepsAWrittenFileUnder8KiB_AndTheViewersOwnColony()
    {
        var m = new ServerMemory { LastLeaveUnix = 1, View = new ViewMemory("map", 1, 1, 1, 1, 0, 1) };
        // 3-byte letters, 40 of them: 64 colonies are over 8 KiB, so the writer has to drop some.
        for (var i = 0; i < 64; i++)
            m.Colonies.Add(new ColonySnapshot(i, new string('\u20ac', 40), 1, 0, 1, false, 0));
        Assert.That(System.Text.Encoding.UTF8.GetByteCount(ServerMemoryFile.Write(m)), Is.GreaterThan(ServerMemoryFile.MaxBytes));

        // The own colony is the last in the list, the first to go under the old rule.
        var text = AwayRules.WriteBounded(m, ownFactionId: 63);
        Assert.That(System.Text.Encoding.UTF8.GetByteCount(text), Is.LessThanOrEqualTo(ServerMemoryFile.MaxBytes));
        var back = ServerMemoryFile.Parse(text);
        Assert.That(back.Colonies.Count, Is.GreaterThan(0).And.LessThan(64));
        Assert.That(back.Colonies.Any(c => c.FactionId == 63), Is.True);
        Assert.That(back.View, Is.Not.Null);
        Assert.That(back.LastLeaveUnix, Is.EqualTo(1));
    }
}

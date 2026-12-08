using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class HeldCaravanRuleTest
{
    [Test]
    public void NoHomeMap_IsNeverHeld()
    {
        Assert.That(HeldCaravanRule.ColonyIsHeld(new List<int>(), new SortedSet<int> { 1, 2 }), Is.False);
    }

    [Test]
    public void OneOfTwoMapsNotHeld_IsNotHeld()
    {
        Assert.That(HeldCaravanRule.ColonyIsHeld(new List<int> { 1, 2 }, new SortedSet<int> { 1 }), Is.False);
    }

    [Test]
    public void AllHomeMapsHeld_IsHeld()
    {
        Assert.That(HeldCaravanRule.ColonyIsHeld(new List<int> { 1, 2 }, new SortedSet<int> { 1, 2, 7 }), Is.True);
    }

    [Test]
    public void OneHomeMapHeld_IsHeld()
    {
        Assert.That(HeldCaravanRule.ColonyIsHeld(new[] { 4 }, new SortedSet<int> { 4 }), Is.True);
    }

    [Test]
    public void AResumedMap_ReleasesTheColony()
    {
        var held = new SortedSet<int> { 1, 2 };
        Assert.That(HeldCaravanRule.ColonyIsHeld(new[] { 1, 2 }, held), Is.True);
        held.Remove(2);
        Assert.That(HeldCaravanRule.ColonyIsHeld(new[] { 1, 2 }, held), Is.False);
    }

    [Test]
    public void PodsInFlightAreHeld_ByTheNamedSwitch()
    {
        Assert.That(HeldCaravanRule.HoldPodsInFlight, Is.True);
    }

    [Test]
    public void TheCaravanLock_DoesNotPromiseThatThePeopleDoNotAge()
    {
        Assert.That(HeldCaravanTexts.Marker("Hearth"), Does.Not.Contain("age"));
    }

    // M2, M3: the words claim only what holds. An area effect on another colony's map (a toxic spewer) can still reach a
    // held caravan, and things that count calendar days keep counting them.
    [Test]
    public void TheTexts_DoNotPromiseWhatTheHoldDoesNotDo()
    {
        foreach (var text in new[] { HeldCaravanTexts.Marker("Hearth"), HeldCaravanTexts.MarkerPods("Hearth"), HeldCaravanTexts.InspectLine("Hearth") })
        {
            Assert.That(text, Does.Not.Contain("nothing attacks"));
            Assert.That(text, Does.Not.Contain("sicker"));
            Assert.That(text, Does.Not.Contain("needs, health"));
        }

        Assert.That(HeldCaravanTexts.Marker("Hearth"),
            Does.Contain("does not travel, eat, get hungry, bleed or rot").And.Contain("Days on the calendar still count").And.Contain("no new event is aimed at it"));
    }

    private static string Flat(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ");

    [Test]
    public void TheDocsAndTheChangelog_ClaimOnlyWhatHolds()
    {
        var root = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(ClientSource.CommonFile("Multifaction/HeldCaravanRule.cs"))!, "..", "..", ".."));
        var changelog = Flat(System.IO.File.ReadAllText(System.IO.Path.Combine(root, "CHANGELOG.md")));
        var section = changelog.Substring(changelog.IndexOf("### Held caravans", StringComparison.Ordinal));
        section = section.Substring(0, section.IndexOf("### Colony sitter", StringComparison.Ordinal));
        var docs = Flat(System.IO.File.ReadAllText(System.IO.Path.Combine(root, "docs", "hosting-unraid.md")));
        var joining = Flat(System.IO.File.ReadAllText(System.IO.Path.Combine(root, "docs", "joining.md")));

        foreach (var text in new[] { section, docs })
        {
            Assert.That(text, Does.Not.Contain("hungrier or sicker"));
            Assert.That(text, Does.Not.Contain("nothing attacks"));
        }

        Assert.That(section, Does.Contain("days since something happened"));
        Assert.That(section, Does.Contain("toxic spewer"));
        Assert.That(docs, Does.Contain("days since something happened"));
        Assert.That(docs, Does.Contain("toxic spewer"));
        Assert.That(joining, Does.Not.Contain("nothing attacks"));
    }

    [Test]
    public void TheRuleSource_PointsAtNoPlanningDocument()
    {
        var text = System.IO.File.ReadAllText(ClientSource.CommonFile("Multifaction/HeldCaravanRule.cs"));
        Assert.That(text, Does.Not.Contain("question 1"));
        Assert.That(text, Does.Contain("whether pods in flight follow the colony"));
    }

    [Test]
    public void TheTexts_AreTheExactWords()
    {
        Assert.That(HeldCaravanTexts.Marker("Hearth"),
            Is.EqualTo("Held while the players of Hearth are away. This caravan does not travel, eat, get hungry, bleed or rot, and no new event is aimed at it. Days on the calendar still count for it. It waits until they play again or an admin releases the colony."));
        Assert.That(HeldCaravanTexts.MarkerPods("Hearth"),
            Is.EqualTo("Held while the players of Hearth are away. These transport pods stay where they are until they play again or an admin releases the colony."));
        Assert.That(HeldCaravanTexts.InspectLine("Hearth"), Is.EqualTo("Held: the players of Hearth are away. It does not travel, eat, get hungry or bleed."));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void AnEmptyColonyName_GivesThisColony(string? name)
    {
        Assert.That(HeldCaravanTexts.Marker(name), Does.StartWith("Held while the players of this colony are away."));
        Assert.That(HeldCaravanTexts.MarkerPods(name), Does.StartWith("Held while the players of this colony are away."));
        Assert.That(HeldCaravanTexts.InspectLine(name), Is.EqualTo("Held: the players of this colony are away. It does not travel, eat, get hungry or bleed."));
    }
}

[TestFixture]
public class HeldPawnSetTest
{
    private sealed class P { }

    [Test]
    public void APawnInTheSet_IsSkippedOnlyWhileTheWorldTicks()
    {
        var a = new P();
        var set = new HeldPawnSet<P>();
        set.Rebuild(new[] { a });
        Assert.That(set.Skips(true, a), Is.True);
        // A held pawn that has entered a map ticks normally: a map tick is not a world tick.
        Assert.That(set.Skips(false, a), Is.False);
    }

    [Test]
    public void APawnOutsideTheSet_IsNeverSkipped()
    {
        var set = new HeldPawnSet<P>();
        set.Rebuild(new[] { new P() });
        Assert.That(set.Skips(true, new P()), Is.False);
    }

    [Test]
    public void Rebuild_ReplacesTheSet_SoAPawnThatLeftTheCaravanTicksAgain()
    {
        var a = new P();
        var b = new P();
        var set = new HeldPawnSet<P>();
        set.Rebuild(new[] { a, b });
        set.Rebuild(new[] { b });
        Assert.That(set.Skips(true, a), Is.False);
        Assert.That(set.Skips(true, b), Is.True);
    }

    [Test]
    public void TheWorldTickPair_LeavesTheSetEmpty_WhenTheTickThrows()
    {
        var a = new P();
        var set = new HeldPawnSet<P>();

        // The shape of the prefix (Rebuild) and the finalizer (Clear) around a world tick that throws.
        Assert.Throws<InvalidOperationException>(() =>
        {
            try
            {
                set.Rebuild(new[] { a });
                Assert.That(set.Skips(true, a), Is.True);
                throw new InvalidOperationException("the world tick failed");
            }
            finally
            {
                set.Clear();
            }
        });

        Assert.That(set.Count, Is.EqualTo(0));
        Assert.That(set.Skips(true, a), Is.False);
    }

    [Test]
    public void AnEmptySet_SkipsNothing()
    {
        Assert.That(new HeldPawnSet<P>().Skips(true, new P()), Is.False);
    }

    // I1: the hold is whole or not at all. While the pawn hook is not in place nothing is held, whatever the record says.
    [Test]
    public void WhileThePawnHookIsOff_NothingIsHeld()
    {
        Assert.That(HeldCaravanRule.Holds(false, new[] { 1, 2 }, new SortedSet<int> { 1, 2 }), Is.False);
        Assert.That(HeldCaravanRule.Holds(true, new[] { 1, 2 }, new SortedSet<int> { 1, 2 }), Is.True);
        Assert.That(HeldCaravanRule.Holds(true, new[] { 1, 2 }, new SortedSet<int> { 1 }), Is.False);
    }

    [TestCase(0, 0, false)] // nothing held: a world with no pawn to tick proves nothing
    [TestCase(0, 5, false)]
    [TestCase(3, 0, true)] // held pawns, and the hook never ran: another mod took the world pawn tick
    [TestCase(3, 1, false)]
    [TestCase(3, 40, false)]
    public void TheHookCheck_FiresOnlyWhenPawnsAreHeldAndTheHelperNeverRan(int heldPawns, int helperCalls, bool bypassed) =>
        Assert.That(HeldCaravanRule.PawnTickBypassed(heldPawns, helperCalls), Is.EqualTo(bypassed));
}

using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>F3: the claim table, the rule and the texts of "my pawns".</summary>
[TestFixture]
public class PawnClaimTableTest
{
    // ---- the table ----

    [Test]
    public void SetGetRemove()
    {
        var table = new PawnClaimTable();
        table.Set(9, "Ann", 16);
        table.Set(9, "Bob", 16);
        table.Set(3, "Ann", 18);

        Assert.That(table.Count, Is.EqualTo(2));
        Assert.That(table.ClaimantOf(9), Is.EqualTo("Bob"));
        Assert.That(table.FactionOf(3), Is.EqualTo(18));
        Assert.That(table.ClaimantOf(4), Is.Null);
        Assert.That(table.FactionOf(4), Is.Null);
        Assert.That(table.Remove(9), Is.True);
        Assert.That(table.Remove(9), Is.False);
        Assert.That(table.Count, Is.EqualTo(1));
    }

    [Test]
    public void SavesInAscendingIdOrderAndRoundTripsWithTheFactions()
    {
        var table = new PawnClaimTable();
        table.Set(9, "Ann", 16);
        table.Set(3, "Bob", 18);
        table.Set(5, "Cy", 16);

        var (ids, names, factions) = table.ToSaved();
        Assert.That(ids, Is.EqualTo(new[] { 3, 5, 9 }));
        Assert.That(names, Is.EqualTo(new[] { "Bob", "Cy", "Ann" }));
        Assert.That(factions, Is.EqualTo(new[] { 18, 16, 16 }));

        // A joiner or a reload reads the same table from the save.
        var loaded = PawnClaimTable.FromSaved(ids, names, factions);
        var (ids2, names2, factions2) = loaded.ToSaved();
        Assert.That(ids2, Is.EqualTo(ids));
        Assert.That(names2, Is.EqualTo(names));
        Assert.That(factions2, Is.EqualTo(factions));
        Assert.That(loaded.FactionOf(3), Is.EqualTo(18));
    }

    [Test]
    public void TheSavedOrderDoesNotDependOnTheOrderOfTheWrites()
    {
        var a = new PawnClaimTable();
        var b = new PawnClaimTable();
        foreach (var id in new[] { 7, 1, 4, 9, 2 }) a.Set(id, "n" + id, id % 2);
        foreach (var id in new[] { 2, 9, 4, 1, 7 }) b.Set(id, "n" + id, id % 2);

        Assert.That(a.ToSaved().ids, Is.EqualTo(b.ToSaved().ids));
        Assert.That(a.ToSaved().names, Is.EqualTo(b.ToSaved().names));
        Assert.That(a.ToSaved().factions, Is.EqualTo(b.ToSaved().factions));
    }

    [Test]
    public void ASaveWithoutTheNodeIsEmpty()
    {
        Assert.That(PawnClaimTable.FromSaved(null, null, null).Count, Is.EqualTo(0));
        Assert.That(PawnClaimTable.FromSaved(new List<int>(), null, null).Count, Is.EqualTo(0));
    }

    [Test]
    public void ListsOfUnequalLengthKeepTheShortest()
    {
        var table = PawnClaimTable.FromSaved(new List<int> { 1, 2, 3 }, new List<string> { "a", "b" },
            new List<int> { 16, 16, 16 });

        Assert.That(table.Count, Is.EqualTo(2));
        Assert.That(table.ClaimantOf(3), Is.Null);
        Assert.That(PawnClaimTable.FromSaved(new List<int> { 1 }, new List<string> { "a", "b" }, new List<int> { 16 }).Count,
            Is.EqualTo(1));
    }

    [Test]
    public void AClaimWithNoSavedFactionBelongsToNoFaction()
    {
        var table = PawnClaimTable.FromSaved(new List<int> { 1 }, new List<string> { "a" }, null);

        Assert.That(table.ClaimantOf(1), Is.EqualTo("a"));
        Assert.That(table.FactionOf(1), Is.EqualTo(-1));
    }

    [Test]
    public void DropWhereRemovesTheMatches()
    {
        var table = new PawnClaimTable();
        table.Set(1, "a", 16);
        table.Set(2, "b", 16);
        table.Set(3, "c", 16);

        table.DropWhere(id => id != 2);

        Assert.That(table.ToSaved().ids, Is.EqualTo(new[] { 2 }));
    }

    [Test]
    public void ACommandOfOneColonyNeverDropsAnotherColonysEntries()
    {
        var table = new PawnClaimTable();
        table.Set(1, "a", 16);
        table.Set(2, "b", 18);
        table.Set(3, "c", 16);
        table.Set(4, "d", 18);

        // Colony 16's command prunes with a predicate that would drop everything.
        table.DropWhereFaction(16, _ => true);

        Assert.That(table.ToSaved().ids, Is.EqualTo(new[] { 2, 4 }));
        Assert.That(table.FactionOf(2), Is.EqualTo(18));

        table.DropWhereFaction(18, id => id == 2);
        Assert.That(table.ToSaved().ids, Is.EqualTo(new[] { 4 }));
    }

    [Test]
    public void AJoinersLoadedTableEqualsTheSavedOneExactly()
    {
        var table = new PawnClaimTable();
        table.Set(7, "Ann", 16);
        table.Set(2, "Bob", 18);
        table.Set(9, "Cy", 18);

        var (ids, names, factions) = table.ToSaved();
        var loaded = PawnClaimTable.FromSaved(ids, names, factions);

        Assert.That(loaded.ToSaved().ids, Is.EqualTo(ids));
        Assert.That(loaded.ToSaved().names, Is.EqualTo(names));
        Assert.That(loaded.ToSaved().factions, Is.EqualTo(factions));
        Assert.That(loaded.Count, Is.EqualTo(table.Count));
    }

    [Test]
    public void TheCountIsPerFaction()
    {
        var table = new PawnClaimTable();
        for (var i = 0; i < PawnClaimRule.MaxClaims; i++) table.Set(i, "n", 16);
        table.Set(1000, "x", 18);

        Assert.That(table.CountFor(16), Is.EqualTo(60));
        Assert.That(table.CountFor(18), Is.EqualTo(1));
        Assert.That(table.CountFor(99), Is.EqualTo(0));
    }

    [Test]
    public void AColonyAtTheCapDoesNotBlockAnotherColony()
    {
        var table = new PawnClaimTable();
        for (var i = 0; i < PawnClaimRule.MaxClaims; i++) table.Set(i, "n", 16);

        Assert.That(PawnClaimRule.CanClaim(table.CountFor(16), false), Is.False);
        Assert.That(PawnClaimRule.CanClaim(table.CountFor(16), true), Is.True);
        Assert.That(PawnClaimRule.CanClaim(table.CountFor(18), false), Is.True);
    }

    // ---- the rule ----

    [Test]
    public void CleanNameRemovesControlCharactersTrimsAndCutsTo24()
    {
        Assert.That(PawnClaimRule.CleanName(null), Is.EqualTo(""));
        Assert.That(PawnClaimRule.CleanName("  Ann\u0001\n  "), Is.EqualTo("Ann"));
        Assert.That(PawnClaimRule.CleanName(new string('x', 40)).Length, Is.EqualTo(24));
        Assert.That(PawnClaimRule.MaxNameLength, Is.EqualTo(24));
    }

    [Test]
    public void CleanNameDoesNotSplitASurrogatePair()
    {
        var cleaned = PawnClaimRule.CleanName(new string('x', 23) + "\U0001F600tail");

        Assert.That(cleaned.Length, Is.EqualTo(23));
        Assert.That(char.IsHighSurrogate(cleaned[^1]), Is.False);
    }

    [Test]
    public void CleanNameHasNoMarkup()
    {
        foreach (var raw in new[] { "<color=red>Ann", "(*Color=red)Bob", "</b>x", "(/Color)" })
        {
            var cleaned = PawnClaimRule.CleanName(raw);
            Assert.That(cleaned, Does.Not.Contain("<").And.Not.Contain(">").And.Not.Contain("(*").And.Not.Contain("(/"), raw);
        }

        Assert.That(PawnClaimRule.CleanName("Ann (north)"), Is.EqualTo("Ann (north)"));
    }

    [Test]
    public void CleaningTwiceChangesNothing() =>
        Assert.That(PawnClaimRule.CleanName(PawnClaimRule.CleanName("<b>" + new string('x', 40))),
            Is.EqualTo(PawnClaimRule.CleanName("<b>" + new string('x', 40))));

    [Test]
    public void TheVerdictIsFreeMineOrOther()
    {
        Assert.That(PawnClaimRule.Verdict(null, "Ann"), Is.EqualTo(ClaimVerdict.Free));
        Assert.That(PawnClaimRule.Verdict("", "Ann"), Is.EqualTo(ClaimVerdict.Free));
        Assert.That(PawnClaimRule.Verdict("Ann", "Ann"), Is.EqualTo(ClaimVerdict.Mine));
        Assert.That(PawnClaimRule.Verdict("Bob", "Ann"), Is.EqualTo(ClaimVerdict.Other));
    }

    [Test]
    public void NameComparisonIsOrdinalAndCaseSensitive()
    {
        Assert.That(PawnClaimRule.Verdict("ann", "Ann"), Is.EqualTo(ClaimVerdict.Other));
        Assert.That(PawnClaimRule.Verdict("Ann ", "Ann"), Is.EqualTo(ClaimVerdict.Other));
    }

    [Test]
    public void OnlyAnotherPlayersClaimGatesOrders()
    {
        Assert.That(PawnClaimRule.GatesOrders("Bob", "Ann"), Is.True);
        Assert.That(PawnClaimRule.GatesOrders("Ann", "Ann"), Is.False);
        Assert.That(PawnClaimRule.GatesOrders(null, "Ann"), Is.False);
        Assert.That(PawnClaimRule.GatesOrders("", "Ann"), Is.False);
    }

    [Test]
    public void AnEmptyLocalNameNeverGates()
    {
        Assert.That(PawnClaimRule.GatesOrders("Bob", ""), Is.False);
        Assert.That(PawnClaimRule.GatesOrders("Bob", null), Is.False);
    }

    [Test]
    public void ADeadPawnsClaimIsDropped()
    {
        Assert.That(PawnClaimRule.ShouldDrop(resolved: true, dead: true, pawnFactionId: 16, claimFactionId: 16), Is.True);
        Assert.That(PawnClaimRule.ShouldDrop(resolved: false, dead: false, pawnFactionId: null, claimFactionId: 16), Is.True);
    }

    [Test]
    public void APawnRecruitedAwayLosesItsClaim()
    {
        Assert.That(PawnClaimRule.ShouldDrop(true, false, 18, 16), Is.True, "now of another faction");
        Assert.That(PawnClaimRule.ShouldDrop(true, false, null, 16), Is.True, "of no faction");
        Assert.That(PawnClaimRule.ShouldDrop(true, false, 16, -1), Is.True, "a claim with no saved faction");
    }

    [Test]
    public void ALivePawnOfTheClaimsFactionKeepsItsClaim() =>
        Assert.That(PawnClaimRule.ShouldDrop(true, false, 16, 16), Is.False);

    [Test]
    public void TheCapIsSixtyAndAnExistingIdMayBeRewrittenAtTheCap()
    {
        Assert.That(PawnClaimRule.MaxClaims, Is.EqualTo(60));
        Assert.That(PawnClaimRule.CanClaim(59, false), Is.True);
        Assert.That(PawnClaimRule.CanClaim(60, false), Is.False);
        Assert.That(PawnClaimRule.CanClaim(60, true), Is.True);
        Assert.That(PawnClaimRule.CanClaim(100, true), Is.True);
    }

    // ---- the texts ----

    [Test]
    public void TheTextsAreTheOnesTheDesignNames()
    {
        Assert.That(PawnClaimTexts.Mine, Is.EqualTo("Mine"));
        Assert.That(PawnClaimTexts.MineTip, Is.EqualTo("Claim this colonist so your colony mates do not order them by mistake."));
        Assert.That(PawnClaimTexts.TakeOver, Is.EqualTo("Take over"));
        Assert.That(PawnClaimTexts.YesTakeOver, Is.EqualTo("Yes, take over"));
        Assert.That(PawnClaimTexts.ClaimedBy("Bob"), Is.EqualTo("Claimed by Bob"));
        Assert.That(PawnClaimTexts.TakeOverAsk("Tynan", "Bob"), Is.EqualTo("Take over Tynan from Bob?"));
        Assert.That(PawnClaimTexts.ClaimedLine("Ann", "Tynan"), Is.EqualTo("Ann claimed Tynan."));
        Assert.That(PawnClaimTexts.ReleasedLine("Ann", "Tynan"), Is.EqualTo("Ann released Tynan."));
        Assert.That(PawnClaimTexts.TookOverLine("Ann", "Tynan", "Bob"), Is.EqualTo("Ann took over Tynan from Bob."));
        Assert.That(PawnClaimTexts.Reason("Bob"), Is.EqualTo("Claimed by Bob. Take it over first."));
    }

    [Test]
    public void EveryTextFormatsHasNoEmDashAndCleansItsNames()
    {
        foreach (var text in PawnClaimTexts.All)
        {
            Assert.That(text, Does.Not.Contain("—"), text);
            Assert.DoesNotThrow(() => string.Format(text, "a", "b", "c"), text);
        }

        Assert.That(PawnClaimTexts.Reason("<size=999>Bob"), Does.Not.Contain("<"));
        Assert.That(PawnClaimTexts.ClaimedLine("(*Color=red)Ann", "<b>Tynan"), Does.Not.Contain("(*").And.Not.Contain("<"));
        Assert.That(PawnClaimTexts.TookOverLine("a", "b", "<i>c"), Does.Not.Contain("<"));
    }
}

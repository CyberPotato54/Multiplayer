using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// F2 (v0.1.3 DLC clocks): the saved table of colony stamps, rows of (colony, key) to a tick. The pure table is tested here
/// and the wiring of its save node is read from the client source.
/// </summary>
[TestFixture]
public class ColonyStampTableTest
{
    private const string CompFile = "Factions/ColonyStamps.cs";
    private const string WorldComp = "Comp/World/MultiplayerWorldComp.cs";

    private static string Squash(object node) => string.Concat(node.ToString()!.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void GetOrAndSet_KeepTheLastValue_AndAnAbsentRowGivesTheFallback()
    {
        var table = new ColonyStampTable();
        table.Get(3, "boss:called").Should().BeNull();
        table.GetOr(3, "boss:called", -9999999).Should().Be(-9999999);

        table.Set(3, "boss:called", 100);
        table.Set(3, "boss:called", 200);

        table.Get(3, "boss:called").Should().Be(200);
        table.GetOr(3, "boss:called", -1).Should().Be(200);
        table.Get(4, "boss:called").Should().BeNull("another colony has no row");
        table.Count.Should().Be(1);
    }

    [Test]
    public void ARowOfOneColony_LeavesTheOthersAtTheFallback()
    {
        var table = new ColonyStampTable();
        table.Set(1, "anomaly:biosignature", 5000);

        table.GetOr(2, "anomaly:biosignature", -1800000).Should().Be(-1800000);
    }

    [Test]
    public void Remove_RemovesOneRow_AndReportsWhetherThereWasOne()
    {
        var table = new ColonyStampTable();
        table.Set(1, "a", 1);
        table.Set(1, "b", 2);

        table.Remove(1, "a").Should().BeTrue();
        table.Remove(1, "a").Should().BeFalse();
        table.Remove(7, "a").Should().BeFalse();
        table.Get(1, "b").Should().Be(2);
        table.Count.Should().Be(1);
    }

    [Test]
    public void RemoveColony_RemovesEveryRowOfThatColonyOnly()
    {
        var table = new ColonyStampTable();
        table.Set(1, "a", 1);
        table.Set(1, "b", 2);
        table.Set(2, "a", 3);

        table.RemoveColony(1).Should().Be(2);

        table.Get(1, "a").Should().BeNull();
        table.Get(2, "a").Should().Be(3);
        table.RemoveColony(1).Should().Be(0);
    }

    [Test]
    public void RemoveWhereKey_RemovesTheMatchingKeyOfEveryColony()
    {
        var table = new ColonyStampTable();
        table.Set(1, ColonyStampKeys.Psychic("SummonAnimals"), 1);
        table.Set(2, ColonyStampKeys.Psychic("Chronophagy"), 2);
        table.Set(2, ColonyStampKeys.BossCalled, 3);

        table.RemoveWhereKey(k => k.StartsWith(ColonyStampKeys.PsychicPrefix, StringComparison.Ordinal)).Should().Be(2);

        table.Count.Should().Be(1);
        table.Get(2, ColonyStampKeys.BossCalled).Should().Be(3);
    }

    [Test]
    public void DropColoniesNotIn_KeepsTheRealColoniesRowsAndReportsTheDropped()
    {
        var table = new ColonyStampTable();
        table.Set(1, "a", 1);
        table.Set(2, "a", 2);
        table.Set(5, "a", 5);
        table.Set(5, "b", 6);

        table.DropColoniesNotIn([1, 5]).Should().Be(1);

        table.Entries().Select(e => e.Colony).Distinct().Should().Equal(1, 5);
        table.DropColoniesNotIn([1, 5]).Should().Be(0, "dropping is idempotent");
    }

    [Test]
    public void Entries_AndToSaved_AreInAscendingColonyThenOrdinalKeyOrder()
    {
        var table = new ColonyStampTable();
        table.Set(9, "psychic:B", 90);
        table.Set(2, "boss:times:Toxic", 20);
        table.Set(9, "Zeta", 91); // an upper case key sorts before lower case in ordinal order
        table.Set(2, "boss:called", 21);
        table.Set(9, "psychic:A", 92);

        var (colonies, keys, values) = table.ToSaved();

        colonies.Should().Equal(2, 2, 9, 9, 9);
        keys.Should().Equal("boss:called", "boss:times:Toxic", "Zeta", "psychic:A", "psychic:B");
        values.Should().Equal(21, 20, 91, 92, 90);
        table.Entries().Select(e => (e.Colony, e.Key, e.Value)).Should().Equal(
            (2, "boss:called", 21), (2, "boss:times:Toxic", 20), (9, "Zeta", 91), (9, "psychic:A", 92), (9, "psychic:B", 90));
    }

    [Test]
    public void TheSavedForm_IsTheSameWhateverTheOrderOfInsertion()
    {
        var one = new ColonyStampTable();
        one.Set(3, "x", 1); one.Set(1, "y", 2); one.Set(3, "a", 3);
        var two = new ColonyStampTable();
        two.Set(3, "a", 3); two.Set(3, "x", 1); two.Set(1, "y", 2);

        one.ToSaved().Should().BeEquivalentTo(two.ToSaved(), o => o.WithStrictOrdering());
    }

    [Test]
    public void ARoundTrip_KeepsEveryRow()
    {
        var table = new ColonyStampTable();
        table.Set(9, "psychic:SummonAnimals", 123456);
        table.Set(2, "boss:called", -9999999);
        table.Set(2, "anomaly:biosignature", 0);
        var (colonies, keys, values) = table.ToSaved();

        var loaded = ColonyStampTable.FromSaved(colonies, keys, values);

        loaded.Entries().Select(e => (e.Colony, e.Key, e.Value)).Should().Equal(table.Entries().Select(e => (e.Colony, e.Key, e.Value)));
        loaded.ToSaved().Should().BeEquivalentTo(table.ToSaved(), o => o.WithStrictOrdering());
    }

    [Test]
    public void FromSaved_IgnoresAListOfAnotherLength_AndANullList()
    {
        ColonyStampTable.FromSaved([1, 2], ["a"], [1, 2]).Count.Should().Be(0);
        ColonyStampTable.FromSaved([1], ["a"], [1, 2]).Count.Should().Be(0);
        ColonyStampTable.FromSaved(null, ["a"], [1]).Count.Should().Be(0);
        ColonyStampTable.FromSaved([1], null, [1]).Count.Should().Be(0);
        ColonyStampTable.FromSaved([1], ["a"], null).Count.Should().Be(0);
    }

    [Test]
    public void FromSaved_SkipsARowWithNoKey_AndTheLaterRowOfTheSameKeyWins()
    {
        var table = ColonyStampTable.FromSaved([1, 1, 1], [null!, "", "a"], [1, 2, 3]);
        table.Count.Should().Be(1);
        ColonyStampTable.FromSaved([1, 1], ["a", "a"], [1, 2]).Get(1, "a").Should().Be(2);
    }

    [Test]
    public void TheKeys_AreTheNamesTheItemsUse()
    {
        ColonyStampKeys.Psychic("SummonAnimals").Should().Be("psychic:SummonAnimals");
        ColonyStampKeys.BossCalled.Should().Be("boss:called");
        ColonyStampKeys.BossTimes("DiabolusBossgroup").Should().Be("boss:times:DiabolusBossgroup");
        ColonyStampKeys.AnomalyBiosignature.Should().Be("anomaly:biosignature");
        ColonyStampKeys.PsychicPrefix.Should().Be("psychic:");
        ColonyStampKeys.BossTimesPrefix.Should().Be("boss:times:");
    }

    // ---- the wiring of the save node ----

    [Test]
    public void TheWorldComp_SavesTheTableAfterThePawnClaims()
    {
        var statements = ClientSource.Method(WorldComp, "MultiplayerWorldComp", "ExposeData").Body!.Statements.Select(Squash).ToList();
        var claims = statements.IndexOf("pawnClaims.Expose();");
        var stamps = statements.IndexOf("colonyStamps.Expose();");

        claims.Should().BeGreaterThanOrEqualTo(0);
        stamps.Should().BeGreaterThan(claims);

        var field = ClientSource.Root(WorldComp).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Select(Squash).Single(f => f.Contains("colonyStamps="));
        field.Should().Be("publicColonyStampCompcolonyStamps=new();");
    }

    [Test]
    public void TheComp_SavesThreeParallelListsOnlyWhileSavingAndLoadingVars()
    {
        var expose = Squash(ClientSource.Method(CompFile, "ColonyStampComp", "Expose"));
        expose.Should().Contain("Scribe.mode!=LoadSaveMode.Saving&&Scribe.mode!=LoadSaveMode.LoadingVars");
        expose.Should().Contain("Scribe_Collections.Look(refcolonies,\"colonyStampColonies\",LookMode.Value);");
        expose.Should().Contain("Scribe_Collections.Look(refkeys,\"colonyStampKeys\",LookMode.Value);");
        expose.Should().Contain("Scribe_Collections.Look(refvalues,\"colonyStampValues\",LookMode.Value);");
        expose.Should().Contain("ColonyStampTable.FromSaved(colonies,keys,values)");
        expose.Should().Contain("Table.ToSaved()");
        expose.IndexOf("Scribe.mode==LoadSaveMode.Saving", StringComparison.Ordinal)
            .Should().BeLessThan(expose.IndexOf("Scribe_Collections.Look(refcolonies", StringComparison.Ordinal), "saving fills the lists first");
    }

    [Test]
    public void TheStaticAccess_ReadsTheWorldCompThroughTheNullSafeGame()
    {
        var access = Squash(ClientSource.Root(CompFile).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "ColonyStamps"));
        access.Should().Contain("Multiplayer.game?.worldComp");
        access.Should().NotContain("Multiplayer.WorldComp", "that read throws while the game is null");
        access.Should().NotContain("Faction.OfPlayer").And.NotContain("RealPlayerFaction").And.NotContain("Find.CurrentMap");
    }
}

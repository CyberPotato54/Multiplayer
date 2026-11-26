using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// OD2-QUEST-1 (design 4.13): the important quest gate (the grav engine quest, MechanoidSignal) counts a quest only for
/// its own colony. Factions: A 16, the spectator 17, B 18. The wiring tests read the client's prefix through its syntax.
/// </summary>
[TestFixture]
public class QuestGatingTest
{
    private static readonly int[] Real = [16, 18];

    // ---- The rule ----

    [Test]
    public void ColonyOf_TheRecordWins()
    {
        Assert.That(QuestGatingRule.ColonyOf(18, new int?[] { 16 }, new int?[] { 16 }, Real), Is.EqualTo(18));
    }

    [Test]
    public void ColonyOf_ARecordOutsideTheRealSet_IsSkipped()
    {
        Assert.That(QuestGatingRule.ColonyOf(17, new int?[] { 16 }, new int?[0], Real), Is.EqualTo(16));
    }

    [Test]
    public void ColonyOf_NoRecord_TheFirstRealMapParentOwner()
    {
        Assert.That(QuestGatingRule.ColonyOf(null, new int?[] { null, 17, 18, 16 }, new int?[0], Real), Is.EqualTo(18));
    }

    // MechanoidSignal before 5707: no record, no map parent, its spawn parts aim through a colonist of the colony.
    [Test]
    public void ColonyOf_NoRecordNoMapParent_TheSpawnPawnsFaction()
    {
        Assert.That(QuestGatingRule.ColonyOf(null, new int?[0], new int?[] { null, 17, 16 }, Real), Is.EqualTo(16));
    }

    [Test]
    public void ColonyOf_NothingFound_CountsForNobody()
    {
        Assert.That(QuestGatingRule.ColonyOf(null, new int?[] { null }, new int?[] { 17 }, Real), Is.Null);
    }

    [Test]
    public void BeenGivenTo_OnlyTheSameColony()
    {
        Assert.That(QuestGatingRule.BeenGivenTo(18, new int?[] { 16 }), Is.False);
        Assert.That(QuestGatingRule.BeenGivenTo(16, new int?[] { 16 }), Is.True);
        Assert.That(QuestGatingRule.BeenGivenTo(18, new int?[] { 16, 18 }), Is.True);
    }

    [Test]
    public void BeenGivenTo_AnUnattributedQuest_BlocksNobody()
    {
        Assert.That(QuestGatingRule.BeenGivenTo(16, new int?[] { null }), Is.False);
    }

    [Test]
    public void BeenGivenTo_NoQuest_False()
    {
        Assert.That(QuestGatingRule.BeenGivenTo(16, new int?[0]), Is.False);
    }

    // ---- Wiring of the client prefix (syntax) ----

    private const string GatingFile = "Factions/QuestGating.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static MethodDeclarationSyntax GatePrefix() => ClientSource.Method(GatingFile, "ImportantQuestPerColony", "Prefix");

    [Test]
    public void ThePrefix_TargetsTheBeenGivenQuestGetter()
    {
        var patchClass = ClientSource.Root(GatingFile).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "ImportantQuestPerColony");
        var attributes = patchClass.AttributeLists.SelectMany(l => l.Attributes).Select(a => Squash(a.ToString())).ToList();

        Assert.That(attributes, Is.EqualTo(new[]
        {
            "HarmonyPatch(typeof(StorytellerComp_ImportantQuest),nameof(StorytellerComp_ImportantQuest.BeenGivenQuest),MethodType.Getter)",
        }));
    }

    [Test]
    public void ThePrefix_IsVanillaOutsideAColonysMapTick()
    {
        var body = Squash(GatePrefix().ToString());
        var firstResult = body.IndexOf("__result=", StringComparison.Ordinal);
        Assert.That(firstResult, Is.GreaterThan(0));
        var guards = body[..firstResult];

        Assert.That(guards, Does.Contain("Multiplayer.Client==null"));
        Assert.That(guards, Does.Contain("multifaction:true"));
        Assert.That(guards, Does.Contain("Multiplayer.MapContext"));
        Assert.That(guards, Does.Contain("MapRouting.OwnerOf("));
        Assert.That(Regex.Matches(guards, "returntrue;").Count, Is.EqualTo(3));
        Assert.That(body, Does.EndWith("returnfalse;}"));
    }

    [Test]
    public void ThePrefix_AsksTheRuleWithEachQuestsColony()
    {
        var calls = ClientSource.Calls(GatePrefix());

        Assert.That(calls, Does.Contain("QuestGatingRule.BeenGivenTo"));
        Assert.That(Squash(GatePrefix().ToString()), Does.Contain("QuestOwners.ColonyOf"));
    }

    [Test]
    public void ThePrefix_ReadsNoLocalState()
    {
        var text = GatePrefix().ToString();

        foreach (var local in new[] { "OfPlayer", "RealPlayerFaction", "CurrentMap", "IsPlayerHome", "Prefs" })
            Assert.That(text, Does.Not.Contain(local), local);
    }

    [Test]
    public void TheGetter_IsMarkedNoInlining()
    {
        var prepare = ClientSource.Method(GatingFile, "ImportantQuestPerColony", "Prepare");

        Assert.That(ClientSource.Calls(prepare), Is.EqualTo(new[] { "MpUtil.MarkNoInlining" }));
    }
}

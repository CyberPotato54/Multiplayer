using System.Text.RegularExpressions;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// G5: the quest part types a hand-off may move. The sets come from an audit of the game decompile; these tests pin
/// the rules the hand-off relies on.
/// </summary>
[TestFixture]
public class QuestPartKindsTest
{
    private const string Drop = "RimWorld.QuestPart_DropPods";
    private const string Arrive = "RimWorld.QuestPart_PawnsArrive";

    private static IEnumerable<string> All() =>
        QuestPartKinds.Plain.Concat(QuestPartKinds.Retargetable).Concat(QuestPartKinds.NpcFaction)
            .Concat(QuestPartKinds.Refused);

    [Test]
    public void NoNameIsInTwoSets()
    {
        var all = All().ToList();
        Assert.That(all.Distinct().Count(), Is.EqualTo(all.Count),
            "duplicates: " + string.Join(", ", all.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key)));
    }

    [Test]
    public void TheTwoRetargetableTypesAreOnlyRetargetable()
    {
        Assert.That(QuestPartKinds.Retargetable, Is.EquivalentTo(new[] { Drop, Arrive, "RimWorld.QuestPart_JoinPlayer" }));
        Assert.That(QuestPartKinds.Plain, Does.Not.Contain(Drop).And.Not.Contain(Arrive));
        Assert.That(QuestPartKinds.NpcFaction, Does.Not.Contain(Drop).And.Not.Contain(Arrive));
        Assert.That(QuestPartKinds.Refused, Does.Not.Contain(Drop).And.Not.Contain(Arrive));
        Assert.That(QuestPartKinds.KindOf(Drop), Is.EqualTo(PartKind.Retargetable));
        Assert.That(QuestPartKinds.KindOf(Arrive), Is.EqualTo(PartKind.Retargetable));
    }

    [Test]
    public void EveryCheckedMapPartExceptTheTwoIsNeitherPlainNorRetargetable()
    {
        var text = File.ReadAllText(ClientSource.File("AsyncTime/MultiplayerAsyncQuest.cs"));
        var names = Regex.Matches(text, @"typeof\((QuestPart_\w+)\)").Select(m => m.Groups[1].Value).Distinct().ToList();

        Assert.That(names.Count, Is.EqualTo(17));
        foreach (var name in names.Where(n => n != "QuestPart_DropPods" && n != "QuestPart_PawnsArrive" && n != "QuestPart_JoinPlayer"))
        {
            Assert.That(QuestPartKinds.Plain.Any(p => p.EndsWith("." + name)), Is.False, name);
            Assert.That(QuestPartKinds.Retargetable.Any(p => p.EndsWith("." + name)), Is.False, name);
            Assert.That(QuestPartKinds.KindOf("RimWorld." + name), Is.EqualTo(PartKind.Refused), name);
        }
    }

    [Test]
    public void SpawnAndRaidPartsAreRefused()
    {
        Assert.That(QuestPartKinds.Refused, Does.Contain("RimWorld.QuestPart_SpawnThing"));
        Assert.That(QuestPartKinds.Refused, Does.Contain("RimWorld.QuestPart_RandomRaid"));
        Assert.That(QuestPartKinds.KindOf("RimWorld.QuestPart_SpawnThing"), Is.EqualTo(PartKind.Refused));
        Assert.That(QuestPartKinds.KindOf("RimWorld.QuestPart_RandomRaid"), Is.EqualTo(PartKind.Refused));
    }

    [Test]
    public void TheActivableFamilyAndChildQuestMakersAreRefused()
    {
        foreach (var name in new[]
                 {
                     "RimWorld.QuestPart_PassActivable", "RimWorld.QuestPart_SubquestGenerator_Gravcores",
                     "RimWorld.QuestPart_ThreatsGenerator", "RimWorld.QuestPart_MoodBelow",
                 })
            Assert.That(QuestPartKinds.KindOf(name), Is.EqualTo(PartKind.Refused), name);
    }

    [Test]
    public void TheNamedPlainTypesArePlain()
    {
        foreach (var name in new[]
                 {
                     "RimWorld.QuestPart_Pass", "RimWorld.QuestPart_PassAll",
                     "RimWorld.QuestPart_QuestEnd", "RimWorld.QuestPart_Choice", "RimWorld.QuestPart_GiveTechprints",
                     "RimWorld.QuestPart_Log", "RimWorld.QuestPart_RequirementsToAcceptResearch",
                     "RimWorld.QuestPart_Filter_Success", "RimWorld.QuestPart_Filter_AcceptedAfterTicks",
                 })
            Assert.That(QuestPartKinds.KindOf(name), Is.EqualTo(PartKind.Plain), name);
    }

    [Test]
    public void ThePartsThatNeedAFactionNameAreNpcFactionOnly()
    {
        Assert.That(QuestPartKinds.KindOf("RimWorld.QuestPart_FactionGoodwillChange"), Is.EqualTo(PartKind.NpcFaction));
        Assert.That(QuestPartKinds.Plain, Does.Not.Contain("RimWorld.QuestPart_FactionGoodwillChange"));
    }

    [Test]
    public void TheUnstartedTimerPartsAreOfThePendingKind()
    {
        foreach (var name in new[]
                 {
                     "RimWorld.QuestPart_Delay", "RimWorld.QuestPart_DelayRandom", "RimWorld.QuestPart_WorldObjectTimeout",
                     "RimWorld.QuestPart_DescriptionPart", "RimWorld.QuestPart_InspectString",
                 })
            Assert.That(QuestPartKinds.KindOf(name), Is.EqualTo(PartKind.PendingActivable), name);
    }

    [Test]
    public void TheSiteAndLetterPartsAreOfTheFreeTargetsKind()
    {
        foreach (var name in new[]
                 {
                     "RimWorld.QuestPart_SpawnWorldObject", "RimWorld.QuestPart_DestroyWorldObject",
                     "RimWorld.QuestPart_Letter", "RimWorld.QuestPart_Message",
                 })
            Assert.That(QuestPartKinds.KindOf(name), Is.EqualTo(PartKind.FreeTargets), name);
    }

    [Test]
    public void TheJoinerPartsAreRetargetableOrMapParentOnly_AndThePawnFiltersFreeTargets()
    {
        Assert.That(QuestPartKinds.KindOf("RimWorld.QuestPart_JoinPlayer"), Is.EqualTo(PartKind.Retargetable));
        Assert.That(QuestPartKinds.KindOf("RimWorld.QuestPart_RequirementsToAcceptPlanetLayer"),
            Is.EqualTo(PartKind.MapParentOnly));
        foreach (var name in new[]
                 {
                     "AnyPawn", "AnyPawnAlive", "AnyPawnHasHediff", "AnyPawnInCombatShape", "AnyPawnPlayerControlled",
                     "AnyPawnUnhealthy", "AllPawnsDespawned", "AllPawnsDestroyed", "AllPawnsDowned", "PawnDestroyed",
                 })
            Assert.That(QuestPartKinds.KindOf("RimWorld.QuestPart_Filter_" + name), Is.EqualTo(PartKind.FreeTargets), name);
    }

    [Test]
    public void AMessageIsNotPlain_ItHoldsLookTargets()
    {
        Assert.That(QuestPartKinds.Plain, Does.Not.Contain("RimWorld.QuestPart_Message"));
        Assert.That(QuestPartKinds.KindOf("RimWorld.QuestPart_Message"), Is.Not.EqualTo(PartKind.Plain));
    }

    [Test]
    public void AnUnknownTypeIsRefused()
    {
        Assert.That(QuestPartKinds.KindOf("SomeMod.QuestPart_Unknown"), Is.EqualTo(PartKind.Refused));
        Assert.That(QuestPartKinds.KindOf(""), Is.EqualTo(PartKind.Refused));
    }

    [Test]
    public void EveryNameIsAFullTypeName()
    {
        foreach (var name in All())
            Assert.That(name, Does.Match(@"^RimWorld(\.QuestGen)?\.QuestPart\w*$"), name);
    }
}

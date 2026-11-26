using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class QuestColonyRuleTest
{
    // Real player factions 16 and 18. 17 is the spectator, 30 a faction that is no player.
    private static readonly int[] Real = [16, 18];

    private static QuestFacts Quest(int id, int? parent = null, int? owner = null, int? accepter = null,
        params TargetFacts[] lookTargets) => new(id, parent, owner, accepter, lookTargets);

    private static TargetFacts Pawn(int? faction) => new(TargetKind.Pawn, faction);
    private static TargetFacts Thing(int? faction) => new(TargetKind.Thing, faction);

    private static int? Colony(QuestFacts quest, params QuestFacts[] others)
    {
        var byId = new Dictionary<int, QuestFacts> { [quest.Id] = quest };
        foreach (var q in others)
            byId[q.Id] = q;
        return ArchiveRouteRule.ColonyOfQuest(quest, id => byId.TryGetValue(id, out var q) ? q : null, Real);
    }

    // q1's parent is q2, q2's parent q3 and so on; q{last} has the owner record.
    private static QuestFacts[] Chain(int length, int owner)
    {
        var quests = new QuestFacts[length];
        for (var i = 1; i <= length; i++)
            quests[i - 1] = Quest(i, i < length ? i + 1 : null, i == length ? owner : null);
        return quests;
    }

    [Test]
    public void OwnerRecord_WinsOverTheAccepter() => Assert.That(Colony(Quest(1, owner: 16, accepter: 18)), Is.EqualTo(16));

    [Test]
    public void AParentsOwnerRecord_IsFound()
    {
        var chain = Chain(5, 18);
        Assert.That(Colony(chain[0], chain), Is.EqualTo(18));
    }

    [Test]
    public void AParentsOwnerRecord_WinsOverTheQuestsAccepter() =>
        Assert.That(Colony(Quest(1, parent: 2, accepter: 16), Quest(2, owner: 18)), Is.EqualTo(18));

    [Test]
    public void AnOwnerSixQuestsUp_IsNotRead()
    {
        var chain = Chain(6, 18);
        Assert.That(Colony(chain[0], chain), Is.Null);
    }

    [Test]
    public void ACycle_Stops()
    {
        Assert.That(Colony(Quest(1, parent: 2), Quest(2, parent: 1)), Is.Null);
        Assert.That(Colony(Quest(1, parent: 1)), Is.Null);
    }

    [Test]
    public void ACycle_StillReadsTheParentsAccepter() =>
        Assert.That(Colony(Quest(1, parent: 2), Quest(2, parent: 1, accepter: 18)), Is.EqualTo(18));

    [Test]
    public void ANonPlayerOrSpectatorOwner_IsSkipped() =>
        Assert.That(Colony(Quest(1, parent: 2, owner: 17), Quest(2, owner: 30), Quest(3)), Is.Null);

    [Test]
    public void TheAccepter_WhenReal()
    {
        Assert.That(Colony(Quest(1, accepter: 16)), Is.EqualTo(16));
        Assert.That(Colony(Quest(1, accepter: 17, lookTargets: [Pawn(18)])), Is.EqualTo(18));
    }

    [Test]
    public void TheFirstColonyAmongTheLookTargets() =>
        Assert.That(Colony(Quest(1, lookTargets: [Thing(30), Pawn(18), Pawn(16)])), Is.EqualTo(18));

    [Test]
    public void TheParentsAccepter_AfterTheQuestsOwnSteps()
    {
        Assert.That(Colony(Quest(1, parent: 2), Quest(2, accepter: 16)), Is.EqualTo(16));
        Assert.That(Colony(Quest(1, parent: 2, lookTargets: [Pawn(18)]), Quest(2, accepter: 16)), Is.EqualTo(18));
    }

    [Test]
    public void TheParentsLookTargets_AfterItsAccepter()
    {
        Assert.That(Colony(Quest(1, parent: 2), Quest(2, lookTargets: [Pawn(18)])), Is.EqualTo(18));
        Assert.That(Colony(Quest(1, parent: 2), Quest(2, accepter: 16, lookTargets: [Pawn(18)])), Is.EqualTo(16));
    }

    [Test]
    public void TheGrandparentsAccepter_IsNotRead() =>
        Assert.That(Colony(Quest(1, parent: 2), Quest(2, parent: 3), Quest(3, accepter: 16, lookTargets: [Pawn(18)])),
            Is.Null);

    [Test]
    public void AMissingParent_IsNone() => Assert.That(Colony(Quest(1, parent: 9)), Is.Null);

    [Test]
    public void Nothing_IsNone() => Assert.That(Colony(Quest(1)), Is.Null);
}

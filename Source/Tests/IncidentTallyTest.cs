using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class IncidentTallyTest
{
    private static IncidentKey Key(string def = "RaidEnemy", IncidentStage stage = IncidentStage.Executed,
        IncidentTargetKind target = IncidentTargetKind.Map, OwnerRelation relation = OwnerRelation.OtherPlayer,
        IncidentContext context = IncidentContext.Tick) => new(stage, def, target, relation, context);

    [Test]
    public void NewKey_ReturnsOneLogLine_AndCountsRepeatsSilently()
    {
        var tally = new IncidentTally();

        Assert.That(tally.Count(Key(), "Alice's faction", "Bob's faction", timerTick: 100),
            Is.EqualTo("Incident RaidEnemy on a map of Alice's faction ran as Bob's faction (tick)."));
        Assert.That(tally.Count(Key(), "Alice's faction", "Bob's faction", timerTick: 250), Is.Null);

        var row = tally.Rows.Single();
        Assert.That(row.Count, Is.EqualTo(2));
        Assert.That(row.FirstTimerTick, Is.EqualTo(100));
    }

    [TestCase(IncidentStage.Queued, IncidentTargetKind.Caravan, IncidentContext.Command,
        "Incident X on a caravan of A queued as B (command).")]
    [TestCase(IncidentStage.Tried, IncidentTargetKind.World, IncidentContext.Tick,
        "Incident X on the world tried as B (tick).")]
    [TestCase(IncidentStage.Executed, IncidentTargetKind.None, IncidentContext.Other,
        "Incident X with no target ran as B (other).")]
    public void LogLine_NamesStageTargetAndContext(IncidentStage stage, IncidentTargetKind target,
        IncidentContext context, string expected) =>
        Assert.That(IncidentTally.LogLine(Key("X", stage, target, OwnerRelation.NoOwner, context), "A", "B"),
            Is.EqualTo(expected));

    [Test]
    public void LogLine_WithoutNames_SaysNobodyAndAnUnnamedFaction() =>
        Assert.That(IncidentTally.LogLine(Key(), null, null),
            Is.EqualTo("Incident RaidEnemy on a map of nobody ran as an unnamed faction (tick)."));

    [Test]
    public void NullNames_PrintAsNobodyAndAnUnnamedFaction()
    {
        var tally = new IncidentTally();
        Assert.That(tally.CountStorytellerTick(3, 12, null, 5),
            Is.EqualTo("Storyteller of an unnamed faction ticked on map 3."));
        tally.Count(Key(), null, null, 7);

        var lines = tally.Format().Split('\n');
        Assert.That(lines, Does.Contain("Executed\tRaidEnemy\tMap\tOtherPlayer\tTick\t1\t7\tnobody\tan unnamed faction"));
        Assert.That(lines, Does.Contain("map 3\tan unnamed faction\t1\t5"));
    }

    [TestCase(null, 12, 9, ExpectedResult = OwnerRelation.NoOwner)]
    [TestCase(12, 9, 9, ExpectedResult = OwnerRelation.Spectator)]
    [TestCase(12, 12, 9, ExpectedResult = OwnerRelation.Own)]
    [TestCase(12, 14, 9, ExpectedResult = OwnerRelation.OtherPlayer)]
    public OwnerRelation RelationOf(int? ownerId, int contextId, int spectatorId) =>
        IncidentTally.RelationOf(ownerId, contextId, spectatorId);

    [TestCase(true, true, ExpectedResult = IncidentContext.Command)]
    [TestCase(true, false, ExpectedResult = IncidentContext.Command)]
    [TestCase(false, true, ExpectedResult = IncidentContext.Tick)]
    [TestCase(false, false, ExpectedResult = IncidentContext.Other)]
    public IncidentContext KindOf(bool executingCmds, bool ticking) =>
        IncidentTally.KindOf(executingCmds, ticking);

    [TestCase(3, true, ExpectedResult = 3)]
    [TestCase(0, false, ExpectedResult = 0)]
    [TestCase(null, true, ExpectedResult = IncidentTally.WorldTickable)]
    [TestCase(null, false, ExpectedResult = IncidentTally.OtherTickable)]
    public int TickableOf(int? tickingMapId, bool tickingWorld) =>
        IncidentTally.TickableOf(tickingMapId, tickingWorld);

    [Test]
    public void EachPartOfTheKey_MakesItsOwnRow()
    {
        var tally = new IncidentTally();
        tally.Count(Key(), "A", "B", 1);
        tally.Count(Key(stage: IncidentStage.Tried), "A", "B", 1);
        tally.Count(Key(relation: OwnerRelation.Own), "A", "A", 1);
        tally.Count(Key(context: IncidentContext.Command), "A", "B", 1);
        tally.Count(Key(target: IncidentTargetKind.Caravan), "A", "B", 1);
        tally.Count(Key(def: "RaidFriendly"), "A", "B", 1);

        Assert.That(tally.Rows, Has.Count.EqualTo(6));
    }

    [Test]
    public void Cap_ListsAtMostMaxRows_AndSaysSoOnce()
    {
        var tally = new IncidentTally();
        for (var i = 0; i < IncidentTally.MaxRows; i++)
            Assert.That(tally.Count(Key($"Def{i}"), "A", "B", i), Is.Not.Null);

        Assert.That(tally.Count(Key("OneTooMany"), "A", "B", 999),
            Is.EqualTo("Incident tally is full (200 rows). New kinds of incidents are no longer listed."));
        Assert.That(tally.Count(Key("TwoTooMany"), "A", "B", 999), Is.Null);
        Assert.That(tally.Count(Key("Def0"), "A", "B", 999), Is.Null);

        Assert.That(tally.Rows, Has.Count.EqualTo(IncidentTally.MaxRows));
        Assert.That(tally.Rows.Single(r => r.Key.Def == "Def0").Count, Is.EqualTo(2));
        Assert.That(tally.DroppedCount, Is.EqualTo(2));
    }

    [Test]
    public void StorytellerTicks_OneRowPerTickableAndFaction()
    {
        var tally = new IncidentTally();

        Assert.That(tally.CountStorytellerTick(3, 12, "Alice's faction", 5),
            Is.EqualTo("Storyteller of Alice's faction ticked on map 3."));
        Assert.That(tally.CountStorytellerTick(3, 12, "Alice's faction", 6), Is.Null);
        Assert.That(tally.CountStorytellerTick(IncidentTally.WorldTickable, 12, "Alice's faction", 6),
            Is.EqualTo("Storyteller of Alice's faction ticked on the world."));
        Assert.That(tally.CountStorytellerTick(IncidentTally.OtherTickable, 14, "Bob's faction", 7),
            Is.EqualTo("Storyteller of Bob's faction ticked elsewhere."));

        Assert.That(tally.StorytellerRows, Has.Count.EqualTo(3));
        Assert.That(tally.StorytellerRows.Single(r => r.MapId == 3).Count, Is.EqualTo(2));
    }

    [Test]
    public void Clear_EmptiesEverything_AndOldKeysAreNewAgain()
    {
        var tally = new IncidentTally();
        tally.Count(Key(), "A", "B", 1);
        tally.CountStorytellerTick(3, 12, "A", 1);

        tally.Clear();

        Assert.That(tally.Rows, Is.Empty);
        Assert.That(tally.StorytellerRows, Is.Empty);
        Assert.That(tally.DroppedCount, Is.EqualTo(0));
        Assert.That(tally.Count(Key(), "A", "B", 2), Is.Not.Null);
    }

    [Test]
    public void Clear_GivesTheFullNoticeAgain()
    {
        const string full = "Incident tally is full (200 rows). New kinds of incidents are no longer listed.";
        var tally = new IncidentTally();
        for (var i = 0; i < IncidentTally.MaxRows; i++)
            tally.Count(Key($"Def{i}"), "A", "B", i);
        Assert.That(tally.Count(Key("OneTooMany"), "A", "B", 999), Is.EqualTo(full));
        Assert.That(tally.Count(Key("TwoTooMany"), "A", "B", 999), Is.Null);

        tally.Clear();

        for (var i = 0; i < IncidentTally.MaxRows; i++)
            tally.Count(Key($"Def{i}"), "A", "B", i);
        Assert.That(tally.Count(Key("OneTooMany"), "A", "B", 999), Is.EqualTo(full));
    }

    [Test]
    public void StorytellerCap_ListsAtMostMaxStorytellerRows_AndDropsNewPairsSilently()
    {
        var tally = new IncidentTally();
        for (var i = 0; i < IncidentTally.MaxStorytellerRows; i++)
            Assert.That(tally.CountStorytellerTick(i, 12, "A", i), Is.Not.Null);

        Assert.That(tally.CountStorytellerTick(IncidentTally.MaxStorytellerRows, 12, "A", 999), Is.Null);
        Assert.That(tally.StorytellerRows, Has.Count.EqualTo(IncidentTally.MaxStorytellerRows));
        Assert.That(tally.StorytellerRows.Any(r => r.MapId == IncidentTally.MaxStorytellerRows), Is.False);

        Assert.That(tally.CountStorytellerTick(0, 12, "A", 999), Is.Null);
        Assert.That(tally.StorytellerRows.Single(r => r.MapId == 0).Count, Is.EqualTo(2));
    }

    [Test]
    public void Format_LabelsOtherTickableAsElsewhere()
    {
        var tally = new IncidentTally();
        tally.CountStorytellerTick(IncidentTally.OtherTickable, 14, "Bob's faction", 7);

        Assert.That(tally.Format().Split('\n'), Does.Contain("elsewhere\tBob's faction\t1\t7"));
    }

    [Test]
    public void Format_IsSortedTabSeparatedText()
    {
        var tally = new IncidentTally();
        tally.Count(Key("ZebraMigration"), "A", "B", 7);
        tally.Count(Key("Aurora", IncidentStage.Queued, relation: OwnerRelation.Own), "A", "A", 3);
        tally.CountStorytellerTick(3, 12, "A", 4);
        tally.CountStorytellerTick(IncidentTally.WorldTickable, 12, "A", 4);

        Assert.That(tally.Format().Split('\n'), Is.EqualTo(new[]
        {
            "stage\tdef\ttarget\trelation\tcontext\tcount\tfirstTick\towner\tcontextFaction",
            "Queued\tAurora\tMap\tOwn\tTick\t1\t3\tA\tA",
            "Executed\tZebraMigration\tMap\tOtherPlayer\tTick\t1\t7\tA\tB",
            "dropped\t0",
            "tickable\tfaction\tcount\tfirstTick",
            "world\tA\t1\t4",
            "map 3\tA\t1\t4",
        }));
    }
}

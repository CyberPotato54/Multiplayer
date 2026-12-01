using Multiplayer.Common.Social;

namespace Tests;

[TestFixture]
public class ReportGateTest
{
    private long now;
    private ReportGate gate = null!;

    [SetUp]
    public void SetUp()
    {
        now = 10_000;
        gate = new ReportGate(() => now);
    }

    private ReportVerdict Raid(int colony, int tick) => gate.Report(colony, ColonyReportKind.Raid, tick);

    [Test]
    public void ANewKey_IsAnnounced_AndTheSameKeyAgainIsADuplicate()
    {
        Assert.That(Raid(1, 500), Is.EqualTo(ReportVerdict.Announce));
        Assert.That(Raid(1, 500), Is.EqualTo(ReportVerdict.Duplicate));
    }

    [Test]
    public void TheKeyHoldsTheKind_AndTheTick()
    {
        Assert.That(Raid(1, 500), Is.EqualTo(ReportVerdict.Announce));
        Assert.That(gate.Report(1, ColonyReportKind.Siege, 500), Is.EqualTo(ReportVerdict.Counted), "another kind, inside 300 s");
        Assert.That(Raid(1, 501), Is.EqualTo(ReportVerdict.Counted), "another tick, inside 300 s");
    }

    [Test]
    public void TheColonyLimit_Is300Seconds_ProvedAtTheEdge()
    {
        Assert.That(Raid(1, 1), Is.EqualTo(ReportVerdict.Announce));
        now += 299;
        Assert.That(Raid(1, 2), Is.EqualTo(ReportVerdict.Counted));
        now += 1;
        Assert.That(Raid(1, 3), Is.EqualTo(ReportVerdict.Announce), "300 s after the announced call");
    }

    [Test]
    public void ACountedButNotAnnouncedReport_DoesNotRestartTheGap()
    {
        Raid(1, 1);
        now += 200;
        Assert.That(Raid(1, 2), Is.EqualTo(ReportVerdict.Counted));
        now += 100;
        Assert.That(Raid(1, 3), Is.EqualTo(ReportVerdict.Announce), "300 s after the first announced call");
    }

    [Test]
    public void TheFourthCallInAnHour_IsNotAnnounced_AndTheHourSlidesOff()
    {
        Assert.That(Raid(1, 1), Is.EqualTo(ReportVerdict.Announce)); // t 0
        now += 300;
        Assert.That(Raid(1, 2), Is.EqualTo(ReportVerdict.Announce)); // t 300
        now += 300;
        Assert.That(Raid(1, 3), Is.EqualTo(ReportVerdict.Announce)); // t 600
        now += 300;
        Assert.That(Raid(1, 4), Is.EqualTo(ReportVerdict.Counted), "the 4th in an hour");
        now += 2699; // t 3599: the first call is still inside the hour
        Assert.That(Raid(1, 5), Is.EqualTo(ReportVerdict.Counted));
        now += 1; // t 3600: the first call slides off
        Assert.That(Raid(1, 6), Is.EqualTo(ReportVerdict.Announce));
    }

    [Test]
    public void TheWorldLimit_IsEightAnHour_AndColoniesDoNotShareTheColonyLimit()
    {
        for (var colony = 1; colony <= 8; colony++)
            Assert.That(Raid(colony, 1), Is.EqualTo(ReportVerdict.Announce), "colony " + colony);

        Assert.That(Raid(9, 1), Is.EqualTo(ReportVerdict.Counted), "the 9th in the world");
        now += 3600;
        Assert.That(Raid(9, 2), Is.EqualTo(ReportVerdict.Announce), "the hour slid off");
    }

    [Test]
    public void TwoColonies_ShareNoColonyGap()
    {
        Assert.That(Raid(1, 7), Is.EqualTo(ReportVerdict.Announce));
        Assert.That(Raid(2, 7), Is.EqualTo(ReportVerdict.Announce), "the same key, another colony");
    }

    [Test]
    public void TheKeySetOfAColony_IsCappedAt200_AndDropsTheOldest()
    {
        for (var tick = 0; tick < ReportGate.KeysPerColony; tick++)
        {
            Raid(1, tick);
            now += 200; // 18 new keys an hour, inside the hourly limit
        }

        Assert.That(Raid(1, 0), Is.EqualTo(ReportVerdict.Duplicate), "still held");
        Assert.That(Raid(1, ReportGate.KeysPerColony), Is.Not.EqualTo(ReportVerdict.Duplicate), "the 201st key evicts tick 0");
        Assert.That(Raid(1, 1), Is.EqualTo(ReportVerdict.Duplicate), "tick 1 is still held");
        Assert.That(Raid(1, 0), Is.Not.EqualTo(ReportVerdict.Duplicate), "tick 0 was dropped, so it counts again");
    }

    [Test]
    public void ANewKeyFlood_IsCappedPerColonyPerHour_AndDoesNotInflateTheWeek()
    {
        for (var tick = 0; tick < 100; tick++) Raid(1, tick);

        Assert.That(gate.TakeWeek().Threats(1), Is.EqualTo(ReportGate.NewKeysPerHour));
        Assert.That(Raid(1, 5000), Is.EqualTo(ReportVerdict.Duplicate), "over the limit: dropped");

        now += 3600;
        Assert.That(Raid(1, 5001), Is.EqualTo(ReportVerdict.Announce), "the hour slid off");
        Assert.That(gate.TakeWeek().Threats(1), Is.EqualTo(1));
    }

    [Test]
    public void TheFloodOfOneColony_DoesNotTouchAnother()
    {
        for (var tick = 0; tick < 100; tick++) Raid(1, tick);
        Assert.That(Raid(2, 1), Is.EqualTo(ReportVerdict.Announce));
    }

    [Test]
    public void ATypedCall_FollowsTheLimits_AndIsNeverCounted()
    {
        Assert.That(gate.Report(1, ColonyReportKind.Other, null), Is.EqualTo(ReportVerdict.Announce));
        Assert.That(gate.Report(1, ColonyReportKind.Other, null), Is.EqualTo(ReportVerdict.Duplicate), "inside 300 s");
        Assert.That(Raid(1, 5), Is.EqualTo(ReportVerdict.Counted), "an automatic call after a typed one is limited too");

        var week = gate.TakeWeek();
        Assert.That(week.Threats(1), Is.EqualTo(1), "only the automatic call counts");
    }

    [Test]
    public void ATypedCall_IsNotADuplicateOfItself_WhenTheLimitIsFree()
    {
        Assert.That(gate.Report(1, ColonyReportKind.Other, null), Is.EqualTo(ReportVerdict.Announce));
        now += 300;
        Assert.That(gate.Report(1, ColonyReportKind.Other, null), Is.EqualTo(ReportVerdict.Announce));
    }

    [Test]
    public void ADeath_IsCounted_NeverAnnounced_AndDeduped()
    {
        Assert.That(gate.Report(1, ColonyReportKind.Death, 500), Is.EqualTo(ReportVerdict.Counted));
        Assert.That(gate.Report(1, ColonyReportKind.Death, 500), Is.EqualTo(ReportVerdict.Duplicate));
        Assert.That(gate.Report(1, ColonyReportKind.Death, 501), Is.EqualTo(ReportVerdict.Counted));
        Assert.That(Raid(1, 500), Is.EqualTo(ReportVerdict.Announce), "a death does not use the distress limits");
        Assert.That(gate.TakeWeek().Fallen(1), Is.EqualTo(2));
    }

    [Test]
    public void TheWeeklyCounters_CountEveryNewKey_ByKind_AndResetOnTake()
    {
        Raid(1, 1);
        gate.Report(1, ColonyReportKind.Raid, 2);
        gate.Report(1, ColonyReportKind.Siege, 3);
        Raid(1, 1); // duplicate: not counted
        gate.Report(2, ColonyReportKind.Infestation, 9);
        gate.Report(2, ColonyReportKind.Death, 9);

        var week = gate.TakeWeek();

        Assert.That(week.Threats(1), Is.EqualTo(3));
        Assert.That(week.Colonies[1].ByKind[(int)ColonyReportKind.Raid], Is.EqualTo(2));
        Assert.That(week.Colonies[1].ByKind[(int)ColonyReportKind.Siege], Is.EqualTo(1));
        Assert.That(week.Threats(2), Is.EqualTo(1));
        Assert.That(week.Fallen(2), Is.EqualTo(1));
        Assert.That(week.Fallen(1), Is.EqualTo(0));
        Assert.That(week.Threats(77), Is.EqualTo(0));

        var next = gate.TakeWeek();
        Assert.That(next.Colonies, Is.Empty);
        Assert.That(gate.Report(1, ColonyReportKind.Raid, 1), Is.EqualTo(ReportVerdict.Duplicate), "the key set outlives the week");
    }

    [Test]
    public void AFirstReportAtClockZero_IsNotHeldBackByTheGap()
    {
        now = 0;
        Assert.That(Raid(1, 1), Is.EqualTo(ReportVerdict.Announce));
    }

    // ---- ColonyReportKinds ----

    [TestCase("raid", ColonyReportKind.Raid)]
    [TestCase("siege", ColonyReportKind.Siege)]
    [TestCase("manhunters", ColonyReportKind.Manhunters)]
    [TestCase("mechs", ColonyReportKind.Mechs)]
    [TestCase("infestation", ColonyReportKind.Infestation)]
    [TestCase("other", ColonyReportKind.Other)]
    [TestCase("death", ColonyReportKind.Death)]
    public void TryParse_AcceptsTheSixThreatKindsAndDeath(string word, ColonyReportKind expected)
    {
        Assert.That(ColonyReportKinds.TryParse(word, out var kind), Is.True);
        Assert.That(kind, Is.EqualTo(expected));
        Assert.That(ColonyReportKinds.Word(expected), Is.EqualTo(word));
    }

    [TestCase("foo")]
    [TestCase("")]
    [TestCase("Raid")]
    [TestCase(" raid")]
    [TestCase(null)]
    public void TryParse_RefusesOthers(string? word) => Assert.That(ColonyReportKinds.TryParse(word, out _), Is.False);

    // ---- ReportLines ----

    [TestCase("RaidEnemy", "ImmediateAttack", ColonyReportKind.Raid)]
    [TestCase("RaidEnemy", null, ColonyReportKind.Raid)]
    [TestCase("RaidEnemy", "Siege", ColonyReportKind.Siege)]
    [TestCase("RaidFriendly", "Siege", ColonyReportKind.Siege)]
    [TestCase("ManhunterPack", null, ColonyReportKind.Manhunters)]
    [TestCase("MechCluster", null, ColonyReportKind.Mechs)]
    [TestCase("Infestation", null, ColonyReportKind.Infestation)]
    [TestCase("DeepDrillInfestation", null, ColonyReportKind.Other)]
    [TestCase("GiveQuest_Beggars", null, ColonyReportKind.Other)]
    [TestCase("ManhunterPack", "Siege", ColonyReportKind.Manhunters)]
    [TestCase(null, null, ColonyReportKind.Other)]
    [TestCase("", "Siege", ColonyReportKind.Other)]
    public void KindOf_MapsTheDefName_NeverALabel(string? def, string? strategy, ColonyReportKind expected) =>
        Assert.That(ReportLines.KindOf(def, strategy), Is.EqualTo(expected));

    [Test]
    public void TheLines_HaveTheShapeTheServerParses()
    {
        Assert.That(ReportLines.Distress(ColonyReportKind.Siege, 1234), Is.EqualTo("/distress siege 1234"));
        Assert.That(ReportLines.Distress(ColonyReportKind.Death, 7), Is.EqualTo("/distress other 7"), "never a death word");
        Assert.That(ReportLines.Death(99), Is.EqualTo("/report death 99"));
        Assert.That(ReportLines.Distress(ColonyReportKind.Mechs, int.MaxValue).Length, Is.LessThan(128));
    }

    [Test]
    public void ParseThreat_TurnsAnUnknownWordAndDeathIntoOther()
    {
        Assert.That(ColonyReportKinds.ParseThreat("foo"), Is.EqualTo(ColonyReportKind.Other));
        Assert.That(ColonyReportKinds.ParseThreat("death"), Is.EqualTo(ColonyReportKind.Other));
        Assert.That(ColonyReportKinds.ParseThreat(null), Is.EqualTo(ColonyReportKind.Other));
        Assert.That(ColonyReportKinds.ParseThreat("siege"), Is.EqualTo(ColonyReportKind.Siege));
    }
}

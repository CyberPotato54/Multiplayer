using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// The once-only rule of the Royalty opening quests (Stage 2, O1). Ticks are a colony's own home map ticks: a day is
/// 60000.
/// </summary>
[TestFixture]
public class ColonyOnceRuleTest
{
    private const int Day = 60000;
    private const string Wimp = "GiveQuest_Intro_Wimp";
    private const string Deserter = "GiveQuest_Intro_Deserter";

    // A Wimp-like case that fires: three colonists at day 8. Each test changes one fact.
    private static ColonyOnceDecision Wimpy(
        bool multifaction = true, bool targetIsWorld = true, string def = Wimp, bool alreadyFired = false,
        bool hasHome = true, int age = 8 * Day, int days = 8, int minColonists = 3, int colonists = 3,
        bool titleHolder = false, bool skipExtreme = false, bool extreme = false) =>
        ColonyOnceRule.Decide(multifaction, targetIsWorld, def, alreadyFired, hasHome, age, days, minColonists,
            colonists, titleHolder, skipExtreme, extreme);

    private static ColonyOnceDecision Deserting(int age, bool extreme = false, bool skipExtreme = true,
        int colonists = 0, bool hasHome = true, bool alreadyFired = false) =>
        ColonyOnceRule.Decide(true, true, Deserter, alreadyFired, hasHome, age, 26, 0, colonists, false, skipExtreme,
            extreme);

    // The facts form: each fact changes the answer through its own field, so a swapped argument of the same type fails here.
    private static ColonyOnceFacts Firing() => new()
    {
        Multifaction = true, TargetIsWorld = true, IncidentDefName = Wimp, HasUnheldHomeMap = true, AgeTicks = 8 * Day,
        FireAfterDays = 8, MinColonistCount = 3, FreeColonists = 3,
    };

    [Test]
    public void TheFactsFormAnswersLikeThePositionalForm_AndEachFieldActsAlone()
    {
        Assert.That(ColonyOnceRule.Decide(Firing()), Is.EqualTo(ColonyOnceDecision.Fire));
        Assert.That(ColonyOnceRule.Decide(Firing() with { AlreadyFired = true }), Is.EqualTo(ColonyOnceDecision.Done));
        Assert.That(ColonyOnceRule.Decide(Firing() with { HasUnheldHomeMap = false }), Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(ColonyOnceRule.Decide(Firing() with { AgeTicks = 8 * Day - 1 }), Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(ColonyOnceRule.Decide(Firing() with { FreeColonists = 2 }), Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(ColonyOnceRule.Decide(Firing() with { MinColonistCount = 4 }), Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(ColonyOnceRule.Decide(Firing() with { FireAfterDays = 9 }), Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(ColonyOnceRule.Decide(Firing() with { TitleHolderPresent = true }), Is.EqualTo(ColonyOnceDecision.Wait));
        // the two extreme flags only act together
        Assert.That(ColonyOnceRule.Decide(Firing() with { HomeBiomeExtreme = true }), Is.EqualTo(ColonyOnceDecision.Fire));
        Assert.That(ColonyOnceRule.Decide(Firing() with { SkipOnExtremeBiome = true }), Is.EqualTo(ColonyOnceDecision.Fire));
        Assert.That(ColonyOnceRule.Decide(Firing() with { SkipOnExtremeBiome = true, HomeBiomeExtreme = true }),
            Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(ColonyOnceRule.Decide(Firing() with { Multifaction = false }), Is.EqualTo(ColonyOnceDecision.NotMine));
        Assert.That(ColonyOnceRule.Decide(Firing() with { TargetIsWorld = false }), Is.EqualTo(ColonyOnceDecision.NotMine));
        Assert.That(ColonyOnceRule.Decide(Firing() with { IncidentDefName = "Other" }), Is.EqualTo(ColonyOnceDecision.NotMine));
    }

    [Test]
    public void TheAllowListIsExactlyTheTwoNames()
    {
        Assert.That(ColonyOnceRule.Incidents, Is.EqualTo(new[] { Wimp, Deserter }));
    }

    [Test]
    public void NotMultifactionIsNotMine()
    {
        Assert.That(Wimpy(multifaction: false), Is.EqualTo(ColonyOnceDecision.NotMine));
    }

    [Test]
    public void ATargetThatIsNotTheWorldIsNotMine()
    {
        Assert.That(Wimpy(targetIsWorld: false), Is.EqualTo(ColonyOnceDecision.NotMine));
    }

    [TestCase("GiveQuest_Random")]
    [TestCase("GiveQuest_Intro_Wimp2")]
    [TestCase("")]
    [TestCase(null)]
    public void ADefOutsideTheListIsNotMine(string? def)
    {
        Assert.That(Wimpy(def: def!), Is.EqualTo(ColonyOnceDecision.NotMine));
    }

    [Test]
    public void AlreadyFiredIsDoneBeforeAnythingElse()
    {
        Assert.That(Wimpy(alreadyFired: true), Is.EqualTo(ColonyOnceDecision.Done));
        Assert.That(Wimpy(alreadyFired: true, hasHome: false, age: 0), Is.EqualTo(ColonyOnceDecision.Done));
    }

    [Test]
    public void NoUnheldHomeMapWaits()
    {
        Assert.That(Wimpy(hasHome: false), Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(Deserting(30 * Day, hasHome: false), Is.EqualTo(ColonyOnceDecision.Wait));
    }

    [Test]
    public void AgeBelowTheLimitWaits()
    {
        Assert.That(Wimpy(age: (int)(7.9 * Day)), Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(Wimpy(age: 8 * Day - 1), Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(Deserting(25 * Day), Is.EqualTo(ColonyOnceDecision.Wait));
    }

    [Test]
    public void AgeExactlyAtTheLimitFires()
    {
        Assert.That(Wimpy(age: 8 * Day), Is.EqualTo(ColonyOnceDecision.Fire));
        Assert.That(Deserting(26 * Day), Is.EqualTo(ColonyOnceDecision.Fire));
    }

    [Test]
    public void AgeFarPastTheLimitFiresAtTheNextInterval()
    {
        Assert.That(Wimpy(age: 40 * Day), Is.EqualTo(ColonyOnceDecision.Fire));
        Assert.That(Deserting(26 * Day + 12345), Is.EqualTo(ColonyOnceDecision.Fire));
    }

    [Test]
    public void TheWimpNeedsThreeColonists()
    {
        Assert.That(Wimpy(colonists: 2), Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(Wimpy(colonists: 0), Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(Wimpy(colonists: 3), Is.EqualTo(ColonyOnceDecision.Fire));
        Assert.That(Wimpy(colonists: 5), Is.EqualTo(ColonyOnceDecision.Fire));
    }

    [Test]
    public void ATitleHolderMakesTheWimpWait()
    {
        Assert.That(Wimpy(titleHolder: true), Is.EqualTo(ColonyOnceDecision.Wait));
    }

    [Test]
    public void AnExtremeBiomeMakesItWaitOnlyWhenTheDefSkipsIt()
    {
        Assert.That(Deserting(26 * Day, extreme: true, skipExtreme: true), Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(Deserting(26 * Day, extreme: true, skipExtreme: false), Is.EqualTo(ColonyOnceDecision.Fire));
        Assert.That(Deserting(26 * Day, extreme: false, skipExtreme: true), Is.EqualTo(ColonyOnceDecision.Fire));
    }

    [Test]
    public void TheDeserterNeedsNoColonists()
    {
        Assert.That(Deserting(26 * Day, colonists: 0), Is.EqualTo(ColonyOnceDecision.Fire));
    }

    [Test]
    public void AColonyFoundedLateWaitsForItsOwnDayEight()
    {
        Assert.That(Wimpy(age: 0), Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(Wimpy(age: 7 * Day), Is.EqualTo(ColonyOnceDecision.Wait));
        Assert.That(Wimpy(age: 8 * Day), Is.EqualTo(ColonyOnceDecision.Fire));
    }

    [Test]
    public void AnOldWorldColonyPastTheDaysIsOfferedOnceLate()
    {
        // The backfill: no record, no quest, past the day: the first interval fires. Once recorded it is Done.
        Assert.That(Deserting(100 * Day), Is.EqualTo(ColonyOnceDecision.Fire));
        Assert.That(Deserting(100 * Day, alreadyFired: true), Is.EqualTo(ColonyOnceDecision.Done));
    }

    [Test]
    public void TheDaysDoNotOverflowForALongGame()
    {
        // 40000 days of ticks is past int range when multiplied as a day count of the colony's own limit
        Assert.That(ColonyOnceRule.Decide(true, true, Wimp, false, true, int.MaxValue, 8, 3, 3, false, false, false),
            Is.EqualTo(ColonyOnceDecision.Fire));
        Assert.That(ColonyOnceRule.Decide(true, true, Wimp, false, true, 0, 100000, 3, 3, false, false, false),
            Is.EqualTo(ColonyOnceDecision.Wait));
    }
}

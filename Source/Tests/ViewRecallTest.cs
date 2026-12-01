using Multiplayer.Common.Presence;

namespace Tests;

[TestFixture]
public class ViewRecallTest
{
    private const long Now = 1_700_000_000;

    private static ViewFacts Facts(int[]? maps = null, bool ownMap = true, int thingMap = -1) =>
        new(maps ?? new[] { 0, 2 }, ownMap, thingMap, 6f, 60f);

    private static ViewMemory Map(int id = 2, long saved = Now - 100, float x = 50f, float z = 60f, float size = 20f,
        int thing = 0) => new("map", id, x, z, size, thing, saved);

    [Test]
    public void AViewOlderThan24Hours_IsSkippedAsOld()
    {
        var d = ViewRecall.Decide(Map(saved: Now - 86401), Now, Facts());
        Assert.That(d.Action, Is.EqualTo(ViewAction.Skip));
        Assert.That(d.Reason, Is.EqualTo(ViewSkip.Old));
        Assert.That(ViewRecall.Decide(Map(saved: Now - 86400), Now, Facts()).Action, Is.EqualTo(ViewAction.Map));
    }

    [Test]
    public void AMapThatIsGone_IsSkipped()
    {
        var d = ViewRecall.Decide(Map(id: 7), Now, Facts());
        Assert.That(d.Action, Is.EqualTo(ViewAction.Skip));
        Assert.That(d.Reason, Is.EqualTo(ViewSkip.Gone));
    }

    [Test]
    public void ASpectatorWithoutAMap_IsSkippedAsNotMine()
    {
        var d = ViewRecall.Decide(Map(), Now, Facts(ownMap: false));
        Assert.That(d.Reason, Is.EqualTo(ViewSkip.NotMine));
        Assert.That(ViewRecall.Decide(new ViewMemory("world", 0, 0, 0, 0, 0, Now), Now, Facts(ownMap: false)).Reason,
            Is.EqualTo(ViewSkip.NotMine));
    }

    [Test]
    public void AWorldView_IsTheWorld()
    {
        var d = ViewRecall.Decide(new ViewMemory("world", 0, 0, 0, 0, 0, Now - 5), Now, Facts());
        Assert.That(d.Action, Is.EqualTo(ViewAction.World));
    }

    [Test]
    public void TheThing_IsSelectedOnlyWhenItIsOnThatMap()
    {
        Assert.That(ViewRecall.Decide(Map(thing: 99), Now, Facts(thingMap: 2)).Select, Is.True);
        Assert.That(ViewRecall.Decide(Map(thing: 99), Now, Facts(thingMap: 0)).Select, Is.False);
        Assert.That(ViewRecall.Decide(Map(thing: 99), Now, Facts(thingMap: -1)).Select, Is.False);
        Assert.That(ViewRecall.Decide(Map(thing: 0), Now, Facts(thingMap: 2)).Select, Is.False);
    }

    [Test]
    public void TheCameraSize_IsClampedToTheRange()
    {
        Assert.That(ViewRecall.Decide(Map(size: 1f), Now, Facts()).Size, Is.EqualTo(6f));
        Assert.That(ViewRecall.Decide(Map(size: 500f), Now, Facts()).Size, Is.EqualTo(60f));
        Assert.That(ViewRecall.Decide(Map(size: 20f), Now, Facts()).Size, Is.EqualTo(20f));
    }

    [TestCase(float.NaN, 1f, 5f)]
    [TestCase(1f, float.PositiveInfinity, 5f)]
    [TestCase(1f, 1f, float.NaN)]
    public void ANonNumberCamera_IsSkippedAsBad(float x, float z, float size)
    {
        var d = ViewRecall.Decide(Map(x: x, z: z, size: size), Now, Facts());
        Assert.That(d.Action, Is.EqualTo(ViewAction.Skip));
        Assert.That(d.Reason, Is.EqualTo(ViewSkip.Bad));
    }

    [Test]
    public void TheMapDecision_CarriesThePositionAndTheMap()
    {
        var d = ViewRecall.Decide(Map(id: 2, x: 12.5f, z: 30f, thing: 8), Now, Facts(thingMap: 2));
        Assert.That(d.Action, Is.EqualTo(ViewAction.Map));
        Assert.That((d.MapId, d.X, d.Z, d.ThingId), Is.EqualTo((2, 12.5f, 30f, 8)));
    }

    [Test]
    public void TheWords_AreAsSpecified()
    {
        Assert.That(ViewTexts.BackOnMap("Home"), Is.EqualTo("Back where you were: Home."));
        Assert.That(ViewTexts.BackOnWorld, Is.EqualTo("Back at the world map."));
        Assert.That(ViewTexts.BackWithSelected("Home", "Ann"), Is.EqualTo("Back where you were: Home. Ann is selected."));
        Assert.That(ViewTexts.Reconnected(1), Is.EqualTo("Reconnected after 1 second."));
        Assert.That(ViewTexts.Reconnected(40), Is.EqualTo("Reconnected after 40 seconds."));
        Assert.That(ViewTexts.JoinedBack(40, ViewTexts.BackOnMap("Home")),
            Is.EqualTo("Reconnected after 40 seconds. Back where you were: Home."));
        Assert.That(ViewTexts.ColonyPaused, Is.EqualTo("Your colony is paused. Press play to go on."));
        Assert.That(ViewTexts.ColonyHeld, Is.EqualTo("Your colony is held."));
    }
}

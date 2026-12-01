namespace Tests;

[TestFixture]
public class HeldLockWiringTest
{
    private const string Ui = "AsyncTime/TimeControlUI.cs";
    private const string Lock = "Factions/HeldLockUi.cs";
    private const string World = "Factions/HeldWorldMarker.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheColonistBarButton_IsMarkedRightAfterItIsDrawn()
    {
        var draw = Squash(ClientSource.Method(Ui, "ColonistBarTimeControl", "DrawButtons").ToString());
        var button = draw.IndexOf("MpTimeControls.TimeControlButton(button,bgColor,entryTickable);", StringComparison.Ordinal);
        var mark = draw.IndexOf("HeldLockUi.Mark(button,entry.map);", StringComparison.Ordinal);
        Assert.That(button, Is.GreaterThanOrEqualTo(0), "the button call is still there");
        Assert.That(mark, Is.GreaterThan(button), "the mark follows the button");
    }

    [Test]
    public void TheMapsSpeedButtons_AreMarkedForTheViewedMap_InsideTheGroup()
    {
        var body = Squash(ClientSource.Method(Ui, "TimeControlPatch", "DoTimeControlsGUI").ToString());
        var mark = body.IndexOf(Squash(
            "HeldLockUi.Mark(new Rect(0f, 0f, TimeControls.TimeButSize.x * GameSpeeds.Length, TimeControls.TimeButSize.y), ViewedMap);"),
            StringComparison.Ordinal);
        Assert.That(mark, Is.GreaterThanOrEqualTo(0));
        Assert.That(mark, Is.LessThan(body.IndexOf("Widgets.EndGroup();", StringComparison.Ordinal)));
    }

    [Test]
    public void TimeControlButton_IsNotChanged_SoItsRoutingTestStillHolds()
    {
        var button = Squash(ClientSource.Method(Ui, "MpTimeControls", "TimeControlButton").ToString());
        Assert.That(button, Does.Not.Contain("HeldLockUi"));
    }

    [Test]
    public void TheWorldMarker_PatchesTheExpandedIconDraw_AndMarksThroughTheSameHelper()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(World)));
        Assert.That(text, Does.Contain(Squash(
            "[HarmonyPatch(typeof(ExpandableWorldObjectsUtility), nameof(ExpandableWorldObjectsUtility.ExpandableWorldObjectsOnGUI))]")));
        Assert.That(ClientSource.Calls(ClientSource.Method(World, "HeldWorldMarker", "Postfix")),
            Does.Contain("HeldLockUi.Mark"));
    }

    [Test]
    public void TheLock_ReadsTheHeldRecord_AndIsInterfaceOnly()
    {
        Assert.That(File.ReadAllText(ClientSource.File(Lock)), Does.Contain("HeldMaps.IsHeld(map)"));
        InterfaceOnly.AssertClean(Lock);
        InterfaceOnly.AssertClean(World);
    }
}

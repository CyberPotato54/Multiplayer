namespace Tests;

/// <summary>The world marker and the inspect line of held caravans (Task A3). Read as syntax; the draw is interface only.</summary>
[TestFixture]
public class HeldCaravanMarkerWiringTest
{
    private const string Marker = "Factions/HeldCaravanMarker.cs";
    private const string Lock = "Factions/HeldLockUi.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheMarker_PostfixesTheExpandedIconDraw_AndDrawsOnTheObjectsPosition()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Marker)));
        Assert.That(text, Does.Contain(
            "[HarmonyPatch(typeof(ExpandableWorldObjectsUtility),nameof(ExpandableWorldObjectsUtility.ExpandableWorldObjectsOnGUI))]"));

        var calls = ClientSource.Calls(ClientSource.Method(Marker, "HeldCaravanMarker", "MarkOne"));
        Assert.That(calls, Does.Contain("HeldCaravans.IsHeld"));
        Assert.That(calls, Does.Contain("o.HiddenBehindTerrainNow"));
        Assert.That(calls, Does.Contain("GenWorldUI.WorldToUIPosition"));
        Assert.That(calls, Does.Contain("HeldCaravanTexts.MarkerPods"));
        Assert.That(calls, Does.Contain("HeldCaravanTexts.Marker"));
        Assert.That(calls, Does.Contain("HeldLockUi.Mark"));

        var post = Squash(ClientSource.Method(Marker, "HeldCaravanMarker", "Postfix").ToString());
        Assert.That(post, Does.Contain("Find.WorldObjects.Caravans").And.Contain("Find.WorldObjects.TravellingTransporters"));
        Assert.That(post, Does.Contain("catch(Exceptione)"));
    }

    // A caravan on the tile of a held settlement shows its lock beside the settlement's, not over it.
    [Test]
    public void TheCaravanLock_StepsAside_OnTheTileOfAHeldSettlement()
    {
        var mark = Squash(ClientSource.Method(Marker, "HeldCaravanMarker", "MarkOne").ToString());
        Assert.That(mark, Does.Contain("if(OnAHeldSettlement(o))rect.x+=Size;"));

        var helper = Squash(ClientSource.Method(Marker, "HeldCaravanMarker", "OnAHeldSettlement").ToString());
        Assert.That(helper, Does.Contain("HeldMaps.IsHeld(map)").And.Contain("map.Parent.Tile==o.Tile"));
    }

    [Test]
    public void TheInspectLine_IsAppendedForCaravansAndPodsOnly_AndNeverThrows()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Marker)));
        Assert.That(text, Does.Contain("[HarmonyPatch(typeof(WorldObject),nameof(WorldObject.GetInspectString))]"));

        var body = Squash(ClientSource.Method(Marker, "HeldCaravanInspectLine", "Postfix").ToString());
        Assert.That(body, Does.Contain("__instanceisnot(CaravanorTravellingTransporters)"));
        Assert.That(body, Does.Contain("HeldCaravans.IsHeld(__instance)"));
        Assert.That(body, Does.Contain("HeldCaravanTexts.InspectLine("));
        Assert.That(body, Does.Contain("catch(Exceptione)"));
    }

    [Test]
    public void TheLock_HasAnOverloadOnARectangle_AndTheMapOverloadCallsIt()
    {
        var marks = ClientSource.Methods(Lock, "HeldLockUi").Where(m => m.Identifier.Text == "Mark").ToList();
        Assert.That(marks.Select(m => Squash(m.ParameterList.ToString())),
            Is.EquivalentTo(new[] { "(Rectrect,Map?map)", "(Rectrect,stringtip,inttipId)" }));

        var mapOverload = marks.Single(m => Squash(m.ParameterList.ToString()) == "(Rectrect,Map?map)");
        Assert.That(ClientSource.Calls(mapOverload), Does.Contain("Mark"));
        Assert.That(Squash(mapOverload.ToString()), Does.Contain("HeldMaps.IsHeld(map)"));
    }

    [Test]
    public void TheMarkerFile_IsInterfaceOnly()
    {
        InterfaceOnly.AssertClean(Marker);
        InterfaceOnly.AssertClean(Lock);
    }
}

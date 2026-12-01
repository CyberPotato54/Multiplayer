namespace Tests;

[TestFixture]
public class SpeedReasonWiringTest
{
    private const string TimeControl = "AsyncTime/TimeControlUI.cs";
    private const string Ingame = "UI/IngameUI.cs";
    private const string Reader = "AsyncTime/SpeedFactsReader.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheTimeControls_AddTheReasonTooltip_AndKeepTheLock()
    {
        var gui = ClientSource.Method(TimeControl, "TimeControlPatch", "DoTimeControlsGUI");
        var calls = ClientSource.Calls(gui);
        Assert.That(calls, Does.Contain("SpeedReason.Of"));
        Assert.That(calls, Does.Contain("SpeedFactsReader.Read"));
        Assert.That(calls, Does.Contain("TooltipHandler.TipRegion"));
        Assert.That(calls, Does.Contain("HeldLockUi.Mark"));
    }

    [Test]
    public void TheIndicator_AppendsTheReason()
    {
        var info = ClientSource.Method(Ingame, "IngameUIPatch", "IndicatorInfo");
        var calls = ClientSource.Calls(info);
        Assert.That(calls, Does.Contain("SpeedReason.Of"));
        Assert.That(calls, Does.Contain("SpeedFactsReader.ReadViewed"));
        Assert.That(Squash(info.ToString()), Does.Contain("text+=$\"\\n\\n{speedReason}\""));
    }

    [Test]
    public void TheReader_AsksTheFunctionsThatDecideTheSpeed()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Reader)));
        Assert.That(text, Does.Contain("comp.PausedBySession()"));
        Assert.That(text, Does.Contain("HeldMaps.IsHeld(map)"));
        Assert.That(text, Does.Contain("comp.IsForcedNormal"));
        Assert.That(text, Does.Contain("comp.TickRateMultiplier(desired)"));
        Assert.That(text, Does.Contain("GroupOf("));
        Assert.That(text, Does.Contain("TickPatch.serverTimePerTick"));
        Assert.That(text, Does.Contain("TickPatch.tickUntil-TickPatch.Timer"));
        Assert.That(text, Does.Contain("ticksBehind"));
        Assert.That(text, Does.Contain("p.frameTime"));
    }

    [TestCase(Ingame)]
    [TestCase(Reader)]
    public void TheFiles_AreInterfaceOnly(string file) => InterfaceOnly.AssertClean(file);

    // The time controls file also holds the vote buttons, which send a vote on purpose, so the guard reads only the lines
    // this feature added: from the reason read to the end of the group.
    [Test]
    public void TheTimeControlsInsertion_IsInterfaceOnly()
    {
        var text = File.ReadAllText(ClientSource.File(TimeControl));
        var from = text.IndexOf("var speedReason", StringComparison.Ordinal);
        var to = text.IndexOf("Widgets.EndGroup();", from, StringComparison.Ordinal);
        Assert.That(from, Is.GreaterThan(0));
        Assert.That(to, Is.GreaterThan(from));
        Assert.That(InterfaceOnly.Violations(text.Substring(from, to - from)), Is.Empty);
    }

    [Test]
    public void TheRuleAndTheReader_ShareThePauseAndForcedNormalChecks()
    {
        var map = ClientSource.Calls(ClientSource.Method("AsyncTime/AsyncTimeComp.cs", "AsyncTimeComp", "TickRateMultiplier"));
        Assert.That(map, Does.Contain("PausedBySession"));
        Assert.That(Squash(ClientSource.Method("AsyncTime/AsyncTimeComp.cs", "AsyncTimeComp", "OwnRate").ToString()),
            Does.Contain("if(IsForcedNormal)"));
        var world = ClientSource.Calls(ClientSource.Method("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp",
            "TickRateMultiplier"));
        Assert.That(world, Does.Contain("PausedBySession"));

        var reader = Squash(File.ReadAllText(ClientSource.File(Reader)));
        Assert.That(reader, Does.Contain("comp.PausedBySession()"));
        Assert.That(reader, Does.Contain("worldComp.PausedBySession()"));
        Assert.That(reader, Does.Contain("comp.IsForcedNormal"));
        Assert.That(reader, Does.Not.Contain("IsAnySessionCurrentlyPausing"));
        Assert.That(reader, Does.Not.Contain("forceNormalSpeedUntil"));
    }
}

using Multiplayer.Common.Presence;

namespace Tests;

[TestFixture]
public class PresenceReaderWiringTest
{
    private const string Reader = "UI/PresenceReader.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void Read_ChecksTheInterface_BeforeItTouchesAMap()
    {
        var read = ClientSource.Method(Reader, "PresenceReader", "Read");
        Assert.That(ClientSource.Calls(read), Does.Contain("ReadFacts"));
        var body = Squash(read.ToString());
        Assert.That(body.IndexOf("Multiplayer.InInterface", StringComparison.Ordinal), Is.GreaterThan(-1));
        Assert.That(body.IndexOf("Multiplayer.InInterface", StringComparison.Ordinal),
            Is.LessThan(body.IndexOf("ReadFacts()", StringComparison.Ordinal)));
        Assert.That(body, Does.Contain("Log.ErrorOnce"));
        Assert.That(body, Does.Contain("returnnull"));
    }

    [Test]
    public void TheReader_ReadsNothingThatRecountsOrChangesACache()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Reader)));
        foreach (var banned in new[]
                 {
                     "WealthTotal", "RecountIfNeeded", "ThingsInGroup(ThingRequestGroup.HaulableEver", "ResourceCounter",
                     "UpdateResourceCounts", "Notify_", "ForceTick", "DoSingleTick", "TickRateMultiplier"
                 })
            Assert.That(text, Does.Not.Contain(banned), banned);
    }

    [Test]
    public void TheReader_UsesTheSavedTick_AndTheGamesDateText()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Reader)));
        Assert.That(text, Does.Contain("GenDate.DateReadoutStringAt("));
        Assert.That(text, Does.Contain("comp.GameStartAbsTickPeek+comp.mapTicks"));
        Assert.That(text, Does.Contain("HeldMaps.IsHeld(home)"));
        Assert.That(text, Does.Contain("comp.DesiredTimeSpeed"));
        Assert.That(text, Does.Contain("spectatorFaction"));
        Assert.That(text, Does.Contain("Away.AwayText(faction.loadID)"));
    }

    [Test]
    public void TheReader_IsInterfaceOnly() => InterfaceOnly.AssertClean(Reader);

    [Test]
    public void NoColonyAway_AnswersNull() => Assert.That(new NoColonyAway().AwayText(1), Is.Null);

    [Test]
    public void TheReader_NeverCallsTheCachingStartTickGetter()
    {
        // AsyncTimeComp.GameStartAbsTick writes a saved field when it is 0; the reader must use the peek that assigns nothing.
        var text = Squash(File.ReadAllText(ClientSource.File(Reader)));
        Assert.That(System.Text.RegularExpressions.Regex.IsMatch(text, "GameStartAbsTick(?!Peek)"), Is.False);
        Assert.That(text, Does.Contain("comp.GameStartAbsTickPeek"));

        var peek = Squash(File.ReadAllText(ClientSource.File("AsyncTime/AsyncTimeComp.cs")));
        Assert.That(peek, Does.Contain("publicintGameStartAbsTickPeek=>gameStartAbsTickMap!=0?gameStartAbsTickMap:Find.TickManager?.gameStartAbsTick??0;"));
    }
}

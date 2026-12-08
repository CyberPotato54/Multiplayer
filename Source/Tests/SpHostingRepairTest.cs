using FluentAssertions;

namespace Tests;

/// <summary>
/// Hosting a single player save (batch 1 review): the old world repair is a postfix of Game.LoadGame that runs steps above the
/// saved marker, and a client-less load never repairs. SetupGameFromSingleplayer must start the marker at 0 so the host's
/// SaveAndReload runs the steps once on its own bytes, and every other client loads those bytes.
/// </summary>
[TestFixture]
public class SpHostingRepairTest
{
    private const string HostUtil = "Networking/HostUtil.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheSinglePlayerHostPath_StartsTheRepairMarkerAtZero()
    {
        var setup = Squash(ClientSource.Method(HostUtil, "HostUtil", "SetupGameFromSingleplayer").ToString());

        setup.Should().Contain("gameComp=newMultiplayerGameComp{colonyClockRules=0}");
        setup.Should().NotContain("gameComp=newMultiplayerGameComp()");
    }

    [Test]
    public void TheInitializer_SaysABrandNewWorldTakesTheSamePathAndEveryStepIsANoOpOnIt()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(HostUtil));

        text.Should().Contain("A brand-new world takes the same path and every step is a no-op on it");
    }

    [Test]
    public void TheHostReloadsThroughSaveAndReload_WhereTheRepairPostfixRuns()
    {
        Squash(ClientSource.Method(HostUtil, "HostUtil", "CreateGameData").ToString()).Should().Contain("SaveLoad.SaveAndReload(carryViewerCounts:false)");
        Squash(ClientSource.Method("Patches/ColonyClockRepair.cs", "ColonyClockRepair", "Postfix").ToString())
            .Should().Contain("if(Multiplayer.Client==null)return;");
    }
}

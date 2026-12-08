namespace Tests;

// The client cannot be referenced from this project. ViewerCountsAfterJoinPointTest runs the server side and a model of
// the client's count; these tests read the client source and pin the two places where the client keeps its count true:
// it carries the counts across its own reload (the join point every client executes), and it reports where the player
// looks once a join or a rejoin has loaded.
[TestFixture]
public class ViewerCountWiringTest
{
    private const string SaveLoadFile = "Saving/SaveLoad.cs";

    private static string Text(string relativePath) => File.ReadAllText(ClientSource.File(relativePath));

    [Test]
    public void TheReload_CapturesTheCountsBeforeTheSave_AndPutsThemBackAfterTheLoad()
    {
        var body = ClientSource.Method(SaveLoadFile, "SaveLoad", "SaveAndReloadCore").ToString();
        var capture = body.IndexOf("ViewerCountCarry.Capture(carryViewerCounts)", StringComparison.Ordinal);
        var save = body.IndexOf("SaveGameData()", StringComparison.Ordinal);
        var load = body.IndexOf("LoadInMainThread(gameData)", StringComparison.Ordinal);
        var restore = body.IndexOf("RestoreAfterLoad()", StringComparison.Ordinal);

        Assert.That(capture, Is.GreaterThan(-1));
        Assert.That(capture, Is.LessThan(save));
        Assert.That(restore, Is.GreaterThan(load), "after the load registered its own tick");
    }

    [Test]
    public void TheCountIsPutBackThroughTheCarryOnly()
    {
        var users = Directory.EnumerateFiles(Path.GetDirectoryName(ClientSource.File("Multiplayer.cs"))!, "*.cs",
                SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains(".RestorePlayerCount(", StringComparison.Ordinal))
            .Select(Path.GetFileName).ToList();

        Assert.That(users, Is.EqualTo(new[] { "ViewerCountCarry.cs" }));
    }

    [Test]
    public void TheCarry_ReadsNoInterfaceState()
    {
        var text = Text("AsyncTime/ViewerCountCarry.cs");

        Assert.That(text, Does.Not.Contain("CurrentMap"));
        Assert.That(text, Does.Not.Contain("renderer"));
        Assert.That(text, Does.Contain("LongEventHandler.ExecuteWhenFinished(Restore)"));
    }

    [Test]
    public void TheJoin_ReportsTheViewAfterWorldReady()
    {
        var text = Text("Networking/State/ClientLoadingState.cs");
        var ready = text.IndexOf("Packets.Client_WorldReady", StringComparison.Ordinal);
        var report = text.IndexOf("VTRSync.ReportViewAfterJoin()", StringComparison.Ordinal);

        Assert.That(ready, Is.GreaterThan(-1));
        Assert.That(report, Is.GreaterThan(ready));
    }

    [Test]
    public void TheReport_SendsAPlayerCountAndTakesNoPreviousMapFromTheGame()
    {
        var body = ClientSource.Method("Patches/VTRSyncPatch.cs", "VTRSync", "ReportViewAfterJoin").ToString();

        Assert.That(body, Does.Contain("CommandType.PlayerCount"));
        Assert.That(body, Does.Contain("ByteWriter.GetBytes(InvalidMapId, current)"));
    }

    [Test]
    public void TheHostingReload_CarriesNothing_AndTheHostReportsItsViewOnceTheServerRuns()
    {
        var create = ClientSource.Method("Networking/HostUtil.cs", "HostUtil", "CreateGameData").ToString();
        Assert.That(create, Does.Contain("SaveLoad.SaveAndReload(carryViewerCounts: false)"));

        var host = ClientSource.Method("Networking/HostUtil.cs", "HostUtil", "HostServer").ToString();
        var start = host.IndexOf("StartLocalServer()", StringComparison.Ordinal);
        var report = host.IndexOf("VTRSync.ReportViewAfterJoin()", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThan(-1));
        Assert.That(report, Is.GreaterThan(start), "the server records the view only once it runs");
        Assert.That(host.Split("VTRSync.ReportViewAfterJoin()").Length, Is.EqualTo(2), "once");
    }

    // The callers of SaveAndReload and SaveAndReloadCore, and what each does with the carry: the join point
    // (SaveReloadAndCreateSnapshot) and the harness's reload and roundtrip verbs reload a running game, so they carry;
    // HostUtil.CreateGameData reloads a game that is about to be hosted, so it does not.
    [Test]
    public void EveryOtherReload_CarriesTheCounts()
    {
        var snapshot = ClientSource.Method(SaveLoadFile, "SaveLoad", "SaveReloadAndCreateSnapshot").ToString();
        Assert.That(snapshot, Does.Contain("SaveAndReloadCore(optimizationMode, times, true)"));

        var text = Text(SaveLoadFile);
        Assert.That(text, Does.Contain("SaveAndReload(bool carryViewerCounts = true)"));
        Assert.That(text, Does.Contain("SaveAndReload(ReloadOptimizationMode optimizationMode, bool carryViewerCounts = true)"));

        var callers = Directory.EnumerateFiles(Path.GetDirectoryName(ClientSource.File("Multiplayer.cs"))!, "*.cs",
                SearchOption.AllDirectories)
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f), @"SaveAndReload\("))
            .Select(Path.GetFileName).OrderBy(n => n).ToList();
        Assert.That(callers, Is.EqualTo(new[] { "HostUtil.cs", "SaveLoad.cs" }),
            "a new caller of SaveAndReload must decide its carry here");
    }
}

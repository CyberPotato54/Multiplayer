namespace Tests;

// The client cannot be referenced from this project. These tests read its source (P1).
[TestFixture]
public class InstalledChangeWiringTest
{
    private const string JoinWindow = "Windows/JoinDataWindow.cs";
    private const string SyncWindow = "Windows/ModSyncWindow.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void ForgetEntries_CountsTheChange()
    {
        var body = Squash(ClientSource.Method(SyncWindow, "ModSyncClient", "ForgetEntries").ToString());
        Assert.That(body, Does.Contain("cachedEntries=null;").And.Contain("InstalledChanges++;"));
    }

    [Test]
    public void TheJoinWindow_ReadsTheReasonsAgain_WhenTheSyncWindowsAreGone()
    {
        var update = Squash(ClientSource.Method(JoinWindow, "JoinDataWindow", "WindowUpdate").ToString());
        Assert.That(update, Does.Contain(
                "InstalledChange.ReloadDue(seenInstalledChanges,ModSyncClient.InstalledChanges,covered)")
            .And.Contain("WindowOfType<ModSyncWindow>()")
            .And.Contain("WindowOfType<GetModsWindow>()")
            .And.Contain("copyReasons=null;")
            .And.Contain("CheckModLists();"));

        var file = Squash(File.ReadAllText(ClientSource.File(JoinWindow)));
        Assert.That(file, Does.Contain("privateintseenInstalledChanges=ModSyncClient.InstalledChanges;"));
    }
}

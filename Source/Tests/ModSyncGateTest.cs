using Multiplayer.Common;

namespace Tests;

// Item 3: Connect anyway is off on a standalone server that runs this fork's build.
[TestFixture]
public class ModSyncGateTest
{
    [TestCase(true, BuildVerdict.Same, true)]
    [TestCase(true, BuildVerdict.Differs, false)]
    [TestCase(true, BuildVerdict.Blocked, false)]
    [TestCase(false, BuildVerdict.Same, false)]
    public void TheServerHoldsTheList_OnlyOnAStandaloneServerOfThisBuild(bool standalone, BuildVerdict verdict, bool expected) =>
        Assert.That(ModSyncGate.ServerHoldsTheList(standalone, verdict), Is.EqualTo(expected));

    [Test]
    public void ConnectAnywayOffText_SaysWhyAndWhatToDo()
    {
        Assert.That(ModSyncGate.ConnectAnywayOffText, Does.Contain("Sync with server"));
        Assert.That(ModSyncGate.ConnectAnywayOffText, Does.Contain("desync"));
        Assert.That(ModSyncGate.ConnectAnywayOffText, Does.Not.Contain("—"));
    }

    // The join window's button reads "Fix and restart" (key MpFixAndRestart, JoinDataWindow.cs:374), so the text that
    // points to it names it the same way (n1 docs audit, text table).
    [Test]
    public void SyncOffText_NamesTheFixAndRestartButtonAsItReads()
    {
        Assert.That(ModSyncGate.SyncOffText, Does.Contain("Use Fix and restart for the order and settings"));
        Assert.That(ModSyncGate.SyncOffText, Does.Not.Contain("Fix and Restart"));
    }
}

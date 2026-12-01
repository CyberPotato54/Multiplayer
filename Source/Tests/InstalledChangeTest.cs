using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class InstalledChangeTest
{
    [TestCase(3, 3, false, false)]   // nothing changed
    [TestCase(3, 4, false, true)]    // changed, nothing over the window
    [TestCase(3, 4, true, false)]    // changed, a sync window is still open
    [TestCase(3, 3, true, false)]
    public void ReloadDue_NeedsAChange_AndNoCoveringWindow(int seen, int current, bool covered, bool expected) =>
        Assert.That(InstalledChange.ReloadDue(seen, current, covered), Is.EqualTo(expected));
}

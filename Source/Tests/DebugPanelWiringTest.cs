namespace Tests;

[TestFixture]
public class DebugPanelWiringTest
{
    [Test]
    public void VisitLinkSection_IsRegisteredInThePanel()
    {
        var calls = ClientSource.Calls(ClientSource.Root("UI/DebugPanel/SyncDebugPanel.cs"));
        Assert.That(calls, Does.Contain("VisitLinkSection.Draw"));
    }

    [Test]
    public void VisitLinkSection_ReadsTheRecordThroughDescribe()
    {
        var calls = ClientSource.Calls(ClientSource.Root("UI/DebugPanel/VisitLinkSection.cs"));
        Assert.That(calls, Does.Contain("VisitLinkRules.Describe"));
        Assert.That(calls, Does.Contain("VisitLinkRules.Digest"));
    }
}

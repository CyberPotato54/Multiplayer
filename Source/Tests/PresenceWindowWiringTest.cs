namespace Tests;

[TestFixture]
public class PresenceWindowWiringTest
{
    private const string Window = "Windows/PresenceWindow.cs";
    private const string Chat = "Windows/ChatWindow.cs";
    private const string Factions = "Factions/FactionsWindow.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheWindow_ReadsThePresenceFacts_AndMarksTheHeldLock()
    {
        var contents = ClientSource.Method(Window, "PresenceWindow", "DoWindowContents");
        Assert.That(ClientSource.Calls(contents), Does.Contain("Refresh"));
        Assert.That(ClientSource.Calls(ClientSource.Method(Window, "PresenceWindow", "Refresh")),
            Does.Contain("PresenceReader.Read"));

        var text = Squash(File.ReadAllText(ClientSource.File(Window)));
        Assert.That(text, Does.Contain("HeldLockUi.Mark("));
        Assert.That(text, Does.Contain("PresenceRows.Build(facts)"));
        Assert.That(text, Does.Contain("RefreshSeconds=1f"));
    }

    [TestCase(Chat, "ChatWindow")]
    [TestCase(Factions, "FactionsWindow")]
    public void TheButton_OpensTheWindow(string file, string type)
    {
        var body = Squash(ClientSource.Method(file, type, "DoWindowContents").ToString());
        Assert.That(body, Does.Contain("Widgets.ButtonText("));
        Assert.That(body, Does.Contain("PresenceTexts.Button"));
        Assert.That(body, Does.Contain("Find.WindowStack.Add(newPresenceWindow())"));
    }

    [Test]
    public void TheChatPlayerTip_AddsTheRowTip()
    {
        var info = Squash(ClientSource.Method(Chat, "ChatWindow", "DrawInfo").ToString());
        Assert.That(info, Does.Contain("PresenceWindow.RowOf(p.factionId)"));
    }

    [TestCase(Window)]
    public void TheWindow_IsInterfaceOnly(string file) => InterfaceOnly.AssertClean(file);

    [Test]
    public void TheColumns_FitTheScrollView()
    {
        var text = File.ReadAllText(ClientSource.File(Window));
        var line = text.Split((char)10).First(l => l.Contains("ColumnWidths ="));
        var sum = System.Text.RegularExpressions.Regex.Matches(line.Substring(line.IndexOf('{')), @"\d+(?=f)")
            .Sum(m => int.Parse(m.Value));
        // the window is 760 wide: 760 - 2 * 17 margin - 16 scroll bar = 710, kept under 708
        Assert.That(sum, Is.LessThanOrEqualTo(708));
    }

    [Test]
    public void TheSession_ResetsTheReaderAndTheRowCache()
    {
        var refresh = Squash(ClientSource.Method(Window, "PresenceWindow", "Refresh").ToString());
        Assert.That(refresh, Does.Contain("Multiplayer.session"));
        Assert.That(refresh, Does.Contain("PresenceReader.ResetSession()"));
        Assert.That(refresh, Does.Contain("cachedRows=newList<PresenceRow>()"));
    }

    [Test]
    public void TheLock_FindsTheMapByItsUniqueId_AndTheChatTipNeedsMultifaction()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Window)));
        Assert.That(text, Does.Contain("m.uniqueID==r.HomeMapUniqueId"));
        Assert.That(text, Does.Not.Contain("m.Index==r.HomeMapId"));
        Assert.That(text, Does.Not.Contain("PresenceTexts.Title"));

        var info = Squash(ClientSource.Method(Chat, "ChatWindow", "DrawInfo").ToString());
        Assert.That(info, Does.Contain("if(Multiplayer.GameComp.multifaction){varpresence=PresenceWindow.RowOf(p.factionId);"));
        Assert.That(info, Does.Contain("presence.Tip"));
    }

    [Test]
    public void TheForkTipIds_AreDistinctAcrossFiles()
    {
        var owners = new Dictionary<string, string>();
        var root = Path.GetDirectoryName(Path.GetDirectoryName(ClientSource.File(Window)))!;
        foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                         File.ReadAllText(file), @"(?<![0-9A-Za-z_])7742\d\d(?![0-9])"))
            {
                if (owners.TryGetValue(m.Value, out var other) && other != file)
                    Assert.Fail($"id {m.Value} is used in {Path.GetFileName(other)} and {Path.GetFileName(file)}");
                owners[m.Value] = file;
            }

        Assert.That(owners.ContainsKey("774230"), Is.True);
    }
}

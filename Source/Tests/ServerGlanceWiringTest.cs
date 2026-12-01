using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin how the server glance is wired:
// the probe is short, runs off the main thread with a manager of its own, and the menus only draw.
// StatusProbeTest and GlanceRulesTest run the rules; StatusProbeServerTest runs the server side on a socket.
[TestFixture]
public class ServerGlanceWiringTest
{
    private const string Glance = "Windows/ServerGlance.cs";

    private static string Text() => File.ReadAllText(ClientSource.File(Glance));

    [Test]
    public void TheProbe_UsesAManagerOfItsOwn_NeverTheGamesConnection()
    {
        var text = Text();
        Assert.That(text, Does.Contain("new NetManager(listener)"));
        Assert.That(text, Does.Contain("UnconnectedMessagesEnabled = true"));
        Assert.That(text, Does.Not.Contain("Multiplayer.Client."));
        Assert.That(text, Does.Not.Contain("Multiplayer.session"));
        Assert.That(text, Does.Not.Contain("ConnectorRegistry"));
    }

    [Test]
    public void TheManager_IsStoppedInAFinally_SoNoSocketOutlivesTheProbe()
    {
        var probe = ClientSource.Method(Glance, "ServerGlance", "Probe");
        var tries = probe.DescendantNodes().OfType<TryStatementSyntax>().ToList();
        Assert.That(tries, Has.Count.EqualTo(1));
        Assert.That(tries[0].Finally!.ToString(), Does.Contain("net.Stop()"));
    }

    [Test]
    public void TheNameLookupAndTheWait_AreOnAWorkerThread_AndBoundedToTwoSeconds()
    {
        var text = Text();
        var start = ClientSource.Method(Glance, "ServerGlance", "Start").ToString();
        Assert.That(start, Does.Contain("new Thread(() => Run(entry))"));
        Assert.That(start, Does.Contain("IsBackground = true"));

        var probe = ClientSource.Method(Glance, "ServerGlance", "Probe").ToString();
        Assert.That(probe, Does.Contain("Dns.GetHostAddressesAsync"));
        Assert.That(probe, Does.Contain("lookup.Wait(TimeoutMs)"));
        Assert.That(probe, Does.Contain("timer.ElapsedMilliseconds < TimeoutMs"));
        Assert.That(text, Does.Contain("TimeoutMs = 2000"));
        Assert.That(text, Does.Not.Contain("GetHostAddresses("), "no blocking lookup");
        Assert.That(probe, Does.Not.Contain("Dns.GetHostEntry"));
    }

    [Test]
    public void OneProbeAtATime_AndAtMostEveryThirtySeconds()
    {
        var text = Text();
        Assert.That(ClientSource.Method(Glance, "ServerGlance", "Start").ToString(),
            Does.Contain("Interlocked.CompareExchange(ref running, 1, 0)"));
        Assert.That(text, Does.Not.Contain("RepeatSeconds"));

        // The 30 s repeat and the one second settle live in the tested scheduler.
        var draw = ClientSource.Method(Glance, "ServerGlance", "Draw").ToString();
        Assert.That(draw, Does.Contain("entry.Scheduler.ShouldProbe("));
        Assert.That(draw, Does.Contain("entry.Probing"));
        Assert.That(text, Does.Contain("new GlanceScheduler()"));
        Assert.That(text, Does.Not.Contain("static readonly GlanceScheduler"), "one scheduler per line, not one for all");
    }

    [Test]
    public void TheTable_EvictsTheOldest_NeverClearsWholesale()
    {
        var entryFor = ClientSource.Method(Glance, "ServerGlance", "EntryFor").ToString();
        Assert.That(entryFor, Does.Not.Contain("Entries.Clear()"));
        Assert.That(entryFor, Does.Contain("Entries.Remove(oldest)"));
        Assert.That(entryFor, Does.Contain("DrawnAtTicks"));
    }

    [Test]
    public void AProbeCutShortByAClosedMenu_StoresNothing()
    {
        var run = ClientSource.Method(Glance, "ServerGlance", "Run").ToString();
        Assert.That(run, Does.Contain("if (text != null)"));
        var probe = ClientSource.Method(Glance, "ServerGlance", "Probe").ToString();
        Assert.That(probe, Does.Contain("return null;"));
    }

    [Test]
    public void TheProbe_EndsWhenNobodyDrawsTheLine()
    {
        var probe = ClientSource.Method(Glance, "ServerGlance", "Probe").ToString();
        Assert.That(probe, Does.Contain("entry.DrawnAtTicks"));
        Assert.That(probe, Does.Contain("AbandonedMs"));
    }

    [Test]
    public void TheAnswer_IsMatchedByTheNonce_AndTheTextsComeFromTheRules()
    {
        var text = Text();
        Assert.That(text, Does.Contain("StatusProbe.DecodeAnswer(data, 0, data.Length, nonce)"));
        Assert.That(text, Does.Contain("RandomNumberGenerator.Create()"));
        Assert.That(text, Does.Contain("GlanceRules.Describe("));
        Assert.That(text, Does.Not.Contain("Translate("));
        Assert.That(text, Does.Not.Contain("\"Checking"));
        Assert.That(text, Does.Not.Contain("\"Up,"));
        Assert.That(text, Does.Not.Contain("No answer"));
    }

    [Test]
    public void TheGlanceFile_IsInterfaceOnly() => InterfaceOnly.AssertClean(Glance);

    [Test]
    public void TheMenus_OnlyDrawIt_FromTheirDrawMethods()
    {
        var option = ClientSource.Method("UI/RejoinMenu.cs", "RejoinOption", "DrawOption");
        Assert.That(ClientSource.Calls(option), Does.Contain("ServerGlance.Draw"));

        var direct = ClientSource.Method("Windows/ServerBrowser.cs", "ServerBrowser", "DrawDirect");
        Assert.That(ClientSource.Calls(direct), Does.Contain("ServerGlance.Draw"));

        foreach (var (file, type) in new[] { ("UI/RejoinMenu.cs", "RejoinMenu"), ("UI/RejoinMenu.cs", "RejoinOption"),
                     ("Windows/ServerBrowser.cs", "ServerBrowser") })
            foreach (var m in ClientSource.Methods(file, type).Where(m => ClientSource.Calls(m).Contains("ServerGlance.Draw")))
                Assert.That(m.Identifier.Text, Is.AnyOf("DrawOption", "DrawDirect"));
    }

    [Test]
    public void ASteamOrLanTarget_DrawsNothing_AndTheMenuHeightFollowsTheSame()
    {
        var extra = ClientSource.Method("UI/RejoinMenu.cs", "RejoinMenu", "GlanceHeight").ToString();
        Assert.That(extra, Does.Contain("GlanceRules.TryParseTarget"));
        var option = ClientSource.Method("UI/RejoinMenu.cs", "RejoinMenu", "Option").ToString();
        Assert.That(option, Does.Contain("GlanceRules.TryParseTarget"));
        Assert.That(ClientSource.Method(Glance, "ServerGlance", "Draw").ToString(),
            Does.Contain("if (!GlanceRules.TryParseTarget(target, out var host, out var port)) return;"));
    }
}

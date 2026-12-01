using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source (P2).
[TestFixture]
public class InstalledModsRefreshWiringTest
{
    private const string JoinData = "Networking/JoinData.cs";
    private const string JoinWindow = "Windows/JoinDataWindow.cs";
    private const string Joining = "Networking/State/ClientJoiningState.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void RefreshInstalledMods_RebuildsBothLists_ThenClearsTheCaches_InOneTry()
    {
        var method = ClientSource.Method(JoinData, "JoinData", "RefreshInstalledMods");
        var tries = method.DescendantNodes().OfType<TryStatementSyntax>().ToList();
        Assert.That(tries, Has.Count.EqualTo(1));
        var attempt = tries[0];

        var block = Squash(attempt.Block.ToString());
        var order = new[]
        {
            "WorkshopItems.RebuildItemsList();", "ModLister.RebuildModList();", "ClearInstalledCache();",
            "ModSyncClient.ForgetEntries();"
        }.Select(c => block.IndexOf(c, StringComparison.Ordinal)).ToList();
        Assert.That(order, Has.All.GreaterThanOrEqualTo(0));
        Assert.That(order, Is.Ordered);
        Assert.That(block, Does.Contain("returntrue;"));

        var catches = attempt.Catches;
        Assert.That(catches, Has.Count.EqualTo(1));
        Assert.That(catches[0].Declaration!.Type.ToString(), Is.EqualTo("Exception"));
        Assert.That(Squash(catches[0].Block.ToString()), Does.Contain("Log.Error").And.Contain("returnfalse;"));
    }

    [Test]
    public void TheRefusal_ReadsTheCacheFirst_AndReadsTheInstalledModsAgainOnlyForAMissingMod()
    {
        var body = Squash(ClientSource.Method(Joining, "ClientJoiningState", "OfferGetMods").ToString());
        var guard = body.IndexOf(
            "if(info.specialButtonTranslated!=null||planned isnot{}list)return;".Replace(" ", ""),
            StringComparison.Ordinal);
        var recheck = body.IndexOf(
            "varitems=GetModsOffer.MissingRechecked(GetModsOffer.ItemsOf(list.mods),JoinData.IsModInstalledCached," +
            "()=>SteamManager.Initialized&&list.verified&&JoinData.RefreshInstalledMods());", StringComparison.Ordinal);
        Assert.That(guard, Is.GreaterThanOrEqualTo(0));
        Assert.That(recheck, Is.GreaterThan(guard));
        // The rebuild is no statement of its own: it runs only from inside the recheck.
        Assert.That(body.IndexOf("JoinData.RefreshInstalledMods()", StringComparison.Ordinal),
            Is.EqualTo(body.LastIndexOf("JoinData.RefreshInstalledMods()", StringComparison.Ordinal)));
        Assert.That(body, Does.Not.Contain("varitems=GetModsOffer.Missing("));
        Assert.That(body.IndexOf("GetModsOffer.ForRefusal(", StringComparison.Ordinal), Is.GreaterThan(recheck));
    }

    [Test]
    public void TheJoinWindowsRefreshButton_UsesTheSameHelper()
    {
        var text = File.ReadAllText(ClientSource.File(JoinWindow));
        var at = text.IndexOf("\"MpMismatchModListRefresh\".Translate()", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0));
        var open = text.IndexOf('{', at);
        var close = text.IndexOf('}', open);
        Assert.That(Squash(text.Substring(open, close - open)),
            Does.Contain("JoinData.RefreshInstalledMods();").And.Contain("copyReasons=null;"));
        Assert.That(text, Does.Not.Contain("ModLister.RebuildModList();"));
    }
}

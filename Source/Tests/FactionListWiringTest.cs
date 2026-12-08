using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// v0.1.3 item 5: the join point upload carries the world's faction list after the session data. These tests read the
// client's source: the list is taken where the snapshot is taken (the main thread), and written after the session data
// and before the body is made.
[TestFixture]
public class FactionListWiringTest
{
    private const string Saving = "Saving/SaveLoad.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheSnapshot_ReadsTheFactionListWhereItIsTaken()
    {
        var snapshot = Squash(ClientSource.Method(Saving, "SaveLoad", "CreateGameDataSnapshot").Body!.ToString());

        Assert.That(snapshot, Does.Contain("TryReadFactionList(outvarnextFactionId)"));
        Assert.That(snapshot, Does.Contain("mapCmdsDict,factions,nextFactionId"));
    }

    [Test]
    public void TheListIsReadFromTheFactionManager_AndTheCounterField_InsideATry()
    {
        var method = ClientSource.Method(Saving, "SaveLoad", "TryReadFactionList");
        var text = Squash(method.Body!.ToString());

        Assert.That(text, Does.Contain("Find.FactionManager.AllFactionsListForReading"));
        Assert.That(text, Does.Contain("f.IsPlayer"));
        Assert.That(text, Does.Contain("NextFactionIdField==null"));
        Assert.That(method.Body.DescendantNodes().OfType<TryStatementSyntax>(), Is.Not.Empty);
        Assert.That(Squash(System.IO.File.ReadAllText(ClientSource.File(Saving))),
            Does.Contain("AccessTools.Field(typeof(UniqueIDsManager),\"nextFactionID\")"));
    }

    [Test]
    public void TheUpload_WritesTheTailAfterTheSessionData_AndBeforeTheBodyIsMade()
    {
        var body = ClientSource.Method(Saving, "SaveLoad", "SendGameData").Body!.ToString();
        var session = body.IndexOf("WritePrefixedBytes(GZipStream.CompressBuffer(sessionData))", System.StringComparison.Ordinal);
        var tail = body.IndexOf("FactionList.Write(writer,", System.StringComparison.Ordinal);
        var toArray = body.IndexOf("writer.ToArray()", System.StringComparison.Ordinal);

        Assert.That(session, Is.GreaterThan(0));
        Assert.That(tail, Is.GreaterThan(session));
        Assert.That(toArray, Is.GreaterThan(tail));
        Assert.That(Squash(body), Does.Contain("if(factions!=null)FactionList.Write"));
    }

    [Test]
    public void TheSnapshotRecord_CarriesTheListWithDefaults_SoOtherCallSitesCompile()
    {
        var text = Squash(System.IO.File.ReadAllText(ClientSource.File("Session/GameDataSnapshot.cs")));

        Assert.That(text, Does.Contain("List<(intId,boolIsPlayer)>Factions=null"));
        Assert.That(text, Does.Contain("intNextFactionId=-1"));
    }
}

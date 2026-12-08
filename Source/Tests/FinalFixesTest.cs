namespace Tests;

// Small fixes of the final review: the leave time while a restore is pending, and the wording of the changelog.
[TestFixture]
public class FinalFixesTest
{
    [Test]
    public void Capture_StampsTheLeaveTime_EvenWhileARestoreIsPending_AndSavesNoView()
    {
        var capture = ClientSource.Method("UI/ViewRecallClient.cs", "ViewRecallClient", "Capture");
        var pending = capture.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.IfStatementSyntax>()
            .Single(i => i.Condition.ToString() == "Pending").Statement.ToString();

        Assert.That(pending, Does.Contain("Pending = false;"));
        Assert.That(pending, Does.Contain("memory.LastLeaveUnix = Now()"));
        Assert.That(pending, Does.Not.Contain("Flush(").And.Not.Contain("ReadView("), "no camera is saved: it is still the default one");
        Assert.That(pending.IndexOf("LastLeaveUnix", StringComparison.Ordinal), Is.LessThan(pending.IndexOf("return;", StringComparison.Ordinal)));
    }

    [Test]
    public void TheChangelog_NamesAllThreeCausesOfTheProtocolChange()
    {
        var text = File.ReadAllText(ClientSource.File("../../CHANGELOG.md"));
        // The head of the v0.1.2 section: from its heading to its first sub-heading. A newer section above it has
        // sub-headings of its own, so the search starts at the v0.1.2 heading and not at the top of the file.
        var start = text.IndexOf("## v0.1.2 (protocol 5711)", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), "the v0.1.2 section is in the changelog");
        var head = text.Substring(start, text.IndexOf("### ", start, StringComparison.Ordinal) - start).Replace("\r\n", "\n");
        Assert.That(head, Does.Contain("for three reasons"));
        Assert.That(head, Does.Contain("growth moment").And.Contain("play style").And.Contain("two packets"));
    }

    [Test]
    public void TheJournalOfAForwardRollback_HasNoText_AndTheCodeSaysWhy()
    {
        var text = File.ReadAllText(ClientSource.CommonFile("../Server/Notes/MailboxService.cs"));
        Assert.That(text, Does.Contain("NumberStyles.None rejects a negative lostTicks"));
    }
}

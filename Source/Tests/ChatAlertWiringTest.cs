namespace Tests;

// The client cannot be referenced from this project. This test reads the session's AddMsg.
[TestFixture]
public class ChatAlertWiringTest
{
    [Test]
    public void AddMsg_SoundsTheChatAlert_ForAnAlertLine_ThroughTheClassifier_NotAStringLiteral()
    {
        var text = ClientSource.Methods("Session/MultiplayerSession.cs", "MultiplayerSession")
            .Single(m => m.Identifier.Text == "AddMsg" && m.ParameterList.Parameters[0].Type!.ToString() == "ChatMsg").ToString();
        Assert.That(text, Does.Contain("ChatLineClassifier.IsAlertLine(alertText.Msg, msg.Kind)"));
        Assert.That(text, Does.Contain("NotifyChat()"));
        Assert.That(text, Does.Not.Contain("[Distress]").And.Not.Contain("[Knock]").And.Not.Contain("[Plan]"));
        Assert.That(text.IndexOf("IsAlertLine", StringComparison.Ordinal), Is.GreaterThan(text.IndexOf("NoteKind(text)", StringComparison.Ordinal)),
            "the kind is set first");
    }
}

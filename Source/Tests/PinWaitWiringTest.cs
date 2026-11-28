using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin how Keep trying is wired to
// the login, the disconnect handler, the window and the clean join; PinWaitSequenceTest and ClientLoginPolicyTest cover
// the behaviour.
[TestFixture]
public class PinWaitWiringTest
{
    private const string Joining = "Networking/State/ClientJoiningState.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static string[] Statements(MethodDeclarationSyntax method) =>
        method.Body!.Statements.Select(s => Squash(s.ToString())).ToArray();

    private static int IndexIn(string text, string part)
    {
        var index = text.IndexOf(Squash(part), StringComparison.Ordinal);
        Assert.That(index, Is.GreaterThanOrEqualTo(0), part);
        return index;
    }

    [Test]
    public void OfferKeepTrying_FirstChecksThatTheServerProvedThePassword()
    {
        // Review Focus 1: a server that did not prove the password gets no Keep trying.
        var offer = ClientSource.Method(Joining, "ClientJoiningState", "OfferKeepTrying");
        Assert.That(Statements(offer)[0], Is.EqualTo(Squash("if (!login.MayGoOn) return;")));
    }

    [Test]
    public void OfferKeepTrying_AsksThePolicyForAnUnattendedLogin()
    {
        // Review Focus 2: only a login the game can make by itself is offered.
        var body = Squash(ClientSource.Method(Joining, "ClientJoiningState", "OfferKeepTrying").ToString());
        Assert.That(body, Does.Contain("LogsInUnattended("));
        Assert.That(body, Does.Contain("login.NeedsProof"));
        Assert.That(body, Does.Contain(Squash("PinWaitSequence.IsPinWait(info.reason, info.keyedText)")));
        Assert.That(body, Does.Contain(Squash("info.pinWaitEligible =")));
    }

    [Test]
    public void ARefusal_HandsTheProvedKeyToThePolicy()
    {
        // Ruling 2: the key of a proved login reaches the policy, which saves it for a pin refusal with Remember on.
        var body = Squash(ClientSource.Method(Joining, "ClientJoiningState", "OnLoginRefused").ToString());
        Assert.That(body, Does.Contain(Squash(
            "policy.OnRefused(refusal.Value.Reason, refusal.Value.Text, login.TakeKeyToSave())")));
    }

    [Test]
    public void TheLiteNetDisconnect_CallsOfferKeepTryingAfterOfferGetMods()
    {
        var body = Squash(ClientSource.Method("Networking/NetworkingLiteNet.cs", "NetListener", "OnPeerDisconnected")
            .ToString());
        var refused = IndexIn(body, "joining.OnLoginRefused(bytes, ref info);");
        var getMods = IndexIn(body, "joining.OfferGetMods(ref info);");
        var keepTrying = IndexIn(body, "joining.OfferKeepTrying(ref info);");
        Assert.That(refused, Is.LessThan(keepTrying), "the proved key is saved before the policy is asked");
        Assert.That(getMods, Is.LessThan(keepTrying));
    }

    [Test]
    public void SessionDisconnectInfo_KeepsTheRawKeyedText()
    {
        var from = ClientSource.Root("Session/SessionDisconnectInfo.cs").DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "From" && m.ParameterList.Parameters.Count == 2);
        var keyed = from.Body!.Statements.OfType<IfStatementSyntax>()
            .Single(s => Squash(s.Condition.ToString()) == Squash("reason == MpDisconnectReason.GenericKeyed"));
        var body = Squash(keyed.Statement.ToString());
        Assert.That(body, Does.Contain(Squash("titleKey = reader.ReadString();")));
        Assert.That(body, Does.Contain(Squash("disconnectInfo.keyedText = titleKey;")));
    }

    [Test]
    public void TheSessionsDisconnect_PassesTheOfferToTheWindow()
    {
        var body = Squash(ClientSource.Method("Session/MultiplayerSession.cs", "MultiplayerSession", "Disconnected")
            .ToString());
        Assert.That(body, Does.Contain(Squash("pinWait = PinWaitRetrier.Offer(info, this)")));
    }

    [Test]
    public void TheWindowsAttempt_GoesThroughPinWaitRetrier()
    {
        const string window = "Windows/DisconnectedWindow.cs";
        var update = ClientSource.Method(window, "DisconnectedWindow", "WindowUpdate");
        // Minor 4: the window closes only when the attempt started.
        var attempt = update.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(s => Squash(s.Condition.ToString()) == Squash("PinWaitRetrier.StartAttempt()"));
        Assert.That(Squash(attempt.Statement.ToString()), Is.EqualTo(Squash("Close();")));
        Assert.That(attempt.Else, Is.Not.Null);
        Assert.That(Squash(attempt.Else!.ToString()), Does.Not.Contain("Close()"));

        var draw = ClientSource.Method(window, "DisconnectedWindow", "DrawButtons");
        var close = draw.Body!.Statements.OfType<IfStatementSyntax>()
            .Single(s => Squash(s.Condition.ToString()).Contains("buttonText.Translate()"));
        Assert.That(Squash(close.Statement.ToString()), Does.Contain(Squash("PinWaitRetrier.End();")));

        // Minor 2: the special button ends a running Keep trying too.
        var special = draw.Body.Statements.OfType<IfStatementSyntax>()
            .Single(s => Squash(s.Condition.ToString()) ==
                         Squash("Widgets.ButtonText(connectAsBtn, info.specialButtonTranslated)"));
        Assert.That(Squash(special.Statement.ToString()), Does.Contain(Squash("PinWaitRetrier.End();")));

        var drawText = Squash(draw.ToString());
        Assert.That(drawText, Does.Contain(Squash("PinWaitRetrier.Start()")));
        // The new button is drawn before the return for a window without a special button.
        Assert.That(drawText.IndexOf("PinWaitTexts.KeepTryingButton", StringComparison.Ordinal),
            Is.LessThan(IndexIn(drawText, "if (info.specialButtonTranslated == null) return;")));
    }

    private const string Retrier = "Session/PinWaitRetrier.cs";

    [Test]
    public void TheRetrier_KeepsCountingOnlyForADropDuringAJoin()
    {
        var offer = Squash(ClientSource.Method(Retrier, "PinWaitRetrier", "Offer").ToString());
        Assert.That(offer, Does.Contain(Squash(
            "var joining = session.client == null || session.client.State == ConnectionStateEnum.ClientJoining;")));
        Assert.That(offer, Does.Contain(Squash(
            "Sequence.OnDrop(info.pinWaitEligible, joining && PinWaitSequence.KeepsCounting(info.reason), ownAttempt, connect)")));
    }

    [Test]
    public void TheRetrier_CountsOnlyItsOwnAttempt()
    {
        // Important 1: the session identity of Reconnector. A join the player started by hand is not the last attempt's
        // session, so it ends a running sequence (PinWaitSequence.OnDrop with ownAttempt false).
        var offer = ClientSource.Method(Retrier, "PinWaitRetrier", "Offer");
        var body = Squash(offer.ToString());
        var adopt = IndexIn(body,
            "if (awaitingSession && !ReferenceEquals(session, droppedSession) && ReferenceEquals(session.connector, connector)) { lastAttemptSession = session; awaitingSession = false; }");
        var own = IndexIn(body,
            "var ownAttempt = lastAttemptSession != null && ReferenceEquals(session, lastAttemptSession);");
        Assert.That(adopt, Is.LessThan(own));
        Assert.That(own, Is.LessThan(IndexIn(body, "Sequence.OnDrop(")));
        Assert.That(body, Does.Contain(Squash("droppedSession = session;")));

        var start = Squash(ClientSource.Method(Retrier, "PinWaitRetrier", "StartAttempt").ToString());
        var reset = IndexIn(start, "lastAttemptSession = null; awaitingSession = true;");
        var connect = IndexIn(start, "ClientJoiningState.ReconnectFromGame(connector);");
        Assert.That(reset, Is.LessThan(connect));
        Assert.That(connect, Is.LessThan(IndexIn(start, "lastAttemptSession = Multiplayer.session;")));
        Assert.That(start, Does.Contain(Squash("if (connector == null || !Sequence.OnAttemptStarted()) return false;")));

        var end = Squash(ClientSource.Method(Retrier, "PinWaitRetrier", "End").ToString());
        Assert.That(end, Does.Contain(Squash("Sequence.End(); lastAttemptSession = null; awaitingSession = false;")));
    }

    [Test]
    public void ACleanJoin_EndsTheSequence()
    {
        var root = ClientSource.Root("Networking/State/ClientLoadingState.cs");
        var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => Squash(m.ToString()).Contains(Squash("connection.ChangeState(ConnectionStateEnum.ClientPlaying);")));
        var body = Squash(method.ToString());
        Assert.That(IndexIn(body, "PinWaitRetrier.OnJoined();"),
            Is.LessThan(IndexIn(body, "connection.ChangeState(ConnectionStateEnum.ClientPlaying);")));
    }
}

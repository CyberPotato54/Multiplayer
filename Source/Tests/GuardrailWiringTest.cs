namespace Tests;

/// <summary>
/// The client keeps the server's allowUnsafeActions from Server_ProtocolOk in its session (design 7.2). The session
/// is not saved and no simulation code reads it; the guards in Client/Guardrails do.
/// </summary>
[TestFixture]
public class GuardrailWiringTest
{
    [Test]
    public void TheClient_KeepsTheFlagInItsSession()
    {
        var body = ClientSource.Method("Networking/State/ClientJoiningState.cs", "ClientJoiningState", "HandleProtocolOk")
            .ToString();
        Assert.That(body, Does.Contain("Multiplayer.session.allowUnsafeActions = packet.allowUnsafeActions;"));
        var session = File.ReadAllText(ClientSource.File("Session/MultiplayerSession.cs"));
        Assert.That(session, Does.Contain("public bool allowUnsafeActions;"));
    }
}

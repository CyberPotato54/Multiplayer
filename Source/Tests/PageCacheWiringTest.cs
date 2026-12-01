using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin where the page cache is wired.
// PageCacheRulesTest runs the rules; PageServiceTest runs the server side.
[TestFixture]
public class PageCacheWiringTest
{
    private const string Playing = "Networking/State/ClientPlayingState.cs";
    private const string Cache = "Social/PageCache.cs";

    [Test]
    public void ThePlayingState_HandlesThePagePacketInItsOwnMethod()
    {
        var handler = ClientSource.Method(Playing, "ClientPlayingState", "HandlePage");

        Assert.That(handler.ParameterList.Parameters.Single().Type!.ToString(), Is.EqualTo("ServerPagePacket"));
        Assert.That(handler.AttributeLists.ToString(), Does.Contain("TypedPacketHandler"));
        Assert.That(ClientSource.Calls(handler), Is.EqualTo(new[] { "PageCache.OnPage" }));
    }

    [Test]
    public void ThePageHandler_IsNotTheChatHandler_AndTheChatHandlerIsLeftAlone()
    {
        var calls = ClientSource.Calls(ClientSource.Method(Playing, "ClientPlayingState", "HandlePage"));
        Assert.That(calls, Has.None.Contains("HandleChat"));

        var chat = ClientSource.Method(Playing, "ClientPlayingState", "HandleChat");
        Assert.That(ClientSource.Calls(chat), Has.None.Contains("PageCache"));

        var handlers = ClientSource.Methods(Playing, "ClientPlayingState")
            .Where(m => m.ParameterList.Parameters.Any(p => p.Type!.ToString() == "ServerPagePacket")).ToList();
        Assert.That(handlers, Has.Count.EqualTo(1));
    }

    [Test]
    public void Request_SendsTheRequestPacketOnlyOnAStandaloneServer()
    {
        // Request delegates to TryRequest, which holds the checks and the one send.
        Assert.That(ClientSource.Calls(ClientSource.Method(Cache, "PageCache", "Request")), Does.Contain("TryRequest"));
        var request = ClientSource.Method(Cache, "PageCache", "TryRequest");
        var text = request.ToString();

        Assert.That(text, Does.Contain("ConnectedToStandaloneServer"));
        Assert.That(text, Does.Contain("TryBeginRequest"));
        // The server drops a player that sends this packet before it is playing, so the state is checked first.
        Assert.That(text, Does.Contain("State: ConnectionStateEnum.ClientPlaying"));
        Assert.That(text.IndexOf("ClientPlaying", StringComparison.Ordinal),
            Is.LessThan(text.IndexOf("Multiplayer.Client.Send", StringComparison.Ordinal)));

        var sends = request.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "Multiplayer.Client.Send").ToList();
        Assert.That(sends, Has.Count.EqualTo(1));
        Assert.That(sends[0].ArgumentList.Arguments.ToString(), Does.Contain("new ClientPageRequestPacket("));

        // Both guards come before the send.
        var send = text.IndexOf("Multiplayer.Client.Send", StringComparison.Ordinal);
        Assert.That(text.IndexOf("ConnectedToStandaloneServer", StringComparison.Ordinal), Is.LessThan(send));
        Assert.That(text.IndexOf("TryBeginRequest", StringComparison.Ordinal), Is.LessThan(send));
    }

    [Test]
    public void ANewSession_StartsWithAnEmptyCache()
    {
        var rules = ClientSource.Method(Cache, "PageCache", "Rules").ToString();

        Assert.That(rules, Does.Contain("ReferenceEquals(held, session)"));
        Assert.That(rules, Does.Contain("new PageCacheRules("));

        // Get and OnPage both go through the session check, and read nothing when there is no session.
        foreach (var name in new[] { "Get", "OnPage" })
        {
            var method = ClientSource.Method(Cache, "PageCache", name).ToString();
            Assert.That(method, Does.Contain("Multiplayer.session"), name);
            Assert.That(method, Does.Contain("Rules(session)"), name);
        }
    }

    [Test]
    public void TheCacheKeepsTheSessionWeakly()
    {
        Assert.That(System.IO.File.ReadAllText(ClientSource.File(Cache)), Does.Contain("WeakReference<MultiplayerSession>"));
    }
}

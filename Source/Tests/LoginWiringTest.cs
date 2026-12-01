using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// The client cannot be referenced from this project, so its joining state cannot be built here (P10). These tests read
// its source and pin how the joining state and the two login windows are wired to ClientLoginSteps and the policy,
// whose behaviour ClientLoginStepsTest and ClientLoginPolicyTest cover.
[TestFixture]
public class LoginWiringTest
{
    private const string Joining = "Networking/State/ClientJoiningState.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static MethodDeclarationSyntax Handler(string name) =>
        ClientSource.Method(Joining, "ClientJoiningState", name);

    private static string[] Statements(MethodDeclarationSyntax method) =>
        method.Body!.Statements.Select(s => Squash(s.ToString())).ToArray();

    private static readonly string Gate = Squash("if (!login.MayGoOn) { LeaveNotProved(); return; }");

    [TestCase("HandleUsernameOk")]
    [TestCase("HandleInitDataRequest")]
    [TestCase("HandlePlannedModList")]
    [TestCase("HandleJoinData")]
    public void EachJoinHandler_FirstChecksThatTheServerProvedThePassword(string name)
    {
        // Review Focus 2: a server that skips Server_LoginResult makes the game leave before anything is saved or sent.
        Assert.That(Statements(Handler(name))[0], Is.EqualTo(Gate), name);
    }

    private static readonly string[] HandlerAttributes = ["TypedPacketHandler", "PacketHandler", "FragmentedPacketHandler"];

    /// <summary>An attribute's own name: the last part of a qualified name, without a trailing Attribute.</summary>
    private static string AttributeName(AttributeSyntax attribute)
    {
        var name = attribute.Name.ToString().Split('.').Last();
        return name.EndsWith("Attribute", StringComparison.Ordinal) ? name[..^"Attribute".Length] : name;
    }

    private static bool IsHandler(MethodDeclarationSyntax method) =>
        method.AttributeLists.SelectMany(a => a.Attributes).Any(a => HandlerAttributes.Contains(AttributeName(a)));

    /// <summary>The packet a handler method of the joining state takes, from its attribute or its packet type.</summary>
    private static Packets PacketOf(MethodDeclarationSyntax method)
    {
        var attributes = method.AttributeLists.SelectMany(a => a.Attributes).ToList();
        var named = attributes.SingleOrDefault(a => AttributeName(a) is "PacketHandler" or "FragmentedPacketHandler");
        if (named != null)
            return Enum.Parse<Packets>(named.ArgumentList!.Arguments[0].ToString().Split('.').Last());

        var typeName = method.ParameterList.Parameters.Single().Type!.ToString();
        var type = typeof(IPacket).Assembly.GetTypes().Single(t => t.Name == typeName);
        return type.GetCustomAttributes(typeof(PacketDefinitionAttribute), false).Cast<PacketDefinitionAttribute>()
            .Single().packet;
    }

    private static List<MethodDeclarationSyntax> HandlerMethods() =>
        ClientSource.Root(Joining).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Ancestors().OfType<TypeDeclarationSyntax>().First().Identifier.Text == "ClientJoiningState" &&
                        IsHandler(m))
            .ToList();

    private static MethodDeclarationSyntax Parse(string method) =>
        CSharpSyntaxTree.ParseText("class C { " + method + " }").GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single();

    [TestCase("[FragmentedPacketHandler(Packets.Server_WorldData)] void H(ByteReader r) { }", Packets.Server_WorldData)]
    [TestCase("[Multiplayer.Common.PacketHandler(Packets.Server_UsernameOk)] void H(ByteReader r) { }", Packets.Server_UsernameOk)]
    [TestCase("[PacketHandlerAttribute(Packets.Server_Disconnect)] void H(ByteReader r) { }", Packets.Server_Disconnect)]
    public void PacketOf_ReadsTheFragmentedAndQualifiedForms(string method, Packets expected) =>
        Assert.That(PacketOf(Parse(method)), Is.EqualTo(expected));

    [TestCase("[Multiplayer.Common.TypedPacketHandler] void H(ServerDisconnectPacket p) { }", true)]
    [TestCase("[TypedPacketHandlerAttribute] void H(ServerDisconnectPacket p) { }", true)]
    [TestCase("[FragmentedPacketHandler(Packets.Server_WorldData)] void H(ByteReader r) { }", true)]
    [TestCase("[Obsolete] void H() { }", false)]
    [TestCase("void H() { }", false)]
    public void IsHandler_RecognisesQualifiedAndSuffixedNames(string method, bool expected) =>
        Assert.That(IsHandler(Parse(method)), Is.EqualTo(expected));

    [Test]
    public void EveryHandlerOutsideTheAllowList_IsGated()
    {
        // The joining state's handlers, found in its source. The five that come before the proof are the allow-list in
        // ClientLoginSteps; every other one starts with the check, and GetPacketHandler filters them all as well.
        var handlers = HandlerMethods();
        Assert.That(handlers.Select(h => h.Identifier.Text), Does.Contain("HandleJoinData").And.Contain("HandleUsernameOk"));

        var allowed = new List<Packets>();
        foreach (var handler in handlers)
        {
            var packet = PacketOf(handler);
            if (ClientLoginSteps.ArrivesBeforeProof(packet))
            {
                allowed.Add(packet);
                continue;
            }

            Assert.That(Statements(handler)[0], Is.EqualTo(Gate), $"{handler.Identifier.Text} ({packet})");
        }

        Assert.That(allowed, Is.EquivalentTo(new[]
        {
            Packets.Server_Disconnect, Packets.Server_ProtocolOk, Packets.Server_Bootstrap, Packets.Server_LoginChallenge,
            Packets.Server_LoginResult
        }), "each packet that may come before the proof has its handler, and only those");
    }

    [Test]
    public void EveryPacket_PassesTheLoginFilter()
    {
        var method = ClientSource.Method(Joining, "ClientJoiningState", "GetPacketHandler");
        Assert.That(method.Modifiers.ToString(), Is.EqualTo("public override"));
        Assert.That(Statements(method), Is.EqualTo(new[]
        {
            Squash("return login.Filter(id, base.GetPacketHandler(id), LeaveNotProved);")
        }));
    }

    [Test]
    public void ABootstrap_IsReadOnlyAfterTheProof()
    {
        // Server_Bootstrap comes right after Server_ProtocolOk, before the challenge, so it is kept aside and read only
        // once the server proved the password.
        Assert.That(Statements(Handler("HandleBootstrap")), Is.EqualTo(new[]
        {
            Squash("pendingBootstrap = BootstrapServerState.FromPacket(packet);")
        }));
        var text = Squash(File.ReadAllText(ClientSource.File(Joining)));
        Assert.That(text, Does.Contain(Squash("private BootstrapServerState? ProvedBootstrap => login.MayGoOn ? pendingBootstrap : null;")));
        var join = Squash(Handler("HandleJoinData").ToString());
        Assert.That(join, Does.Not.Contain("pendingBootstrap"));
        Assert.That(join, Does.Contain("ProvedBootstrap"));
    }

    [Test]
    public void StartDownloading_ChecksTheProofBeforeTheWorldRequestOrAStateChange()
    {
        var join = Handler("HandleJoinData");
        var start = join.DescendantNodes().OfType<LocalFunctionStatementSyntax>()
            .Single(f => f.Identifier.Text == "StartDownloading");
        Assert.That(Squash(start.Body!.Statements[0].ToString()), Is.EqualTo(Gate));
    }

    [Test]
    public void ASecondProtocolOk_Leaves()
    {
        Assert.That(Statements(Handler("HandleProtocolOk"))[0],
            Is.EqualTo(Squash("if (!login.OnProtocolOk(packet.hasPassword)) { LeaveNotProved(); return; }")));
    }

    [Test]
    public void TheAcceptance_SavesOnlyTheProvedKey_AndDropsTheExchange()
    {
        var accepted = Statements(Handler("OnLoginAccepted"));
        Assert.That(accepted, Does.Contain(Squash("SavedLogins.Policy.OnAccepted(login.TakeKeyToSave());")));
        Assert.That(Statements(Handler("HandleUsernameOk"))[1], Is.EqualTo(Squash("OnLoginAccepted();")));
        Assert.That(Statements(Handler("HandleInitDataRequest"))[1], Is.EqualTo(Squash("OnLoginAccepted();")));
    }

    [Test]
    public void TheProtocolOk_ArmsTheCheck_AndSendsAStartForASavedOrRetriedLogin()
    {
        var body = Squash(Handler("HandleProtocolOk").ToString());
        Assert.That(body, Does.Contain(Squash("login.OnProtocolOk(packet.hasPassword)")));
        Assert.That(body.IndexOf(Squash("login.OnProtocolOk(packet.hasPassword)"), StringComparison.Ordinal),
            Is.LessThan(body.IndexOf("SavedLogins.Policy.OnProtocolOk", StringComparison.Ordinal)));
        Assert.That(body, Does.Contain(Squash(
            "case LoginSend.Saved: case LoginSend.Retry: BeginLogin(username, LoginIntent.Login, packet.loginMode, start.Secrets!); break;")));
        Assert.That(body, Does.Contain(Squash("case LoginSend.Bare: connection.Send(new ClientUsernamePacket(username)); break;")));
    }

    [Test]
    public void TheChallenge_IsAnsweredOnAWorker_AndTheProofSentFromTheMainThread()
    {
        var challenge = Handler("HandleLoginChallenge");
        Assert.That(challenge.AttributeLists.SelectMany(a => a.Attributes).Select(a => a.Name.ToString()),
            Does.Contain("TypedPacketHandler"));
        var body = Squash(challenge.ToString());
        Assert.That(body, Does.Contain(Squash("var exchange = login.TakeChallenge(); if (exchange == null) { LeaveNotProved(); return; }")));
        Assert.That(body, Does.Contain("System.Threading.Tasks.Task.Run("));
        Assert.That(body, Does.Contain(Squash("var proof = ClientLoginSteps.Answer(exchange, packet);")));
        Assert.That(body, Does.Contain(Squash("OnMainThread.Enqueue(() => OnProofReady(exchange, proof));")));
        Assert.That(body, Does.Not.Contain("exchange.Answer("), "the exchange's own Answer may throw");

        Assert.That(Statements(Handler("OnProofReady")), Is.EqualTo(new[]
        {
            Squash("if (!alive || connection.StateObj != this || Multiplayer.Client != connection) return;"),
            Squash("if (!login.OnAnswered(exchange)) return;"),
            Squash("if (proof == null) { LeaveNotProved(); return; }"),
            Squash("connection.Send(proof.Value);")
        }));
    }

    [Test]
    public void TheResult_IsChecked_AndAFailedCheckLeaves()
    {
        var result = Handler("HandleLoginResult");
        Assert.That(result.AttributeLists.SelectMany(a => a.Attributes).Select(a => a.Name.ToString()),
            Does.Contain("TypedPacketHandler"));
        Assert.That(Statements(result), Is.EqualTo(new[] { Squash("if (!login.OnResult(packet)) LeaveNotProved();") }));
    }

    [Test]
    public void LeaveNotProved_ShowsTheLine_SavesNothing_AndStops()
    {
        var leave = Handler("LeaveNotProved");
        Assert.That(Statements(leave).Take(2), Is.EqualTo(new[]
        {
            Squash("if (login.Abandoned) return;"),
            Squash("login.Abandon();")
        }), "it runs once and closes the login for good");
        var body = Squash(leave.ToString());
        Assert.That(body, Does.Not.Contain("OnProtocolOk"));
        Assert.That(body, Does.Contain(Squash("pendingBootstrap = null;")));
        Assert.That(body, Does.Contain(Squash("SavedLogins.Policy.OnNotProved();")));
        Assert.That(body, Does.Contain(Squash("titleTranslated = ClientLoginPolicy.ServerNotProvedLine")));
        Assert.That(body, Does.Contain(Squash("Multiplayer.StopMultiplayer();")));
        Assert.That(body, Does.Not.Contain("Log."), "no log line");
        Assert.That(body, Does.Not.Contain("OnAccepted"));
    }

    [Test]
    public void TheExchangeIsBuiltWithoutThrowing()
    {
        var begin = ClientSource.Root(Joining).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "BeginLogin" && m.ParameterList.Parameters.Count == 4);
        var body = Squash(begin.ToString());
        Assert.That(body, Does.Contain(Squash("ClientLoginSteps.NewExchange(name, intent, mode, secrets);")));
        Assert.That(body, Does.Contain(Squash("if (exchange == null) { LeaveNotProved(); return; }")));
        Assert.That(body, Does.Not.Contain("new ClientLoginExchange("));
    }

    [Test]
    public void TheLoginWindow_SendsAStartOfTheFormsIntent()
    {
        var body = Squash(ClientSource.Method("Windows/LoginWindow.cs", "LoginWindow", "Connect").ToString());
        Assert.That(body, Does.Contain(Squash("secrets = policy.BuildPlain(text);")));
        Assert.That(body, Does.Contain(Squash("secrets = policy.BuildSet(serverPassword, newPassword);")));
        Assert.That(body, Does.Contain(Squash("secrets = policy.BuildChange(password, newPassword);")));
        Assert.That(body, Does.Contain(Squash("policy.OnSent(form, text, remember);")));
        Assert.That(body, Does.Contain(Squash(
            "(client.StateObj as ClientJoiningState)?.BeginLogin(name, ClientLoginPolicy.IntentOf(form), serverMode, secrets);")));
        Assert.That(body, Does.Not.Contain("ClientUsernamePacket"));
    }

    [Test]
    public void TheHostedGamesPasswordWindow_SendsALoginStart()
    {
        var body = Squash(ClientSource.Method("Windows/GamePasswordWindow.cs", "GamePasswordWindow", "Accept").ToString());
        Assert.That(body, Does.Contain(Squash("var secrets = new LoginSecrets(Password: curText);")));
        Assert.That(body, Does.Contain(Squash(
            "(Multiplayer.Client?.StateObj as ClientJoiningState)?.BeginLogin(username, LoginIntent.Login, LoginMode.Unspecified, secrets);")));
        Assert.That(body, Does.Not.Contain("ClientUsernamePacket"));
    }

    [Test]
    public void NoClientFile_SendsAPasswordInTheUsernamePacket()
    {
        var clientDir = new FileInfo(ClientSource.File(Joining)).Directory!.Parent!.Parent!.FullName;
        var files = Directory.EnumerateFiles(clientDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)).ToList();
        Assert.That(files, Has.Some.EndsWith("LoginWindow.cs"));
        foreach (var file in files)
        {
            var root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
            foreach (var creation in root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                         .Where(c => c.Type.ToString() == "ClientUsernamePacket"))
                Assert.That(creation.ArgumentList!.Arguments, Has.Count.EqualTo(1), file);
        }
    }

    [Test]
    public void TheSteamSendFailure_ShowsNoBytesOfALoginPacket()
    {
        // ShowsNoBytes covers the login packets and Client_BootstrapSettings (fix wave item 2).
        var body = Squash(ClientSource.Method("Networking/NetworkingSteam.cs", "SteamBaseConn", "SendRawSteam").ToString());
        var check = body.IndexOf(Squash("ConnectionBase.ShowsNoBytes((Packets)(raw[1] & 0x3F))"), StringComparison.Ordinal);
        Assert.That(check, Is.GreaterThan(0));
        Assert.That(check, Is.LessThan(body.IndexOf("ToHexString", StringComparison.Ordinal)));
    }
}

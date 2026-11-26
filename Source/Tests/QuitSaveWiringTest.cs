using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin where the quit save of item 4
// part 1 is wired. The rig and the owner check run the code.
[TestFixture]
public class QuitSaveWiringTest
{
    [Test]
    public void TryBegin_SendsTheQuitReason_NotTheSaveReason()
    {
        var method = ClientSource.Method("Session/QuitSave.cs", "QuitSave", "TryBegin");
        var requests = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "Autosaving.SendAutosavingRequest").ToList();

        Assert.That(requests, Has.Count.EqualTo(1));
        Assert.That(requests[0].ArgumentList.Arguments.ToString(), Is.EqualTo("JoinPointRequestReason.Quit"));
    }

    [Test]
    public void TheServersAnswerPacket_GoesToTheQuitSaveFlow()
    {
        var handler = ClientSource.Method("Networking/State/ClientPlayingState.cs", "ClientPlayingState", "HandleQuitSave");

        Assert.That(handler.ParameterList.Parameters.Single().Type!.ToString(), Is.EqualTo("ServerQuitSavePacket"));
        Assert.That(handler.AttributeLists.ToString(), Does.Contain("TypedPacketHandler"));
        Assert.That(ClientSource.Calls(handler), Is.EqualTo(new[] { "QuitSave.NotifyAnswer" }));

        var notify = ClientSource.Calls(ClientSource.Method("Session/QuitSave.cs", "QuitSave", "NotifyAnswer"));
        Assert.That(notify, Does.Contain(".OnAnswer"));
    }

    [Test]
    public void TheFlowEndsOnReadyToLeave_NotOnTheSendQueue()
    {
        var update = ClientSource.Method("Session/QuitSave.cs", "QuitSave", "Update");
        var calls = ClientSource.Calls(update);

        Assert.That(calls, Does.Contain("flow.ReadyToLeave"));
        Assert.That(ClientSource.File("Session/QuitSave.cs"), Does.Not.Contain("GetPacketsCountInReliableQueue"));
    }

    [Test]
    public void TheGate_IsInstalledAtStart_AndAsksTheDecision()
    {
        var start = ClientSource.Root("MultiplayerStatic.cs");
        Assert.That(ClientSource.Calls(start), Does.Contain("QuitSave.InstallGate"));

        var install = ClientSource.Method("Session/QuitSave.cs", "QuitSave", "InstallGate");
        Assert.That(install.ToString(), Does.Contain("Application.wantsToQuit += OnWantsToQuit"));

        var gate = ClientSource.Method("Session/QuitSave.cs", "QuitSave", "OnWantsToQuit");
        Assert.That(ClientSource.Calls(gate), Does.Contain("QuitGate.Decide"));
        // Any exception lets the quit through.
        var catches = gate.DescendantNodes().OfType<CatchClauseSyntax>().ToList();
        Assert.That(catches, Has.Count.EqualTo(1));
        Assert.That(catches[0].Block.DescendantNodes().OfType<ReturnStatementSyntax>().Single().Expression!.ToString(),
            Is.EqualTo("true"));
    }

    // A Quit never draws a chat refusal. The only refusal line that can arrive while the flow is Requested answers a
    // Save request of an autosave, and it must not end the quit's flow while the server runs the quit's join point.
    [Test]
    public void Update_FeedsNoChatLinesToTheFlow()
    {
        var calls = ClientSource.Calls(ClientSource.Method("Session/QuitSave.cs", "QuitSave", "Update"));
        Assert.That(calls, Has.None.Contains("OnChatLine"));
        Assert.That(calls, Has.None.Contains("FirstNewIndex"));
        Assert.That(ClientSource.File("Session/QuitSave.cs"), Does.Not.Contain("lastSeen"));
    }

    // Unity 2022.3 sends MonoBehaviour.OnApplicationQuit even when Application.wantsToQuit returned false (Unity
    // UUM-32027). The gate refuses a quit to show the leave list or to run the quit save, so the session must not stop
    // there. Rig A S0-1 on ce38c18: the gate refused, OnApplicationQuit stopped the session, and Leave anyway found no
    // session and quit with no quit save. Application.quitting comes only when the quit goes on.
    [Test]
    public void TheSessionStopsOnQuitting_NotOnOnApplicationQuit()
    {
        var clientDir = Path.GetDirectoryName(ClientSource.File("OnMainThread.cs"))!;
        foreach (var path in Directory.EnumerateFiles(clientDir, "*.cs", SearchOption.AllDirectories))
        {
            var root = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
            var behaviours = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Where(c => c.BaseList?.Types.Any(t => t.ToString() is "MonoBehaviour" or "UnityEngine.MonoBehaviour")
                            == true);
            foreach (var behaviour in behaviours)
                Assert.That(behaviour.Members.OfType<MethodDeclarationSyntax>()
                        .Where(m => m.Identifier.Text == "OnApplicationQuit"), Is.Empty,
                    $"{behaviour.Identifier.Text} in {path} has OnApplicationQuit");
        }

        var main = ClientSource.Root("OnMainThread.cs");
        Assert.That(main.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Select(a => a.ToString()), Does.Contain("Application.quitting += OnQuitting"));
        var quitting = ClientSource.Method("OnMainThread.cs", "OnMainThread", "OnQuitting");
        Assert.That(ClientSource.Calls(quitting),
            Does.Contain("Multiplayer.StopMultiplayer").And.Contain("JittedMethods.OnApplicationQuit"));
        var awake = ClientSource.Method("OnMainThread.cs", "OnMainThread", "Awake");
        Assert.That(awake.ToString(), Does.Contain("Application.quitting += OnQuitting"));
    }

    [Test]
    public void Finish_MarksTheLeaveBeforeItQuitsToTheOs()
    {
        var finish = ClientSource.Method("Session/QuitSave.cs", "QuitSave", "Finish");
        var text = finish.ToString();

        var leaving = text.IndexOf("leaving = true", StringComparison.Ordinal);
        var shutdown = text.IndexOf("Root.Shutdown()", StringComparison.Ordinal);
        Assert.That(leaving, Is.GreaterThanOrEqualTo(0));
        Assert.That(shutdown, Is.GreaterThan(leaving));
    }
}

using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;

namespace Tests;

// The client cannot be referenced from this project. These tests read the bootstrap window's source and pin that the
// world it creates takes async time, multifaction and time control from the server's packet and never from the game's
// remembered Host window settings (the owner's first upload of 2026-11-20), that the window shows those rules above
// its create button, and that a refusal from the server brings the button back with the reason.
[TestFixture]
public class BootstrapWindowWiringTest
{
    private const string Window = "Windows/BootstrapConfiguratorWindow.cs";
    private const string Flow = "Windows/BootstrapConfiguratorWindow.BootstrapFlow.cs";
    private const string Type = "BootstrapConfiguratorWindow";

    private static readonly string[] Rules = ["asyncTime", "multifaction", "timeControl"];

    [Test]
    public void HostedSave_DoesNotTakeTheRulesFromTheRememberedSettings()
    {
        var method = ClientSource.Method(Flow, Type, "StartHostedBootstrapSaveCreation");

        var hostSettings = method.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Single(o => o.Type.ToString() == "ServerSettings");
        var initialized = hostSettings.Initializer!.Expressions.OfType<AssignmentExpressionSyntax>()
            .Select(a => a.Left.ToString()).ToList();
        Assert.That(initialized, Does.Contain("gameName"), "the initializer is the one of the hosted game");
        Assert.That(initialized.Intersect(Rules), Is.Empty, "the initializer sets no world rule");

        foreach (var file in new[] { Window, Flow })
        {
            var reads = ClientSource.Root(file).DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Select(m => m.ToString())
                .Where(m => Rules.Any(rule => m == $"settings.{rule}"))
                .ToList();
            Assert.That(reads, Is.Empty, $"{file} reads no world rule from the window's own settings");
        }
    }

    [Test]
    public void HostedSave_AppliesTheServersRulesBeforeHosting()
    {
        var method = ClientSource.Method(Flow, Type, "StartHostedBootstrapSaveCreation");

        // if (serverRules is not { } rules) { ... return; }
        var guard = method.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => i.Condition.ToString() == "serverRules is not { } rules");
        Assert.That(guard.Statement.DescendantNodes().OfType<ReturnStatementSyntax>().Any(), Is.True,
            "without the server's rules no game is hosted");

        var invocations = method.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();
        var apply = invocations.Single(i => i.Expression.ToString() == "rules.ApplyTo");
        Assert.That(apply.ArgumentList.Arguments.Single().ToString(), Is.EqualTo("hostSettings"));
        var host = invocations.Single(i => i.Expression.ToString() == "HostWindow.HostProgrammatically");
        Assert.That(host.ArgumentList.Arguments.Single().ToString(), Is.EqualTo("hostSettings"));
        Assert.That(apply.SpanStart, Is.LessThan(host.SpanStart), "the rules are applied before the game is hosted");

        // Nothing else in the method sets a world rule of the hosted game.
        var later = method.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Select(a => a.Left.ToString())
            .Where(left => Rules.Any(rule => left.EndsWith("." + rule) || left == rule))
            .ToList();
        Assert.That(later, Is.Empty);
        Assert.That(guard.SpanStart, Is.LessThan(apply.SpanStart));
    }

    [Test]
    public void FromPacket_KeepsTheRulesAndTheRefusal()
    {
        var method = ClientSource.Method("Session/BootstrapServerState.cs", "BootstrapServerState", "FromPacket");

        var arguments = method.DescendantNodes().OfType<ArgumentSyntax>().Select(a => a.ToString()).ToList();
        Assert.That(arguments, Does.Contain("packet.rules"));
        Assert.That(arguments.Any(a => a.StartsWith("packet.refusal")), Is.True);
    }

    [Test]
    public void ApplyBootstrapState_TakesTheRulesAndShowsARefusal()
    {
        var method = ClientSource.Method(Window, Type, "ApplyBootstrapState");
        var firstReturn = method.DescendantNodes().OfType<ReturnStatementSyntax>().First().SpanStart;

        var takesRules = method.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Single(a => a.Left.ToString() == "serverRules");
        Assert.That(takesRules.Right.ToString(), Is.EqualTo("state.Rules"));
        Assert.That(takesRules.SpanStart, Is.LessThan(firstReturn), "every packet updates the rules");

        var refused = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "OnSaveRefused");
        Assert.That(refused.ArgumentList.Arguments.Select(a => a.ToString()), Is.EqualTo(new[]
        {
            "state.Refusal", "canCreateAgain: state.RequiresSaveUpload && state.Rules != null"
        }));
        Assert.That(refused.SpanStart, Is.LessThan(firstReturn), "a refusal is handled whatever the window was doing");
    }

    // The game is created while disconnected, so leaving bootstrap mode must not forget the server's rules.
    [Test]
    public void ServerRules_AreSetOnlyFromThePacket()
    {
        foreach (var file in new[] { Window, Flow, "Windows/BootstrapConfiguratorWindow.SettingsUi.cs" })
        {
            var writers = ClientSource.Root(file).DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Where(a => a.Left.ToString() == "serverRules")
                .Select(a => a.Ancestors().OfType<MethodDeclarationSyntax>().First().Identifier.Text)
                .ToList();
            Assert.That(writers, Is.EqualTo(file == Window ? new[] { "ApplyBootstrapState" } : Array.Empty<string>()), file);
        }
    }

    [Test]
    public void OnSaveRefused_BringsTheCreateButtonBackWithTheReason()
    {
        var method = ClientSource.Method(Flow, Type, "OnSaveRefused");
        var assignments = method.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .ToDictionary(a => a.Left.ToString(), a => a.Right.ToString());

        // ShouldShowGenerateMapControls needs these off, and the refused save must not be uploaded again.
        foreach (var flag in new[]
                 {
                     "isUploadingSave", "saveReady", "saveGenerationStarted", "saveUploadAutoStarted", "bootstrapSaveQueued",
                     "closeBootstrapModeOnDisconnect"
                 })
            Assert.That(assignments.GetValueOrDefault(flag), Is.EqualTo("false"), flag);
        Assert.That(assignments.GetValueOrDefault("pendingUploadState"), Is.EqualTo("null"));
        Assert.That(assignments.GetValueOrDefault("savedReplayPath"), Is.EqualTo("null"));
        Assert.That(assignments.GetValueOrDefault("saveUploadStatus"),
            Is.EqualTo("BootstrapTexts.Refused(reason, canCreateAgain)"));

        var controls = ClientSource.Method(Flow, Type, "ShouldShowGenerateMapControls").ExpressionBody!.Expression.ToString();
        foreach (var flag in new[] { "!saveGenerationStarted", "!saveReady", "!isUploadingSave", "saveUploadRequestedByServer" })
            Assert.That(controls, Does.Contain(flag));
    }

    [Test]
    public void CreateButton_NeedsTheServersRules()
    {
        var button = ClientSource.Method(Flow, Type, "ShouldShowGenerateMapButton").ExpressionBody!.Expression.ToString();
        Assert.That(button, Is.EqualTo("ShouldShowGenerateMapControls() && serverRules != null"));

        var start = ClientSource.Method(Flow, Type, "StartVanillaNewColonyFlow");
        var first = start.Body!.Statements.First() as IfStatementSyntax;
        Assert.That(first?.Condition.ToString(), Is.EqualTo("serverRules == null"));
        Assert.That(first!.Statement.ToString(), Is.EqualTo("return;"));
    }

    [Test]
    public void GenerateMapStep_ShowsTheRulesAboveTheCreateButton()
    {
        var draw = ClientSource.Method(Flow, Type, "DrawGenerateMap");
        var invocations = draw.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();

        var rules = invocations.Single(i => i.Expression.ToString() == "DrawWorldRules");
        var shown = rules.Ancestors().OfType<IfStatementSyntax>().First();
        Assert.That(shown.Condition.ToString(), Is.EqualTo("ShouldShowGenerateMapControls()"));

        var button = invocations.Single(i => i.Expression.ToString() == "Widgets.ButtonText");
        Assert.That(button.ArgumentList.Arguments.Last().ToString(), Is.EqualTo("BootstrapTexts.CreateButton"));
        Assert.That(rules.SpanStart, Is.LessThan(button.SpanStart));

        var text = ClientSource.Method(Flow, Type, "WorldRulesText").ExpressionBody!.Expression.ToString();
        Assert.That(text, Is.EqualTo("serverRules is { } rules ? BootstrapTexts.RulesBlock(rules) : BootstrapTexts.NoRules"));
        Assert.That(ClientSource.Calls(ClientSource.Method(Flow, Type, "DrawWorldRules")), Does.Contain("WorldRulesText"));

        // The window's height counts the block it draws.
        Assert.That(ClientSource.Calls(ClientSource.Method(Flow, Type, "GetGenerateMapStepHeight")),
            Does.Contain("WorldRulesHeight"));
    }

    [Test]
    public void Texts_OfTheRulesBlockAndTheRefusal()
    {
        Assert.That(BootstrapTexts.RulesBlock(new BootstrapWorldRules(true, true, TimeControl.EveryoneControls)), Is.EqualTo(
            "The server's settings give the new world these rules:\n" +
            "Async time: on\n" +
            "Multifaction: on\n" +
            "Time control: Everyone controls\n" +
            "The world keeps them for good. To change them, edit settings.toml on the server and restart it before you " +
            "create the game."));

        Assert.That(BootstrapTexts.Refused("The world has async time off and this server's settings say on.", true), Is.EqualTo(
            "The server did not take the world. The world has async time off and this server's settings say on. " +
            "Nothing was stored on the server. Press \"Create game and upload save\" to create the world again."));
        Assert.That(BootstrapTexts.Refused("The server already holds a world.", false), Is.EqualTo(
            "The server did not take the world. The server already holds a world. Nothing was stored on the server."));

        Assert.That(BootstrapTexts.NoRules, Does.StartWith("This server did not send its world rules"));
    }

    // The window that asks for the one shared server password has its own heading. "Log in" stays the heading of the
    // personal login.
    [Test]
    public void LoginWindow_TakesItsLogInHeadingFromTheServersLoginMode()
    {
        var method = ClientSource.Method("Windows/LoginWindow.cs", "LoginWindow", "DoWindowContents");
        var heading = method.DescendantNodes().OfType<SwitchExpressionSyntax>()
            .First(s => s.GoverningExpression.ToString() == "mode");

        var arms = heading.Arms.ToDictionary(a => a.Pattern.ToString(), a => a.Expression.ToString());
        Assert.That(arms["LoginWindowMode.SetUp"], Is.EqualTo("\"Set up my login\""));
        Assert.That(arms["LoginWindowMode.Change"], Is.EqualTo("\"Change my password\""));
        Assert.That(arms["_"], Is.EqualTo("ClientLoginPolicy.LayoutFor(serverMode).Title"));
    }
}

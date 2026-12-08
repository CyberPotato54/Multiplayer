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

        var buttons = invocations.Where(i => i.Expression.ToString() == "Widgets.ButtonText").ToList();
        Assert.That(buttons.Select(b => b.ArgumentList.Arguments.Last().ToString()),
            Is.EqualTo(new[] { "BootstrapTexts.CreateButton", "BootstrapTexts.UseExistingSave" }));
        var button = buttons[0];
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
            "Colony difficulty: Colonies choose\n" +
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

    [Test]
    public void TheWindowPicker_CallsApplyFlat_AndWritesNoRuleFromTheServersRules()
    {
        var calls = ClientSource.Root("Windows/BootstrapConfiguratorWindow.SettingsUi.cs")
            .DescendantNodes().OfType<InvocationExpressionSyntax>().Select(i => i.Expression.ToString()).ToList();

        Assert.That(calls, Does.Contain("SettingsPresets.ApplyFlat"));
        Assert.That(ClientSource.Root("Windows/BootstrapConfiguratorWindow.SettingsUi.cs").ToString(),
            Does.Not.Contain("serverRules"));
    }

    // Item 1 of the scale stream: the window opens on Drop-in world, so a click-through server reads the safe setup (only the wait rule is active until accounts and owned colonies are on).
    [Test]
    public void TheConstructor_OpensOnTheDropInPlayStyle()
    {
        var ctor = ClientSource.Root(Window).DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Single(c => c.Identifier.Text == Type).ToString();

        Assert.That(ctor, Does.Contain("SettingsPresets.ApplyFlat(settings, \"dropin\")"));
        Assert.That(ctor, Does.Not.Contain("settings.preset = \"\";"));
    }

    [Test]
    public void TheSettingsStepHeight_CountsThePlayStyleRow()
    {
        var height = ClientSource.Method(Window, Type, "GetSettingsStepHeight").ToString();

        Assert.That(height, Does.Contain("contentHeight += 36f"));
        var draw = ClientSource.Method("Windows/BootstrapConfiguratorWindow.SettingsUi.cs", Type, "DrawSettings").ToString();
        Assert.That(draw, Does.Contain("DrawPresetRow(entry.Height(30f))").And.Contain("entry.Down(36f)"));
    }

    // ---- starting the world from a single-player save (F5) ----

    [Test]
    public void DrawGenerateMap_DrawsTheSavePicker_InsideTheControlsBlock()
    {
        var method = ClientSource.Method(Flow, Type, "DrawGenerateMap");
        var call = method.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(i => i.Expression.ToString() == "DrawSavePicker");
        var guard = call.Ancestors().OfType<IfStatementSyntax>().Select(i => i.Condition.ToString()).ToList();
        Assert.That(guard, Does.Contain("ShouldShowGenerateMapControls()"));
        Assert.That(ClientSource.Method(Flow, Type, "DrawSavePicker"), Is.Not.Null);
    }

    [Test]
    public void StartExistingSaveFlow_LoadsTheSaveAsTheHostWindowDoes_AndTakesTheSameWaitingSteps()
    {
        var method = ClientSource.Method(Flow, Type, "StartExistingSaveFlow");
        var calls = ClientSource.Calls(method);

        Assert.That(calls, Does.Contain("ReloadDisposal.QueueDisposeCurrentGame"));
        Assert.That(calls, Does.Contain("MemoryUtility.ClearAllMapsAndWorld"));
        Assert.That(calls, Does.Contain("LongEventHandler.ExecuteWhenFinished"));
        Assert.That(calls, Does.Not.Contain("PageUtility.StitchedPages"));

        var creations = method.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Select(o => o.Type.ToString()).ToList();
        Assert.That(creations, Does.Contain("Game"));
        Assert.That(creations, Does.Contain("BootstrapCoordinator"));
        var initializers = method.DescendantNodes().OfType<AssignmentExpressionSyntax>().Select(a => a.Left.ToString()).ToList();
        Assert.That(initializers, Does.Contain("gameToLoad"));

        var assignments = method.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .ToDictionary(a => a.Left.ToString(), a => a.Right.ToString(), StringComparer.Ordinal);
        Assert.That(assignments["AwaitingBootstrapMapInit"], Is.EqualTo("true"));
        Assert.That(assignments["usingExistingSave"], Is.EqualTo("true"));
        Assert.That(assignments["saveUploadStatus"], Is.EqualTo("BootstrapTexts.LoadingSave"));

        // The coordinator is added after the load finishes, inside ExecuteWhenFinished.
        var whenFinished = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "LongEventHandler.ExecuteWhenFinished");
        var coordinator = method.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Single(o => o.Type.ToString() == "BootstrapCoordinator");
        Assert.That(whenFinished.Span.Contains(coordinator.Span), Is.True);
        Assert.That(ClientSource.Method(Flow, Type, "StartExistingSaveFlow").ParameterList.Parameters.Single().Type!.ToString(),
            Is.EqualTo("SaveFile"));
    }

    [Test]
    public void StartVanillaNewColonyFlow_KeepsItsOwnSteps_AndSaysItIsNotAnExistingSave()
    {
        var method = ClientSource.Method(Flow, Type, "StartVanillaNewColonyFlow");
        var calls = ClientSource.Calls(method);
        Assert.That(calls, Does.Contain("PageUtility.StitchedPages"));
        Assert.That(calls, Does.Not.Contain("ReloadDisposal.QueueDisposeCurrentGame"));
        Assert.That(calls, Does.Not.Contain("LongEventHandler.QueueLongEvent"));
        var assignments = method.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .ToDictionary(a => a.Left.ToString(), a => a.Right.ToString(), StringComparer.Ordinal);
        Assert.That(assignments["usingExistingSave"], Is.EqualTo("false"));
        Assert.That(assignments["saveUploadStatus"], Is.EqualTo("\"Generating map...\""));
    }

    [Test]
    public void TheColonistWait_SaysNoColonist_AfterThirtySeconds_OnlyForAnExistingSave()
    {
        var text = ClientSource.Method(Flow, Type, "WaitForControllableColonists").ToString();
        Assert.That(text, Does.Contain("usingExistingSave && noColonistWaitSeconds >= NoColonistSeconds"));
        Assert.That(text, Does.Contain("BootstrapTexts.NoColonist"));
        Assert.That(File.ReadAllText(ClientSource.File(Flow)), Does.Contain("NoColonistSeconds = 30f"));
    }

    [Test]
    public void ThePicker_UsesTheModCheckAndTheSaveReader()
    {
        var calls = ClientSource.Calls(ClientSource.Method(Flow, Type, "DrawSavePicker"));
        Assert.That(calls, Does.Contain("SaveChoice.ModsDiffer"));
        Assert.That(calls, Does.Contain("StartExistingSaveFlow"));
        Assert.That(ClientSource.Calls(ClientSource.Method(Flow, Type, "DrawGenerateMap")), Does.Contain("saveReader.StartReading"));
    }

    // The flow file already sets the time speed once (it pauses a freshly loaded game), so the whole file cannot pass the
    // guard. The members this feature added are held to it.
    [Test]
    public void TheNewMembers_AreInterfaceOnly()
    {
        foreach (var name in new[] { "StartExistingSaveFlow", "DrawSavePicker", "SavePickerHeight" })
            Assert.That(InterfaceOnly.Violations(ClientSource.Method(Flow, Type, name).ToString()), Is.Empty, name);
    }
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;

namespace Tests;

/// <summary>
/// ODY-10 (v0.1.3 DLC small items): The Gravship scenario cannot be picked for a new colony while the server does not allow
/// unsafe actions, because the scenario's point is a gravship launch that is greyed out. The rule keys on the ScenarioDef's
/// defName, so it holds in every language. The scenario list greys the entry, and the creation command refuses the scenario
/// on every PC with the same verdict, so a modified game that sends the command anyway gets nothing. The page and the command
/// are client files, so those tests read the syntax.
/// </summary>
[TestFixture]
public class ScenarioGuardTest
{
    private const string PageFile = "Factions/Page_SelectScenario_Multifaction.cs";
    private const string CreatorFile = "Factions/FactionCreator.cs";

    private static string Squash(SyntaxNode node) =>
        string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    // ---- the rule ----

    [Test]
    public void TheGravship_IsBlockedWithTheFlagOff_AndAWarningWithItOn()
    {
        Assert.That(ScenarioGuard.Kind("TheGravship", allowed: false), Is.EqualTo(ScenarioKind.Blocked));
        Assert.That(ScenarioGuard.Kind("TheGravship", allowed: true), Is.EqualTo(ScenarioKind.Warn));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TheAnomaly_IsAWarningEitherWay(bool allowed) =>
        Assert.That(ScenarioGuard.Kind("TheAnomaly", allowed), Is.EqualTo(ScenarioKind.Warn));

    [TestCase("Crashlanded")]
    [TestCase("")]
    [TestCase(null)]
    [TestCase("The Gravship")]
    public void AnyOtherDef_IsNone_AndTheTranslatedNameIsNotTheKey(string? defName)
    {
        Assert.That(ScenarioGuard.Kind(defName, allowed: false), Is.EqualTo(ScenarioKind.None));
        Assert.That(ScenarioGuard.Kind(defName, allowed: true), Is.EqualTo(ScenarioKind.None));
    }

    [Test]
    public void TheCommand_RefusesOnlyABlockedScenario()
    {
        Assert.That(ScenarioGuard.Refuses("TheGravship", allowed: false), Is.True);
        Assert.That(ScenarioGuard.Refuses("TheGravship", allowed: true), Is.False);
        Assert.That(ScenarioGuard.Refuses("TheAnomaly", allowed: false), Is.False);
        Assert.That(ScenarioGuard.Refuses(null, allowed: false), Is.False);
    }

    // M3: a creation that names no scenario gets the world's own scenario. It is refused, as the named case is, when that
    // scenario carries the Gravship arrival or the pursuing mechanoids and the server does not allow unsafe actions;
    // otherwise it is allowed as before. A named scenario ignores the world's.
    [Test]
    public void ACreationThatNamesNoScenario_IsRefused_OnlyWhenTheWorldsScenarioIsBlockedAndTheFlagIsOff()
    {
        Assert.That(ScenarioGuard.Refuses(null, allowed: false, worldScenarioBlocked: true), Is.True);
        Assert.That(ScenarioGuard.Refuses(null, allowed: true, worldScenarioBlocked: true), Is.False);
        Assert.That(ScenarioGuard.Refuses(null, allowed: false, worldScenarioBlocked: false), Is.False);
        Assert.That(ScenarioGuard.Refuses(null, allowed: true, worldScenarioBlocked: false), Is.False);
    }

    [Test]
    public void ANamedScenario_IsJudgedByItsDef_NotByTheWorldsScenario()
    {
        Assert.That(ScenarioGuard.Refuses("Crashlanded", allowed: false, worldScenarioBlocked: true), Is.False);
        Assert.That(ScenarioGuard.Refuses("TheAnomaly", allowed: false, worldScenarioBlocked: true), Is.False);
        Assert.That(ScenarioGuard.Refuses("TheGravship", allowed: false, worldScenarioBlocked: false), Is.True);
        Assert.That(ScenarioGuard.Refuses("TheGravship", allowed: true, worldScenarioBlocked: true), Is.False);
    }

    [Test]
    public void ThePicksEffectiveValue_IgnoresTheWorldsScenario() =>
        Assert.That(ScenarioGuard.Effective(null, allowed: false, "Crashlanded"), Is.Null);

    // M6: the sidebar keeps the player's pick, and a pick that has become blocked is replaced at once, so the player learns
    // at the first page and not at the last.
    [Test]
    public void ABlockedPick_IsReplacedByTheFallback_AnythingElseIsKept()
    {
        Assert.That(ScenarioGuard.Effective("TheGravship", allowed: false, "Crashlanded"), Is.EqualTo("Crashlanded"));
        Assert.That(ScenarioGuard.Effective("TheGravship", allowed: true, "Crashlanded"), Is.EqualTo("TheGravship"));
        Assert.That(ScenarioGuard.Effective("TheAnomaly", allowed: false, "Crashlanded"), Is.EqualTo("TheAnomaly"));
        Assert.That(ScenarioGuard.Effective(null, allowed: false, "Crashlanded"), Is.Null);
    }

    [Test]
    public void TheSidebarsPick_IsNeverABlockedScenario_WhateverReadsIt()
    {
        var root = ClientSource.Root("Factions/FactionSidebar.cs");
        var sidebar = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "FactionSidebar");

        // chosenScenario is a property, so every read (the label, the pages through ChosenScenario, the chooser, the command's
        // data) passes the check; the field behind it is written only by the property's setter and the chooser.
        var property = sidebar.Members.OfType<PropertyDeclarationSyntax>().Single(p => p.Identifier.Text == "chosenScenario");
        var getter = Squash(property.AccessorList!.Accessors.Single(a => a.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.GetAccessorDeclaration)));
        Assert.That(getter, Does.Contain("ScenarioGuard.Effective(").And.Contain("UnsafeActions.Allowed").And.Contain("ScenarioDefOf.Crashlanded"));
        Assert.That(getter, Does.Contain("returnchosenScenarioField;"));

        var fields = sidebar.Members.OfType<FieldDeclarationSyntax>().SelectMany(f => f.Declaration.Variables)
            .Select(v => v.Identifier.Text).ToList();
        Assert.That(fields, Does.Contain("chosenScenarioField").And.Not.Contain("chosenScenario"));
        var writes = sidebar.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Where(a => a.Left.ToString() == "chosenScenarioField").ToList();
        Assert.That(writes, Has.Count.LessThanOrEqualTo(2), "the getter's reset and the property's setter");
    }

    [Test]
    public void TheTooltipAndTheRefusal_AreOneText_WithoutEmDashes()
    {
        Assert.That(ScenarioTexts.TooltipOf("TheGravship", ScenarioKind.Blocked), Is.EqualTo(ScenarioTexts.GravshipBlocked));
        Assert.That(ScenarioTexts.TooltipOf("TheGravship", ScenarioKind.Warn), Is.EqualTo(ScenarioTexts.GravshipWarning));
        Assert.That(ScenarioTexts.TooltipOf("TheAnomaly", ScenarioKind.Warn), Is.EqualTo(ScenarioTexts.AnomalyWarning));
        Assert.That(ScenarioTexts.TooltipOf("Crashlanded", ScenarioKind.None), Is.Null);
        Assert.That(ScenarioTexts.GravshipBlocked, Does.StartWith("The Gravship cannot be picked for a new colony yet:"));
        Assert.That(ScenarioTexts.GravshipWarning, Is.EqualTo("The Gravship: its launch is not proven safe in multiplayer."));
        Assert.That(ScenarioTexts.RefusedLog("TheGravship"), Does.Contain("TheGravship"));
        foreach (var text in new[]
                 {
                     ScenarioTexts.GravshipBlocked, ScenarioTexts.GravshipWarning, ScenarioTexts.AnomalyWarning,
                     ScenarioTexts.RefusedLog("TheGravship"),
                 })
            Assert.That(text, Does.Not.Contain("â€”"));
    }

    // ---- the page ----

    private static ClassDeclarationSyntax Page() =>
        ClientSource.Root(PageFile).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "Page_SelectScenario_Multifaction");

    [Test]
    public void ThePage_NoLongerKeysOnTheTranslatedName()
    {
        var text = Squash(Page());

        Assert.That(text, Does.Not.Contain("warnScenList"));
        Assert.That(text, Does.Not.Contain("scen.name]"));
        Assert.That(text, Does.Contain("ScenarioGuard.Kind(").And.Contain("DefDatabase<ScenarioDef>.AllDefsListForReading.Find("));
        Assert.That(text, Does.Contain("ScenarioTexts.TooltipOf("));
        Assert.That(text, Does.Contain("UnsafeActions.Allowed"));
    }

    [Test]
    public void ABlockedEntry_DoesNotSetTheSelection_AndIsNeverTheCurrentOne()
    {
        var entry = Squash(ClientSource.Method(PageFile, "Page_SelectScenario_Multifaction", "DoScenarioListEntry"));
        var click = entry.IndexOf("curScen=scen;", StringComparison.Ordinal);
        Assert.That(click, Is.GreaterThan(0));
        Assert.That(entry.Substring(0, click), Does.Contain("kind!=ScenarioKind.Blocked"));

        var ensure = Squash(ClientSource.Method(PageFile, "Page_SelectScenario_Multifaction", "EnsureValidSelection"));
        Assert.That(ensure, Does.Contain("ScenarioKind.Blocked"));
        var next = Squash(ClientSource.Method(PageFile, "Page_SelectScenario_Multifaction", "CanDoNext"));
        Assert.That(next, Does.Contain("ScenarioKind.Blocked"));
    }

    // ---- the command ----

    [Test]
    public void TheCreationCommand_RefusesABlockedScenario_BeforeAnythingIsMade()
    {
        var create = ClientSource.Method(CreatorFile, "FactionCreator", "CreateFaction");
        var statements = create.Body!.Statements.ToList();
        var refusal = statements.FindIndex(s => Squash(s).Contains("ScenarioGuard.Refuses("));
        var longEvent = statements.FindIndex(s => Squash(s).Contains("LongEventHandler.QueueLongEvent"));

        Assert.That(refusal, Is.GreaterThanOrEqualTo(0));
        Assert.That(longEvent, Is.GreaterThan(refusal));

        var text = Squash(statements[refusal]);
        Assert.That(text, Does.Contain("ScenarioGuard.Refuses(creationData.scenarioDef?.defName,UnsafeActions.Allowed,creationData.scenarioDef==null&&WorldScenarioBlock.IsBlocked(Current.Game.Scenario))"));
        Assert.That(text, Does.Contain("pawnStore.Remove(playerId);"), "the pawns the issuer sent are dropped on every PC");
        Assert.That(text, Does.Contain("ShowRefusalToIssuer(executingOnlyOnIssuer);").And.Contain("ScenarioTexts.RefusedLog("));
        Assert.That(Squash(ClientSource.Method(CreatorFile, "FactionCreator", "ShowRefusalToIssuer")), Does.Contain("ScenarioTexts.GravshipBlocked"));
        Assert.That(text, Does.Contain("return;"));
    }

    // M5: the refusal itself runs on every PC, but only the player who issued the creation reads the message.
    [Test]
    public void TheRefusalMessage_IsShownToTheIssuerOnly_TheRefusalRunsOnEveryClient()
    {
        var create = ClientSource.Method(CreatorFile, "FactionCreator", "CreateFaction");
        var refusal = (IfStatementSyntax)create.Body!.Statements.First(s => Squash(s).Contains("ScenarioGuard.Refuses("));

        Assert.That(Squash(refusal.Condition), Does.Not.Contain("executingOnlyOnIssuer"), "the verdict is the same on every PC");
        var text = Squash(refusal.Statement);
        Assert.That(text, Does.Contain("pawnStore.Remove(playerId);").And.Contain("Log.Message("));
        Assert.That(text, Does.Not.Contain("Messages.Message("), "the message is shown through the issuer-only helper");
        Assert.That(text.IndexOf("return;", StringComparison.Ordinal), Is.GreaterThan(text.IndexOf("ShowRefusalToIssuer(executingOnlyOnIssuer);", StringComparison.Ordinal)));

        var helper = ClientSource.Method(CreatorFile, "FactionCreator", "ShowRefusalToIssuer");
        Assert.That(Squash(helper.Body!.Statements[0]), Is.EqualTo("if(!executingOnlyOnIssuer)return;"));
        Assert.That(Squash(helper.Body.Statements[1]), Does.StartWith("Messages.Message(ScenarioTexts.GravshipBlocked,"));
    }

    [Test]
    public void TheNoScenarioRefusal_HasItsOwnLogLine_AndTheSameMessage()
    {
        Assert.That(ScenarioTexts.RefusedNoScenarioLog, Does.Contain("no scenario").And.Contain("Gravship"));
        Assert.That(ScenarioTexts.RefusedNoScenarioLog, Does.Not.Contain("—"));
    }

    [Test]
    public void TheRefusal_ReadsOnlySyncedState()
    {
        var create = ClientSource.Method(CreatorFile, "FactionCreator", "CreateFaction");
        var refusal = Squash(create.Body!.Statements.First(s => Squash(s).Contains("ScenarioGuard.Refuses(")));

        Assert.That(refusal, Does.Not.Contain("Find.CurrentMap"));
        Assert.That(refusal, Does.Not.Contain("RealPlayerFaction"));
        Assert.That(refusal, Does.Not.Contain("InInterface"));
        Assert.That(refusal, Does.Not.Contain("currentExecutingCmdIssuedBySelf"));
    }
}

using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// Reads Factions/ColonyDifficulty.cs as syntax: the numbered steps of the design, the live object's identity, and the
/// determinism rules (no random numbers, no clock, no viewer state, no <c>Faction.OfPlayer</c> as the actor).
/// </summary>
[TestFixture]
public class ColonyDifficultyWiringTest
{
    private const string File_ = "Factions/ColonyDifficulty.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static string Source => System.IO.File.ReadAllText(ClientSource.File(File_));

    private static List<string> CallsOf(string method) => ClientSource.Calls(ClientSource.Method(File_, "ColonyDifficulty", method));

    [Test]
    public void ApplyChecksTheIssuerTheRuleAndTheWorldClock()
    {
        var calls = CallsOf("Apply");
        calls.Should().Contain("SessionIssuer.Allows");
        calls.Should().Contain("ColonyDifficultyRule.Check");
        Squash(ClientSource.Method(File_, "ColonyDifficulty", "Apply").ToString()).Should()
            .Contain("Multiplayer.AsyncWorldTime.worldTicks");
        Squash(ClientSource.Method(File_, "ColonyDifficulty", "Apply").ToString()).Should()
            .Contain("PlayerFactions.IsReal(colony)");
    }

    [Test]
    public void ApplyKeepsTheStepsInTheDesignOrder()
    {
        // The calls in source order (comments are not code).
        var calls = ClientSource.Method(File_, "ColonyDifficulty", "Apply").DescendantNodes().OfType<InvocationExpressionSyntax>()
            .OrderBy(i => i.SpanStart).Select(i => i.Expression.ToString()).ToList();
        var order = new[]
        {
            "PlayerFactions.IsReal", "SessionIssuer.Allows", "ColonyDifficultyRule.Check", "Normalize", "PinWorldWideDials", "Changes", "Assign",
            "world.colonyDifficulty.Table.Set", "Announce",
        };
        var at = order.Select(o => calls.IndexOf(o)).ToList();
        at.Should().OnlyContain(i => i >= 0);
        at.Should().BeInAscendingOrder();
    }

    [Test]
    public void ApplyPinsTheWorldWideDialsAndAdminApplyDoesNotForTheWorldDefault()
    {
        // The source is the world default's difficulty, or the colony's own current one when there is no world default.
        Squash(ClientSource.Method(File_, "ColonyDifficulty", "Apply").ToString()).Should()
            .Contain("PinWorldWideDials(normalised,(WorldDefault()??data.storyteller).difficulty);");
        var admin = Squash(ClientSource.Method(File_, "ColonyDifficulty", "AdminApply").ToString());
        admin.Should().Contain("if(!isWorldDefault)PinWorldWideDials(normalised,(WorldDefault()??data.storyteller).difficulty);");
        Source.Should().NotContain("pinClassicMortars").And.NotContain("classicMortars=");
    }

    [Test]
    public void TheLoadStepPinsEveryColonyFromTheSpectatorAfterTheBackCompatAtPostLoadInit()
    {
        var expose = ClientSource.Method("Comp/World/MultiplayerWorldComp.cs", "MultiplayerWorldComp", "ExposeData").Body!.Statements
            .Select(st => Squash(st.ToString())).ToList();
        var backCompat = expose.IndexOf("DoBackCompat();");
        backCompat.Should().BeGreaterThan(0);
        expose[backCompat + 1].Should().Be("if(Scribe.mode==LoadSaveMode.PostLoadInit)ColonyDifficulty.PinAfterLoad(this);");

        var load = Squash(ClientSource.Method(File_, "ColonyDifficulty", "PinAfterLoad").ToString());
        // Nothing of colony difficulty runs in a game without colonies: the first statement of the step, from saved
        // state.
        Squash(ClientSource.Method(File_, "ColonyDifficulty", "PinAfterLoad").Body!.Statements[0].ToString()).Should()
            .Be("if(!MultifactionOn())return;");
        load.Should().Contain("world.spectatorFaction").And.Contain("world.factionData")
            .And.Contain("PinEveryColony(AllStorytellers(world),data.storyteller)");
        // Saved state only: no clock, no viewer, no context push.
        load.Should().NotContain("Multiplayer.").And.NotContain("Find.").And.NotContain("PushFaction");
    }

    [Test]
    public void ARefusedChangeIsToldToThePlayerWhoSentItAndToNobodyElse()
    {
        // Display only: the executing command's own client, not while a catch-up simulates, never state.
        var refuse = Squash(ClientSource.Method(File_, "ColonyDifficulty", "Refuse").ToString());
        refuse.Should().Contain("if(TickPatch.currentExecutingCmdIssuedBySelf&&!TickPatch.Simulating)")
            .And.Contain("Messages.Message(ColonyDifficultyTexts.RefusedMessage(reason),MessageTypeDefOf.RejectInput,false);");

        // Every refusal of both bodies goes through Refuse, including the issuer check that has its own log line.
        foreach (var name in new[] { "Apply", "AdminApply" })
        {
            var body = ClientSource.Method(File_, "ColonyDifficulty", name);
            body.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(i => i.Expression.ToString() == "Refuse")
                .Should().BeGreaterThan(3);
            Squash(body.ToString()).Should().NotContain("Log.Warning(");
        }

        Squash(ClientSource.Method(File_, "ColonyDifficulty", "Apply").ToString()).Should()
            .Contain("Refuse(verdict.Reason,log:verdict.Reason!=ColonyDifficultyTexts.NotYours);");
    }

    [Test]
    public void NothingOfColonyDifficultyRunsInAGameWithoutColonies()
    {
        // One predicate, from the saved game rule, read the same on every client.
        Squash(ClientSource.Method("Factions/ColonyDifficultyPin.cs", "ColonyDifficulty", "MultifactionOn").ToString()).Should()
            .Contain("Multiplayer.game?.gameCompis{multifaction:true}");

        // The 0.1.2 host-only paths stay live there: the guard is that predicate turned around.
        Squash(ClientSource.Method("Factions/ColonyDifficultyFacts.cs", "HostOnlyDialGuard", "Refuses").ToString()).Should()
            .Contain("ColonyDifficulty.MultifactionOn()");

        // The window is not offered there.
        Squash(ClientSource.Method("Factions/ColonyDifficultyWindow.cs", "ColonyDifficultyWindow", "Open").Body!.Statements[0].ToString())
            .Should().Be("if(!ColonyDifficulty.MultifactionOn())return;");

        // The recipe pin of every path goes through PinEveryColony, which returns first thing without colonies.
        Squash(ClientSource.Method("Factions/ColonyDifficultyPin.cs", "ColonyDifficulty", "PinEveryColony").Body!.Statements[0].ToString())
            .Should().Be("if(!MultifactionOn())return;");
    }

    [Test]
    public void OneFunctionWritesTheWorldWideDialsFromThePolicyList()
    {
        var pin = Squash(ClientSource.Method("Factions/ColonyDifficultyPin.cs", "ColonyDifficulty", "PinWorldWideDials").ToString());
        pin.Should().Contain("ColonyDifficultyPolicy.WorldWideDials").And.Contain("field.SetValue(colony,value)");
        // Nothing else writes classicMortars in the client.
        foreach (var file in new[] { "Factions/ColonyDifficulty.cs", "Factions/DifficultyNormalizer.cs", "Factions/ColonyDifficultyPin.cs" })
            System.IO.File.ReadAllText(ClientSource.File(file)).Should().NotContain("classicMortars=");
    }

    [Test]
    public void TheLiveStorytellerKeepsItsIdentity()
    {
        var assign = ClientSource.Method(File_, "ColonyDifficulty", "Assign");
        var targets = assign.DescendantNodes().OfType<AssignmentExpressionSyntax>().Select(a => Squash(a.Left.ToString())).ToList();
        targets.Should().Contain("teller.difficulty").And.Contain("teller.difficultyDef").And.Contain("teller.def");

        // No assignment of a FactionWorldData.storyteller anywhere in the file.
        var all = CSharpSyntaxTree.ParseText(Source).GetRoot().DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Select(a => Squash(a.Left.ToString())).ToList();
        all.Should().NotContain(t => t.EndsWith(".storyteller") || t == "storyteller");
    }

    [Test]
    public void TheCompsAreRebuiltOnlyWhenTheStorytellerDefChanged()
    {
        var assign = ClientSource.Method(File_, "ColonyDifficulty", "Assign");
        var notify = assign.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString().EndsWith("Notify_DefChanged"));
        var guard = notify.Ancestors().OfType<IfStatementSyntax>().First();
        Squash(guard.Condition.ToString()).Should().Be("defChanged");
        Squash(assign.ToString()).Should().Contain("vardefChanged=teller.def!=def;");

        // And nowhere else in the file.
        CSharpSyntaxTree.ParseText(Source).GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Count(i => i.Expression.ToString().EndsWith("Notify_DefChanged")).Should().Be(1);
    }

    [Test]
    public void AdminApplyChecksNeitherTheIssuerNorTheModeNorTheCooldownAndLeavesTheRecordAlone()
    {
        var calls = CallsOf("AdminApply");
        calls.Should().NotContain("SessionIssuer.Allows");
        calls.Should().NotContain("ColonyDifficultyRule.Check");
        Squash(ClientSource.Method(File_, "ColonyDifficulty", "AdminApply").ToString()).Should()
            .NotContain("Table.Set(").And.NotContain("colonyDifficultyMode");
    }

    [Test]
    public void TheWorldDefaultChangePinsEveryColonyByCopyAndRebuildsRecipesUnderTheSpectator()
    {
        Squash(ClientSource.Method(File_, "ColonyDifficulty", "PinWorldDials").ToString()).Should()
            .Contain("PinEveryColony(AllStorytellers(Multiplayer.WorldComp),worldDefault)");
        Squash(ClientSource.Method(File_, "ColonyDifficulty", "AdminApply").ToString()).Should()
            .Contain("if(isWorldDefault)PinWorldDials(");

        const string pinFile = "Factions/ColonyDifficultyPin.cs";
        var every = Squash(ClientSource.Method(pinFile, "ColonyDifficulty", "PinEveryColony").ToString());
        every.Should().Contain("PinInstalledWorldWideDials(colony,worldDefault.difficulty)").And.Contain("ResetRecipesUnder(worldDefault)");
        every.IndexOf("PinInstalledWorldWideDials", StringComparison.Ordinal).Should()
            .BeLessThan(every.IndexOf("ResetRecipesUnder", StringComparison.Ordinal));

        // A changed dial is a new Difficulty object (the cost caches key on the reference); the Storyteller is never replaced.
        var installed = Squash(ClientSource.Method(pinFile, "ColonyDifficulty", "PinInstalledWorldWideDials").ToString());
        installed.Should().Contain("colony.difficulty=copy;").And.Contain("DifficultyCopy.Of(colony.difficulty,colony.difficultyDef)");
        System.IO.File.ReadAllText(ClientSource.File(pinFile)).Should().NotContain("colony=").And.NotContain(".storyteller=");

        // The recipes are rebuilt with the storyteller swapped and put back in a finally, with no faction context.
        var reset = ClientSource.Method(pinFile, "ColonyDifficulty", "ResetRecipesUnder");
        var tryStatement = reset.DescendantNodes().OfType<TryStatementSyntax>().Single();
        Squash(tryStatement.Block.ToString()).Should().Contain("RecipeDefGenerator.ResetRecipeIngredientsForDifficulty()");
        Squash(tryStatement.Finally!.ToString()).Should().Contain("game.storyteller=previous;");
        Squash(reset.ToString()).Should().Contain("game.storyteller=worldDefault;").And.NotContain("PushFaction");
    }

    [Test]
    public void EveryRefusalLogsThroughTheTextAndTheAnnouncementIsLocalAndGuarded()
    {
        Squash(ClientSource.Method(File_, "ColonyDifficulty", "Refuse").ToString()).Should()
            .Contain("ColonyDifficultyTexts.RefusedLog(SessionIssuer.executingFactionId");

        var announce = Squash(ClientSource.Method(File_, "ColonyDifficulty", "Announce").ToString());
        announce.Should().Contain("TickPatch.Simulating");
        announce.Should().Contain("Current.ProgramState!=ProgramState.Playing");
        announce.Should().Contain("Multiplayer.session?.AddMsg(");
        announce.Should().NotContain("Letter");
    }

    [Test]
    public void SummaryUsesTheTextsAndTheCustomForm()
    {
        var text = Squash(ClientSource.Method(File_, "ColonyDifficulty", "Summary").ToString());
        text.Should().Contain("ColonyDifficultyTexts.Line(").And.Contain("DifficultyLabel(storyteller)");
        Squash(ClientSource.Method(File_, "ColonyDifficulty", "DifficultyLabel").ToString()).Should()
            .Contain("ColonyDifficultyTexts.DifficultyLabel(storyteller.difficultyDef.isCustom");
    }

    [Test]
    public void NormalizeDelegatesToTheNormaliserWithTheNamesOfThePlan()
    {
        var method = ClientSource.Method(File_, "ColonyDifficulty", "Normalize");
        method.ParameterList.Parameters.Select(p => p.Identifier.Text).Should()
            .Equal("sent", "difficultyDef", "current", "problem");
        Squash(method.ToString()).Should().Contain("DifficultyNormalizer.Normalize(");
    }

    [Test]
    public void TheFileReadsNoRandomNumberClockOrViewerState()
    {
        var text = Source;
        text.Should().NotContain("Rand.").And.NotContain("DateTime").And.NotContain("Faction.OfPlayer")
            .And.NotContain("Find.CurrentMap").And.NotContain("Multiplayer.MapContext").And.NotContain("Stopwatch")
            .And.NotContain("Time.realtimeSinceStartup");
    }

    [Test]
    public void NeitherCommandCarriesAStringSoTheAuthorIsNotTheSendersChoice()
    {
        foreach (var name in new[] { "Apply", "AdminApply" })
        {
            var method = ClientSource.Method(File_, "ColonyDifficulty", name);
            method.ParameterList.Parameters.Select(p => p.Type!.ToString()).Should()
                .Equal("Faction", "StorytellerDef", "DifficultyDef", "Difficulty");
            Squash(method.ToString()).Should().NotContain("changedBy");
        }

        Source.Should().NotContain("changedBy");
    }

    [Test]
    public void TheAnnouncementNamesTheExecutingCommandsPlayer()
    {
        var announce = Squash(ClientSource.Method(File_, "ColonyDifficulty", "Announce").ToString());
        announce.Should().Contain("ColonyDifficultyTexts.Changed(ExecutingPlayerName(),colony.Name,summary)");

        var name = ClientSource.Method(File_, "ColonyDifficulty", "ExecutingPlayerName");
        var text = Squash(name.ToString());
        text.Should().Contain("SessionIssuer.executingPlayerId");
        text.Should().Contain("Multiplayer.session");
        text.Should().Contain(".players");
        text.Should().Contain("p.id==");
        text.Should().Contain(".username");
        // Nothing else supplies the name: no parameter of Announce, no argument of a command.
        ClientSource.Method(File_, "ColonyDifficulty", "Announce").ParameterList.Parameters.Select(p => p.Type!.ToString())
            .Should().Equal("Faction", "Storyteller");
    }

    [Test]
    public void TheNameIsDisplayOnlyAndNothingThatChangesStateReadsIt()
    {
        // ExecutingPlayerName is called from Announce only, and Announce is called after the last assignment.
        var calls = CSharpSyntaxTree.ParseText(Source).GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "ExecutingPlayerName").ToList();
        calls.Should().HaveCount(1);
        calls[0].Ancestors().OfType<MethodDeclarationSyntax>().First().Identifier.Text.Should().Be("Announce");
    }

    [Test]
    public void TheIssuerRecordsTheCommandsPlayerWhereItRecordsItsFaction()
    {
        foreach (var (file, cls) in new[] { ("AsyncTime/AsyncTimeComp.cs", "AsyncTimeComp"), ("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp") })
        {
            var method = ClientSource.Method(file, cls, "ExecuteCmd");
            var statements = method.Body!.Statements.Select(s => Squash(s.ToString())).ToList();
            var tryStatement = method.Body.Statements.OfType<TryStatementSyntax>().Single();
            var capture = statements.FindIndex(s => s == "varpreviousIssuerPlayer=SessionIssuer.executingPlayerId;");
            capture.Should().BeGreaterThan(0, file);
            statements.FindIndex(s => s.StartsWith("try{")).Should().BeGreaterThan(capture, file);
            Squash(tryStatement.Block.Statements[0].ToString()).Should().Be("SessionIssuer.EnterCommand(cmd.factionId);");
            Squash(tryStatement.Block.Statements[1].ToString()).Should().Be("SessionIssuer.EnterPlayer(cmd.playerId);");
            Squash(tryStatement.Finally!.ToString()).Should().Contain("SessionIssuer.LeavePlayer(previousIssuerPlayer);");
        }
    }

    [Test]
    public void TheIssuerRefusalNamesTheColonyDifficultyTitleFromTheTexts()
    {
        Squash(ClientSource.Method(File_, "ColonyDifficulty", "Apply").ToString()).Should()
            .Contain("SessionIssuer.Allows(colony,ColonyDifficultyTexts.Title)");
        Source.Should().NotContain("\"Colony difficulty\"");
    }

    [Test]
    public void NothingChangedComparesThePlaystyleThroughItsGetterNotTheRawField()
    {
        var equal = Squash(ClientSource.Method("Factions/DifficultyNormalizer.cs", "DifficultyNormalizer", "Equal").ToString());
        equal.Should().Contain("AnomalyPlaystyleDef").And.Contain("DifficultyRanges.IsDerived");
        equal.Should().NotContain("EndsWith(\"Cached\")");
    }

    [Test]
    public void TheModeAndTheTableComeFromSavedState()
    {
        var apply = Squash(ClientSource.Method(File_, "ColonyDifficulty", "Apply").ToString());
        apply.Should().Contain("world.colonyDifficulty.Table.Get(colony.loadID)");
        Squash(ClientSource.Method(File_, "ColonyDifficulty", "Mode").ToString()).Should()
            .Contain("Multiplayer.GameComp.colonyDifficultyMode").And.Contain("ColonyDifficultyPolicy.DefaultMode");
    }
}

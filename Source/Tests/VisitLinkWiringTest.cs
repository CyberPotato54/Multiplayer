using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Tests cannot see the client, so these read its source with Roslyn: where the census runs in the tick loop, what it
// adds to the desync check, and how its counters and notices are kept (Task 19); how a linked map takes the group's
// rate and speed (Task 21); how a vote reaches the rules, the split under LowestWins and the log lines of a hold (Task
// 22). Tasks 23 and 24 add their wiring here.
[TestFixture]
public class VisitLinkWiringTest
{
    private const string TickPatchFile = "Patches/TickPatch.cs";
    private const string CensusFile = "AsyncTime/VisitLinkCensus.cs";
    private const string NoticesFile = "AsyncTime/VisitLinkNotices.cs";
    private const string GameFile = "MultiplayerGame.cs";
    private const string MultiplayerFile = "Multiplayer.cs";
    private const string AsyncTimeFile = "AsyncTime/AsyncTimeComp.cs";
    private const string LoadPatchFile = "Saving/LoadPatch.cs";
    private const string WorldTimeFile = "AsyncTime/AsyncWorldTimeComp.cs";
    private const string VotesFile = "AsyncTime/VisitLinkVotes.cs";
    private const string GameCompFile = "Comp/Game/MultiplayerGameComp.cs";

    private const string RecordState = "Multiplayer.WorldComp.visitLinks.State";

    private const string CensusStatement = "if(Timer%VisitLinkRules.CensusInterval==0)VisitLinkCensus.Run(Timer);";

    // The group lookup of Task 21: the record's derived index, through a null check on every step.
    private const string GroupLookup = "Multiplayer.game?.worldComp?.visitLinks?.GroupOf(map.uniqueID)";
    private const string AsyncTimeOn = "Multiplayer.game?.gameComp?.asyncTime==true";

    // The node's text with all whitespace removed. TimeSpeedBracketWiringTest has the same helper, on another branch.
    private static string Squash(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static List<InvocationExpressionSyntax> Invocations(SyntaxNode node, string expression) =>
        node.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i => Squash(i.Expression) == expression)
            .ToList();

    // The calls of a method by its last name, also through ?. (a member binding).
    private static List<InvocationExpressionSyntax> CallsOf(SyntaxNode node, string name) =>
        node.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i => i.Expression switch
        {
            SimpleNameSyntax simple => simple.Identifier.Text == name,
            MemberAccessExpressionSyntax access => access.Name.Identifier.Text == name,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.Text == name,
            _ => false,
        }).ToList();

    // The one local declared in the node with this initializer.
    private static VariableDeclaratorSyntax Local(SyntaxNode node, string initializer)
    {
        var locals = node.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Where(v => v.Initializer != null && Squash(v.Initializer.Value) == initializer).ToList();
        Assert.That(locals, Has.Count.EqualTo(1), initializer);
        return locals[0];
    }

    private static PropertyDeclarationSyntax Property(string relativePath, string type, string property)
    {
        var declarations = ClientSource.Root(relativePath).DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Where(p => p.Identifier.Text == property &&
                        p.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text == type)
            .ToList();
        Assert.That(declarations, Has.Count.EqualTo(1), $"{type}.{property} in {relativePath}");
        return declarations[0];
    }

    private static AccessorDeclarationSyntax SpeedSetter() =>
        Property(AsyncTimeFile, "AsyncTimeComp", "DesiredTimeSpeed").AccessorList!.Accessors
            .Single(a => a.Keyword.Text == "set");

    // The operands of a chain of &&.
    private static IEnumerable<string> Conjuncts(ExpressionSyntax condition) =>
        condition is BinaryExpressionSyntax both && both.IsKind(SyntaxKind.LogicalAndExpression)
            ? Conjuncts(both.Left).Concat(Conjuncts(both.Right))
            : [Squash(condition)];

    // The node sits in the then branch of an if whose condition requires async time.
    private static bool UnderAsyncTime(SyntaxNode node) =>
        node.Ancestors().OfType<IfStatementSyntax>()
            .Any(i => i.Statement.Span.Contains(node.Span) && Conjuncts(i.Condition).Contains(AsyncTimeOn));

    // The ifs of an if-else chain that starts at the statement, in order.
    private static List<IfStatementSyntax> IfChain(StatementSyntax first)
    {
        var chain = new List<IfStatementSyntax>();
        for (var link = first as IfStatementSyntax; link != null; link = link.Else?.Statement as IfStatementSyntax)
            chain.Add(link);
        return chain;
    }

    // The MapTimeSpeed branch of AsyncTimeComp.ExecuteCmd.
    private static StatementSyntax MapTimeSpeedBranch(MethodDeclarationSyntax execute)
    {
        var branches = execute.DescendantNodes().OfType<IfStatementSyntax>()
            .Where(i => Squash(i.Condition) == "cmdType==CommandType.MapTimeSpeed&&Multiplayer.GameComp.asyncTime")
            .ToList();
        Assert.That(branches, Has.Count.EqualTo(1));
        return branches[0].Statement;
    }

    // A speed command's log of new suspensions (Task 22): the record's suspended keys before the rule and after it go
    // to VisitLinkCensus.LogNewSuspensions, after the writes.
    private static void AssertLogsNewSuspensions(SyntaxNode body, InvocationExpressionSyntax rule)
    {
        var keys = Invocations(body, "VisitLinkRules.SuspendedKeys");
        Assert.That(keys, Has.Count.EqualTo(2));
        Assert.That(keys.Select(k => Squash(k.ArgumentList.Arguments.Single())), Is.All.EqualTo(RecordState));
        Assert.That(keys[0].Span.End, Is.LessThan(rule.SpanStart), "the keys before the rule");
        Assert.That(keys[1].SpanStart, Is.GreaterThan(rule.Span.End), "the keys after the rule");
        var before = keys[0].Ancestors().OfType<VariableDeclaratorSyntax>().FirstOrDefault();
        Assert.That(before, Is.Not.Null, "the keys before the rule are kept in a local");

        var logs = Invocations(body, "VisitLinkCensus.LogNewSuspensions");
        Assert.That(logs, Has.Count.EqualTo(1));
        Assert.That(logs[0].ArgumentList.Arguments.Select(Squash),
            Is.EqualTo(new[] { before!.Identifier.Text, Squash(keys[1]) }));
        Assert.That(logs[0].SpanStart, Is.GreaterThan(CallsOf(body, "SetSpeedNoPropagation").Single().SpanStart),
            "the log follows the writes");
    }

    [Test]
    public void DoTick_RunsTheCensusBetweenTheConstantTickerAndTheTimerIncrement()
    {
        var doTick = ClientSource.Method(TickPatchFile, "TickPatch", "DoTick");
        var statements = doTick.Body!.Statements.Select(Squash).ToList();

        var ticker = statements.IndexOf("ConstantTicker.Tick();");
        var census = statements.IndexOf(CensusStatement);
        var increment = statements.IndexOf("Timer+=1;");
        Assert.That(ticker, Is.GreaterThanOrEqualTo(0), "ConstantTicker.Tick();");
        Assert.That(census, Is.GreaterThan(ticker), CensusStatement);
        Assert.That(increment, Is.GreaterThan(census), "Timer+=1;");

        // One call, directly between the ticker and the two counters.
        Assert.That(statements.Count(s => s == CensusStatement), Is.EqualTo(1));
        Assert.That(statements[census + 1], Is.EqualTo("ticksToRun-=1;"));
        Assert.That(Invocations(ClientSource.Root(TickPatchFile), "VisitLinkCensus.Run"), Has.Count.EqualTo(1));
    }

    // Addendum 3.5: after each census the record and the speeds go into the command random states, so a divergence
    // shows at the census where it starts. SyncCoordinator keeps the high 32 bits only.
    [Test]
    public void Census_AddsTheDigestAsACommandRandomState()
    {
        var run = ClientSource.Method(CensusFile, "VisitLinkCensus", "Run");
        var adds = Invocations(run, "Multiplayer.game.sync.TryAddCommandRandomState");
        Assert.That(adds, Has.Count.EqualTo(1));
        var census = Invocations(run, "VisitLinkRules.Census");
        Assert.That(census, Has.Count.EqualTo(1));
        Assert.That(adds[0].SpanStart, Is.GreaterThan(census[0].SpanStart));

        var argument = Squash(adds[0].ArgumentList.Arguments.Single());
        Assert.That(argument, Does.StartWith("((ulong)(uint)VisitLinkRules.Digest(state,"));
        Assert.That(argument, Does.EndWith("<<32"));

        // The digest reads the speeds after the census wrote them.
        var writes = Invocations(run, "WriteSpeed");
        Assert.That(writes, Is.Not.Empty);
        Assert.That(writes.Max(w => w.SpanStart), Is.LessThan(adds[0].SpanStart));
    }

    // Only the census reads the feature switch (addendum 3.5): async time, multifaction and the admin switch together.
    [Test]
    public void Census_ReadsTheFeatureSwitchAsTheThreeFlags()
    {
        var run = ClientSource.Method(CensusFile, "VisitLinkCensus", "Run");
        var enabled = run.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Where(v => v.Identifier.Text == "enabled").ToList();
        Assert.That(enabled, Has.Count.EqualTo(1));
        Assert.That(Squash(enabled[0].Initializer!.Value),
            Is.EqualTo("gameComp.asyncTime&&gameComp.multifaction&&gameComp.visitLink"));
    }

    [Test]
    public void Notices_OfferPassesSimulatingAndLoading()
    {
        var offer = ClientSource.Method(NoticesFile, "VisitLinkNotices", "Offer");
        var calls = Invocations(offer, "Pending.Offer");
        Assert.That(calls, Has.Count.EqualTo(1));
        Assert.That(calls[0].ArgumentList.Arguments.Select(Squash), Is.EqualTo(new[]
        {
            "notice", "TickPatch.Simulating", "Multiplayer.reloading||LongEventHandler.currentEvent!=null",
        }));
    }

    // The census's counters and the queued notices belong to one load: every load builds a new MultiplayerGame, and
    // StopMultiplayer ends the session.
    [Test]
    public void StatsAndNotices_ResetOnEveryLoadAndAtTheEndOfASession()
    {
        var constructors = ClientSource.Root(GameFile).DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Where(c => c.Identifier.Text == "MultiplayerGame").ToList();
        Assert.That(constructors, Has.Count.EqualTo(1));
        var stop = ClientSource.Method(MultiplayerFile, "Multiplayer", "StopMultiplayer");

        foreach (var body in new SyntaxNode[] { constructors[0], stop })
        {
            var calls = ClientSource.Calls(body).Select(c => string.Concat(c.Where(ch => !char.IsWhiteSpace(ch))))
                .ToList();
            Assert.That(calls.Count(c => c == "VisitLinkCensus.Stats.Reset"), Is.EqualTo(1), body.ToString()[..40]);
            Assert.That(calls.Count(c => c == "VisitLinkNotices.Reset"), Is.EqualTo(1), body.ToString()[..40]);
        }

        var reset = ClientSource.Method(NoticesFile, "VisitLinkNotices", "Reset");
        Assert.That(ClientSource.Calls(reset), Is.EqualTo(new[] { "Pending.Clear" }));
    }

    // Addendum 3.4 "How the maps take one rate" (Task 21): a pausing session on the map or the world stops it first, as
    // today. Then the map's own rate, and in a group the lowest own rate of the group's live maps. OwnRate has no
    // session check, so a blocking session on another map of the group stops that map only (open decision 3).
    [Test]
    public void TickRateMultiplier_ChecksTheSessionThenTakesTheGroupRate()
    {
        var rate = ClientSource.Method(AsyncTimeFile, "AsyncTimeComp", "TickRateMultiplier");
        var statements = rate.Body!.Statements;
        // The session test is the shared PausedBySession (the speed reason reads it too); its body is the same test.
        Assert.That(statements.Take(1).Select(Squash), Is.EqualTo(new[] { "if(PausedBySession())return0f;" }));
        var pausedBy = ClientSource.Method(AsyncTimeFile, "AsyncTimeComp", "PausedBySession");
        Assert.That(pausedBy.Body!.Statements.Select(Squash), Is.EqualTo(new[]
        {
            "varcomp=map.MpComp();",
            "returncomp.sessionManager.IsAnySessionCurrentlyPausing(map)||" +
            "Multiplayer.WorldComp.sessionManager.IsAnySessionCurrentlyPausing(map);",
        }));
        var sessionEnd = statements[0].Span.End;

        // The own rate, then the group's rule over it and the others' own rates.
        var own = Local(rate, "OwnRate(speed)");
        Assert.That(own.SpanStart, Is.GreaterThan(sessionEnd));
        var rules = Invocations(rate, "VisitLinkRules.GroupRate");
        Assert.That(rules, Has.Count.EqualTo(1));
        var arguments = rules[0].ArgumentList.Arguments.Select(Squash).ToList();
        Assert.That(arguments, Has.Count.EqualTo(2));
        Assert.That(arguments[0], Is.EqualTo(own.Identifier.Text));
        Assert.That(Squash(rate.Body.Statements.Last()), Is.EqualTo($"return{own.Identifier.Text};"));

        // The group branch returns the group rate itself: a call whose value is dropped, or kept and returned only in
        // some cases, leaves a linked map at its own rate.
        Assert.That(rules[0].Parent, Is.InstanceOf<ReturnStatementSyntax>(), "the group branch returns GroupRate");

        // The lookup reads the index through a null check on visitLinks, and a group of one is no group.
        var group = Local(rate, GroupLookup).Identifier.Text;
        Assert.That(rules[0].Ancestors().OfType<IfStatementSyntax>().Select(i => Squash(i.Condition)),
            Does.Contain($"{group}is{{Length:>1}}"));

        // The others' rates go into one buffer of the comp, made once and cleared before the loop, so a linked map
        // allocates nothing on each read of its rate (about 32 reads per map and Timer value at Ultrafast).
        var buffer = rate.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Single(v => v.Identifier.Text == arguments[1]);
        var made = Squash(buffer.Initializer!.Value);
        Assert.That(made, Does.EndWith("??=newList<float>()"), "the others' rates in a reused buffer");
        var field = made[..^"??=newList<float>()".Length];
        var fields = ClientSource.Root(AsyncTimeFile).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => v.Identifier.Text == field)).ToList();
        Assert.That(fields, Has.Count.EqualTo(1), field);
        Assert.That(fields[0].Modifiers.Select(m => m.Text), Does.Contain("static"));
        Assert.That(fields[0].AttributeLists.SelectMany(a => a.Attributes).Select(a => Squash(a.Name)),
            Does.Contain("ThreadStatic"), "a buffer per thread, as a rate may be read off the main thread");
        Assert.That(Squash(fields[0].Declaration.Type), Is.EqualTo("List<float>"));
        Assert.That(rate.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().ToList(), Has.Count.EqualTo(1),
            "no other allocation in TickRateMultiplier");

        // Each other map of the group adds its own rate; a map that is gone is skipped.
        var loops = rate.DescendantNodes().OfType<ForEachStatementSyntax>().ToList();
        Assert.That(loops, Has.Count.EqualTo(1));
        var beforeLoop = (BlockSyntax)loops[0].Parent!;
        Assert.That(Squash(beforeLoop.Statements[beforeLoop.Statements.IndexOf(loops[0]) - 1]),
            Is.EqualTo($"{arguments[1]}.Clear();"));
        Assert.That(Squash(loops[0].Expression), Is.EqualTo(group));
        var id = loops[0].Identifier.Text;
        var body = ((BlockSyntax)loops[0].Statement).Statements.Select(Squash).ToList();
        var other = Local(loops[0], $"Find.Maps.GetById({id})?.AsyncTime()").Identifier.Text;
        Assert.That(body, Is.EqualTo(new[]
        {
            $"if({id}==map.uniqueID)continue;",
            $"var{other}=Find.Maps.GetById({id})?.AsyncTime();",
            $"if({other}==null)continue;",
            $"{arguments[1]}.Add({other}.OwnRate(speed));",
        }));
        Assert.That(CallsOf(rate, "OwnRate").Select(c => c.SpanStart), Is.All.GreaterThan(sessionEnd));

        // The speeds' rates moved to OwnRate: the forced Normal of the time slower, then the switch, and no session.
        Assert.That(rate.DescendantNodes().OfType<SwitchStatementSyntax>(), Is.Empty);
        var ownRate = ClientSource.Method(AsyncTimeFile, "AsyncTimeComp", "OwnRate");
        Assert.That(Squash(ownRate.ReturnType), Is.EqualTo("float"));
        Assert.That(Squash(ownRate.ParameterList), Is.EqualTo("(TimeSpeedspeed)"));
        Assert.That(ownRate.Modifiers.Select(m => m.Text), Does.Contain("public"));
        Assert.That(ownRate.Body!.Statements.Select(s => s.Kind()), Is.EqualTo(new[]
        {
            SyntaxKind.IfStatement, SyntaxKind.SwitchStatement,
        }));
        Assert.That(Squash(ownRate.Body.Statements[0]),
            Is.EqualTo("if(IsForcedNormal)returnspeed==TimeSpeed.Paused?0:1;"));
        Assert.That(ClientSource.Calls(ownRate), Is.Empty);
    }

    // Addendum 3.5 "Speed propagation" (Task 21): a write through the setter writes every other live map of the group
    // with SetSpeedNoPropagation, under a static flag that is set before and cleared in a finally, then the map's own
    // field. Both take the setter's speed local, which starts as the value (ruling A150 changes it inside a map
    // command). SetSpeedNoPropagation writes the field alone.
    [Test]
    public void DesiredTimeSpeedSetter_PropagatesWithAReentrancyFlag()
    {
        var property = Property(AsyncTimeFile, "AsyncTimeComp", "DesiredTimeSpeed");
        Assert.That(Squash(property.AccessorList!.Accessors.Single(a => a.Keyword.Text == "get")),
            Is.EqualTo("get=>timeSpeedInt;"));
        var setter = SpeedSetter();
        Assert.That(setter.Body, Is.Not.Null, "the setter has a block: the guard, the propagation, the field write");
        var speed = Local(setter, "value").Identifier.Text;
        Assert.That(Squash(setter.Body!.Statements.First()), Is.EqualTo($"var{speed}=value;"));
        Assert.That(Squash(setter.Body.Statements.Last()), Is.EqualTo($"timeSpeedInt={speed};"));

        var writes = CallsOf(setter, "SetSpeedNoPropagation");
        Assert.That(writes, Has.Count.EqualTo(1));
        Assert.That(writes[0].ArgumentList.Arguments.Select(Squash), Is.EqualTo(new[] { speed }));

        // The write runs inside a try whose finally clears the flag, and the flag is set right before the try.
        var attempt = writes[0].Ancestors().OfType<TryStatementSyntax>().FirstOrDefault();
        Assert.That(attempt, Is.Not.Null, "the propagation runs in a try");
        Assert.That(attempt!.Block.Span.Contains(writes[0].Span));
        var cleared = attempt.Finally!.Block.Statements.Select(Squash).ToList();
        Assert.That(cleared, Has.Count.EqualTo(1));
        Assert.That(cleared[0], Does.EndWith("=false;"));
        var flag = cleared[0][..^"=false;".Length];
        var block = (BlockSyntax)attempt.Parent!;
        Assert.That(Squash(block.Statements[block.Statements.IndexOf(attempt) - 1]), Is.EqualTo($"{flag}=true;"));

        // The flag is read before the propagation starts, and it is a static bool of the comp.
        Assert.That(writes[0].Ancestors().OfType<IfStatementSyntax>()
            .Any(i => i.Statement.Span.Contains(writes[0].Span) && Conjuncts(i.Condition).Contains($"!{flag}")));
        var fields = ClientSource.Root(AsyncTimeFile).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => v.Identifier.Text == flag)).ToList();
        Assert.That(fields, Has.Count.EqualTo(1), flag);
        Assert.That(fields[0].Modifiers.Select(m => m.Text), Does.Contain("static"));
        Assert.That(Squash(fields[0].Declaration.Type), Is.EqualTo("bool"));
        Assert.That(fields[0].Ancestors().OfType<TypeDeclarationSyntax>().First().Identifier.Text,
            Is.EqualTo("AsyncTimeComp"));

        // Every other live map of the group, and never the map itself.
        var group = Local(setter, GroupLookup).Identifier.Text;
        var loops = setter.DescendantNodes().OfType<ForEachStatementSyntax>().ToList();
        Assert.That(loops, Has.Count.EqualTo(1));
        Assert.That(Squash(loops[0].Expression), Is.EqualTo(group));
        var id = loops[0].Identifier.Text;
        Assert.That(Squash(loops[0].Statement),
            Is.EqualTo($"if({id}!=map.uniqueID)Find.Maps.GetById({id})?.AsyncTime()?.SetSpeedNoPropagation({speed});"));
        Assert.That(writes[0].Ancestors().OfType<IfStatementSyntax>().Select(i => Squash(i.Condition)),
            Does.Contain($"{group}is{{Length:>1}}"));

        var noPropagation = ClientSource.Method(AsyncTimeFile, "AsyncTimeComp", "SetSpeedNoPropagation");
        Assert.That(noPropagation.Modifiers.Select(m => m.Text), Is.EqualTo(new[] { "internal" }));
        Assert.That(Squash(noPropagation.ParameterList), Is.EqualTo("(TimeSpeedspeed)"));
        Assert.That(Squash(noPropagation.ExpressionBody!), Is.EqualTo("=>timeSpeedInt=speed"));
    }

    // Ruling A150 (open question 18, option b) and the Task 21 round 3 review: inside a map command (executingCmdMap is
    // set) a write to a map that lies in an edge of the record, a suspended edge included, is the map's speed request
    // of the command's Timer value. Right after the group lookup, while the record exists, the setter passes the
    // record, the map's current group, its id, TickPatch.Timer (a command runs only at its own Timer value,
    // TickPatch.RunCmds) and the value to VisitLinkRules.ApplySetterWrite, which decides by the edges, and the
    // propagation and the field write take the result. So a map that a hold pause cut off from its group records the
    // write too, and a map in no edge gets its value back. The speed local appears only in its declaration, that
    // statement, the propagation call and the field write, so no other form of a write (ref, ++, a deconstruction)
    // can change it.
    [Test]
    public void DesiredTimeSpeedSetter_InsideAMapCommand_RecordsTheRequest()
    {
        var setter = SpeedSetter();
        var declaration = Local(setter, "value");
        var speed = declaration.Identifier.Text;
        var group = Local(setter, GroupLookup);

        var rules = Invocations(setter, "VisitLinkRules.ApplySetterWrite");
        Assert.That(rules, Has.Count.EqualTo(1));
        Assert.That(rules[0].ArgumentList.Arguments.Select(Squash), Is.EqualTo(new[]
        {
            "Multiplayer.WorldComp.visitLinks.State", group.Identifier.Text, "map.uniqueID", "TickPatch.Timer",
            "(byte)value",
        }));

        // The statement that holds the call is an if on executingCmdMap and the record that writes the result to the
        // speed local. It comes right after the group lookup and right before the group branch, in one block.
        var statement = rules[0].Ancestors().OfType<IfStatementSyntax>().First();
        Assert.That(Squash(statement), Is.EqualTo(
            $"if(executingCmdMap!=null&&{group.Identifier.Text}!=null){speed}=(TimeSpeed)" +
            "VisitLinkRules.ApplySetterWrite(Multiplayer.WorldComp.visitLinks.State," +
            $"{group.Identifier.Text},map.uniqueID,TickPatch.Timer,(byte)value);"));
        var block = (BlockSyntax)statement.Parent!;
        var at = block.Statements.IndexOf(statement);
        Assert.That(at, Is.GreaterThan(0));
        Assert.That(block.Statements[at - 1].Span.Contains(group.Span), "the request follows the group lookup");
        var branch = block.Statements[at + 1] as IfStatementSyntax;
        Assert.That(branch, Is.Not.Null, "the group branch follows the request");
        Assert.That(Squash(branch!.Condition), Is.EqualTo($"{group.Identifier.Text}is{{Length:>1}}"),
            "the group branch follows the request");
        Assert.That(UnderAsyncTime(rules[0]), Is.True);

        // Every use of the local: the request's assignment, the propagation's argument and the field write.
        var uses = setter.DescendantNodes().OfType<IdentifierNameSyntax>().Where(n => n.Identifier.Text == speed)
            .ToList();
        Assert.That(uses, Has.Count.EqualTo(3), "the speed local appears only at its declaration and three uses");
        var assignment = (AssignmentExpressionSyntax)((ExpressionStatementSyntax)statement.Statement).Expression;
        Assert.That(uses[0].Span, Is.EqualTo(assignment.Left.Span), "the request's result");
        var propagation = CallsOf(setter, "SetSpeedNoPropagation").Single();
        Assert.That(uses[1].Parent!.Span, Is.EqualTo(propagation.ArgumentList.Arguments.Single().Span),
            "the propagation");
        var fieldWrite = (AssignmentExpressionSyntax)((ExpressionStatementSyntax)setter.Body!.Statements.Last())
            .Expression;
        Assert.That(uses[2].Span, Is.EqualTo(fieldWrite.Right.Span), "the field write");
        Assert.That(Squash(fieldWrite.Left), Is.EqualTo("timeSpeedInt"));
        Assert.That(setter.Body.Statements.First().Span.Contains(declaration.Span), "the declaration comes first");
    }

    // Task 21 with ruling A132 (round 3): the handler applies the hold marker, the speed request of its Timer value and
    // the group write through ApplyMapSpeed, which takes no votes, and writes each listed live map alone.
    [Test]
    public void MapTimeSpeedHandler_GoesThroughApplyMapSpeed()
    {
        var execute = ClientSource.Method(AsyncTimeFile, "AsyncTimeComp", "ExecuteCmd");
        var branch = MapTimeSpeedBranch(execute);
        Assert.That(Squash(((BlockSyntax)branch).Statements[0]),
            Is.EqualTo("TimeSpeedspeed=(TimeSpeed)data.ReadByte();"));

        var apply = Invocations(branch, "VisitLinkRules.ApplyMapSpeed");
        Assert.That(apply, Has.Count.EqualTo(1));
        Assert.That(apply[0].ArgumentList.Arguments.Select(Squash), Is.EqualTo(new[]
        {
            "Multiplayer.WorldComp.visitLinks.State", "map.uniqueID", "cmd.ticks", "(byte)speed",
            "cmd.playerId==ScheduledCommand.NoPlayer",
        }));
        Assert.That(Invocations(execute, "VisitLinkRules.ApplyMapSpeed"), Has.Count.EqualTo(1));

        // Each map of the result takes its speed alone; an id with no live map is skipped.
        var result = apply[0].Ancestors().OfType<VariableDeclaratorSyntax>().First().Identifier.Text;
        var loops = branch.DescendantNodes().OfType<ForEachStatementSyntax>().ToList();
        Assert.That(loops, Has.Count.EqualTo(1));
        Assert.That(Squash(loops[0].Expression), Is.EqualTo(result));
        var entry = loops[0].Identifier.Text;
        Assert.That(Squash(loops[0].Statement), Is.EqualTo(
            $"Find.Maps.GetById({entry}.Key)?.AsyncTime()?.SetSpeedNoPropagation((TimeSpeed){entry}.Value);"));

        // No write through the setter, which would propagate on its own.
        Assert.That(branch.DescendantNodes().OfType<AssignmentExpressionSyntax>().Select(a => Squash(a.Left))
            .Where(l => l.EndsWith("DesiredTimeSpeed") || l.EndsWith("timeSpeedInt")), Is.Empty);
        Assert.That(CallsOf(execute, "SetSpeedNoPropagation"), Has.Count.EqualTo(1));

        // The debug line stays, and so does the comp's own random state in the finally.
        Assert.That(Invocations(branch, "MpLog.Debug"), Has.Count.EqualTo(1));
        var finallyBlock = execute.DescendantNodes().OfType<FinallyClauseSyntax>().Single().Block;
        Assert.That(finallyBlock.Statements.Select(Squash),
            Does.Contain("Multiplayer.game.sync.TryAddCommandRandomState(randState);"));
    }

    // Addendum 4: with async time off a map's rate and its speed writes are today's. The rig runs standalone with async
    // time on only, so this case and GroupRateTest's empty group pin the async off and hosted behaviours.
    [Test]
    public void GroupBranches_AreGuardedByAsyncTime()
    {
        var rate = ClientSource.Method(AsyncTimeFile, "AsyncTimeComp", "TickRateMultiplier");
        var setter = SpeedSetter();

        Assert.That(UnderAsyncTime(Local(rate, GroupLookup)), Is.True, "the group lookup in TickRateMultiplier");
        Assert.That(UnderAsyncTime(Invocations(rate, "VisitLinkRules.GroupRate").Single()), Is.True,
            "the group rate in TickRateMultiplier");
        foreach (var call in CallsOf(rate, "OwnRate").Where(c => c.Expression is not IdentifierNameSyntax))
            Assert.That(UnderAsyncTime(call), Is.True, "another map's OwnRate in TickRateMultiplier");

        Assert.That(UnderAsyncTime(Local(setter, GroupLookup)), Is.True, "the group lookup in the setter");
        var loops = setter.DescendantNodes().OfType<ForEachStatementSyntax>().ToList();
        Assert.That(loops, Has.Count.EqualTo(1));
        Assert.That(UnderAsyncTime(loops[0]), Is.True, "the propagation loop in the setter");
        var request = Invocations(setter, "VisitLinkRules.ApplySetterWrite");
        Assert.That(request, Has.Count.EqualTo(1), "the request of a write inside a map command (A150)");
        Assert.That(UnderAsyncTime(request[0]), Is.True, "the request of a write inside a map command (A150)");

        // Outside the guards the map's own rate and its own field write remain, as today.
        Assert.That(UnderAsyncTime(Local(rate, "OwnRate(speed)")), Is.False);
        Assert.That(UnderAsyncTime(setter.Body!.Statements.Last()), Is.False);
    }

    // Rule 5 of the determinism rules: the load tick reads each tickable's rate before any census. The lazy index of
    // Task 18 makes that read safe, so the load path stays as it is.
    [Test]
    public void TickAfterLoad_IsUntouched()
    {
        var tick = ClientSource.Method(LoadPatchFile, "LoadPatch", "TickAfterLoad");
        var rates = Invocations(tick, "tickable.ActualRateMultiplier");
        Assert.That(rates, Has.Count.EqualTo(1));
        Assert.That(rates[0].ArgumentList.Arguments.Select(Squash), Is.EqualTo(new[] { "tickable.DesiredTimeSpeed" }));
        Assert.That(tick.DescendantNodes().OfType<IfStatementSyntax>().Select(i => Squash(i.Condition)), Does.Contain(
            "LoadTickPolicy.TicksAfterLoad(tickable.ActualRateMultiplier(tickable.DesiredTimeSpeed))"));
    }

    // The census writes each listed map alone (Task 21), so its writes never propagate.
    [Test]
    public void Census_WriteSpeed_WritesTheMapAlone()
    {
        var write = ClientSource.Method(CensusFile, "VisitLinkCensus", "WriteSpeed");
        Assert.That(Squash(write.ExpressionBody!),
            Is.EqualTo("=>map.AsyncTime().SetSpeedNoPropagation((TimeSpeed)speed)"));
    }

    // Task 22: HandleTimeVote keeps its first half, which stores or resets the vote. Its tail is an if-else chain: with
    // async time off or for the server's ResetGlobal it is today's SetTimeEverywhere; a vote for a map tickable goes to
    // VisitLinkVotes.OnVote, which reads the stored votes after the store.
    [Test]
    public void HandleTimeVote_StoresTheVoteThenCallsOnVoteForAMap()
    {
        var handle = ClientSource.Method(WorldTimeFile, "AsyncWorldTimeComp", "HandleTimeVote");
        var stores = CallsOf(handle, "SetTimeVote");
        Assert.That(stores, Has.Count.EqualTo(2), "the reset of every player and the store of the sender's vote");
        var onVote = Invocations(handle, "VisitLinkVotes.OnVote");
        Assert.That(onVote, Has.Count.EqualTo(1));
        Assert.That(stores.Max(s => s.SpanStart), Is.LessThan(onVote[0].SpanStart));

        var chain = IfChain(handle.Body!.Statements.Last());
        Assert.That(chain, Has.Count.GreaterThanOrEqualTo(2));
        Assert.That(stores.Max(s => s.Span.End), Is.LessThan(chain[0].SpanStart), "the store comes before the tail");
        Assert.That(Squash(chain[0].Condition),
            Is.EqualTo("!Multiplayer.GameComp.asyncTime||vote==TimeVote.ResetGlobal"));
        Assert.That(Squash(chain[0].Statement),
            Is.EqualTo("SetTimeEverywhere(Multiplayer.GameComp.GetLowestTimeVote(TickableId));"));

        // The second link takes every map tickable: the tickable of the vote's id, tested for an AsyncTimeComp.
        var mapBranch = chain[1].Condition as IsPatternExpressionSyntax;
        Assert.That(mapBranch, Is.Not.Null, "the map branch is a pattern test");
        Assert.That(Squash(mapBranch!.Expression), Is.EqualTo("TickPatch.TickableById(tickableId)"));
        var pattern = mapBranch.Pattern as DeclarationPatternSyntax;
        Assert.That(pattern, Is.Not.Null, "the map branch declares the map's comp");
        Assert.That(Squash(pattern!.Type), Is.EqualTo("AsyncTimeComp"));
        var map = ((SingleVariableDesignationSyntax)pattern.Designation).Identifier.Text;
        Assert.That(Squash(chain[1].Statement), Is.EqualTo($"VisitLinkVotes.OnVote({map},cmd,vote);"));
    }

    // Task 22: no write through a map's setter in HandleTimeVote. The one speed write left is the world line, the last
    // link of the chain, which only a tickable that is not an AsyncTimeComp reaches (the world tickable, -1: the
    // server's PlayerResetGlobal when a player leaves). It changes the stored votes and the world's speed, writes no
    // map and calls no rule (A132, round 3).
    [Test]
    public void HandleTimeVote_HasNoDirectTickableWrite()
    {
        var handle = ClientSource.Method(WorldTimeFile, "AsyncWorldTimeComp", "HandleTimeVote");
        var writes = handle.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Where(a => Squash(a.Left).EndsWith("DesiredTimeSpeed") || Squash(a.Left).EndsWith("timeSpeedInt"))
            .ToList();
        Assert.That(writes, Has.Count.EqualTo(1), "only the world line writes a speed");
        Assert.That(CallsOf(handle, "SetSpeedNoPropagation"), Is.Empty);

        var chain = IfChain(handle.Body!.Statements.Last());
        Assert.That(chain, Has.Count.EqualTo(3));
        Assert.That(chain[2].Else, Is.Null);
        Assert.That(chain[1].Condition, Is.InstanceOf<IsPatternExpressionSyntax>());
        Assert.That(Squash(chain[2].Condition), Is.EqualTo("TickPatch.TickableById(tickableId)is{}tickable"));
        Assert.That(Squash(chain[2].Statement),
            Is.EqualTo("tickable.DesiredTimeSpeed=Multiplayer.GameComp.GetLowestTimeVote(tickableId);"));
        Assert.That(chain[2].Statement.Span.Contains(writes[0].Span), "the write is the world line");
    }

    // Task 22 (A132): OnVote passes the record, the map's id, the command's Timer value, the vote byte, whether the
    // server sent it and every player's stored votes to VisitLinkRules.ApplyVote, writes each listed live map alone and
    // logs a new suspension. Flatten reads every player's votes with foreach loops.
    [Test]
    public void OnVote_GoesThroughApplyVote_AndWritesEachMapAlone()
    {
        var onVote = ClientSource.Method(VotesFile, "VisitLinkVotes", "OnVote");
        Assert.That(Squash(onVote.ParameterList),
            Is.EqualTo("(AsyncTimeComptickable,ScheduledCommandcmd,TimeVotevote)"));
        var apply = Invocations(onVote, "VisitLinkRules.ApplyVote");
        Assert.That(apply, Has.Count.EqualTo(1));
        Assert.That(apply[0].ArgumentList.Arguments.Select(Squash), Is.EqualTo(new[]
        {
            RecordState, "tickable.TickableId", "cmd.ticks", "(byte)vote", "cmd.playerId==ScheduledCommand.NoPlayer",
            "Flatten()",
        }));

        var result = apply[0].Ancestors().OfType<VariableDeclaratorSyntax>().First().Identifier.Text;
        var loops = onVote.DescendantNodes().OfType<ForEachStatementSyntax>().ToList();
        Assert.That(loops, Has.Count.EqualTo(1));
        Assert.That(Squash(loops[0].Expression), Is.EqualTo(result));
        var entry = loops[0].Identifier.Text;
        Assert.That(Squash(loops[0].Statement), Is.EqualTo(
            $"Find.Maps.GetById({entry}.Key)?.AsyncTime()?.SetSpeedNoPropagation((TimeSpeed){entry}.Value);"));
        AssertLogsNewSuspensions(onVote, apply[0]);

        var flatten = ClientSource.Method(VotesFile, "VisitLinkVotes", "Flatten");
        Assert.That(Squash(flatten.ReturnType), Is.EqualTo("List<KeyValuePair<int,byte>>"));
        var players = flatten.DescendantNodes().OfType<ForEachStatementSyntax>().ToList();
        Assert.That(players, Has.Count.EqualTo(2));
        Assert.That(Squash(players[0].Expression), Is.EqualTo("Multiplayer.GameComp.playerData.Values"));
        Assert.That(Squash(players[1].Expression), Is.EqualTo($"{players[0].Identifier.Text}.AllTimeVotes"));
        var vote = players[1].Identifier.Text;
        Assert.That(Squash(players[1].Statement),
            Does.EndWith($".Add(newKeyValuePair<int,byte>({vote}.Key,(byte){vote}.Value));"));
    }

    // Task 22: the overload over ids is the minimum of the rules, VisitLinkRules.LowestVote over every player's stored
    // votes, and Paused is left out when asked. The id overload is the same minimum over its one id.
    [Test]
    public void GameComp_HasTheIdsOverload()
    {
        var overloads = ClientSource.Root(GameCompFile).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text == "GetLowestTimeVote").ToList();
        Assert.That(overloads, Has.Count.EqualTo(2));
        var byIds = overloads.Where(m => Squash(m.ParameterList.Parameters[0].Type!) == "IReadOnlyCollection<int>")
            .ToList();
        Assert.That(byIds, Has.Count.EqualTo(1), "an overload over ids");
        var ids = byIds[0];
        Assert.That(ids.Modifiers.Select(m => m.Text), Does.Contain("public"));
        Assert.That(Squash(ids.ReturnType), Is.EqualTo("TimeSpeed"));
        Assert.That(ids.ParameterList.Parameters.Select(Squash),
            Is.EqualTo(new[] { "IReadOnlyCollection<int>tickableIds", "boolexcludePaused=false" }));

        var lowest = Invocations(ids, "VisitLinkRules.LowestVote");
        Assert.That(lowest, Has.Count.EqualTo(1));
        Assert.That(Squash(lowest[0].ArgumentList.Arguments[1]), Is.EqualTo("tickableIds"));
        Assert.That(Squash(ids.Body!.Statements.Last()), Does.StartWith("return(TimeSpeed)VisitLinkRules.LowestVote("));
        var loops = ids.DescendantNodes().OfType<ForEachStatementSyntax>().ToList();
        Assert.That(loops, Has.Count.EqualTo(2));
        Assert.That(Squash(loops[0].Expression), Is.EqualTo("playerData.Values"));
        Assert.That(Squash(loops[1].Expression), Is.EqualTo($"{loops[0].Identifier.Text}.AllTimeVotes"));
        Assert.That(Squash(loops[1].Statement), Does.StartWith(
            $"if(!excludePaused||{loops[1].Identifier.Text}.Value!=TimeVote.Paused)"));

        var single = overloads.Single(m => m != ids);
        Assert.That(single.ParameterList.Parameters.Select(Squash),
            Is.EqualTo(new[] { "inttickableId", "boolexcludePaused=false" }));
        Assert.That(Squash(single.ExpressionBody!), Is.EqualTo("=>GetLowestTimeVote(new[]{tickableId},excludePaused)"));
    }

    // Task 22, step 8 of the census: under LowestWins each map whose group set the census changed takes the lowest
    // vote over its group after; under the other modes a split leaves each part as it is (addendum 3.4). The call comes
    // after the start rule's writes and before the log lines, and the speeds it wrote join the digest.
    [Test]
    public void Census_CallsAfterCensusOnlyUnderLowestWins()
    {
        var run = ClientSource.Method(CensusFile, "VisitLinkCensus", "Run");
        var calls = Invocations(run, "VisitLinkVotes.AfterCensus");
        Assert.That(calls, Has.Count.EqualTo(1));
        Assert.That(Invocations(ClientSource.Root(CensusFile), "VisitLinkVotes.AfterCensus"), Has.Count.EqualTo(1));
        var before = Local(run, "links.Index.Groups.ToList()").Identifier.Text;
        var after = Local(run, "links.Index.Groups").Identifier.Text;
        Assert.That(calls[0].ArgumentList.Arguments.Select(Squash), Is.EqualTo(new[] { before, after }));

        var guards = calls[0].Ancestors().OfType<IfStatementSyntax>()
            .Where(i => i.Statement.Span.Contains(calls[0].Span)).ToList();
        Assert.That(guards, Has.Count.EqualTo(1));
        Assert.That(Squash(guards[0].Condition), Is.EqualTo("gameComp.IsLowestWins"));
        Assert.That(guards[0].Else, Is.Null);

        Assert.That(Invocations(run, "WriteSpeed").Max(w => w.SpanStart), Is.LessThan(guards[0].SpanStart));
        Assert.That(Invocations(run, "LogFixUps").Single().SpanStart, Is.LessThan(guards[0].SpanStart));
        Assert.That(guards[0].Span.End, Is.LessThan(Invocations(run, "Report").Single().SpanStart));

        // Each map the split wrote takes its new speed in the census's speeds, which the log lines and the digest read.
        var loop = calls[0].Ancestors().OfType<ForEachStatementSyntax>().FirstOrDefault();
        Assert.That(loop, Is.Not.Null, "the split's writes are read back");
        Assert.That(loop!.Expression.Span, Is.EqualTo(calls[0].Span));
        var split = loop.Identifier.Text;
        Assert.That(Squash(loop.Statement), Is.EqualTo($"speedsNow[{split}.Key]={split}.Value;"));

        var afterCensus = ClientSource.Method(VotesFile, "VisitLinkVotes", "AfterCensus");
        Assert.That(Squash(afterCensus.ParameterList),
            Is.EqualTo("(IReadOnlyList<int[]>before,IReadOnlyList<int[]>after)"));
        var rule = Invocations(afterCensus, "VisitLinkRules.SplitSpeedsFromVotes");
        Assert.That(rule, Has.Count.EqualTo(1));
        Assert.That(rule[0].ArgumentList.Arguments.Select(Squash),
            Is.EqualTo(new[] { "before", "after", "Flatten()" }));
        var writes = CallsOf(afterCensus, "SetSpeedNoPropagation");
        Assert.That(writes, Has.Count.EqualTo(1), "each live map of the split alone");
    }

    // Task 22: the hold pause suspends the edges of its map at once (3.5 "The hold marker"), so the MapTimeSpeed branch
    // reads the suspended keys before and after ApplyMapSpeed and logs VL3 for each new one; a reassert logs nothing.
    // The line names the edge's host map, as the census's VL3 does, and Stats.Suspended counts it.
    [Test]
    public void MapTimeSpeedBranch_LogsNewSuspensions()
    {
        var branch = MapTimeSpeedBranch(ClientSource.Method(AsyncTimeFile, "AsyncTimeComp", "ExecuteCmd"));
        AssertLogsNewSuspensions(branch, Invocations(branch, "VisitLinkRules.ApplyMapSpeed").Single());

        var log = ClientSource.Method(CensusFile, "VisitLinkCensus", "LogNewSuspensions");
        Assert.That(Squash(log.ParameterList),
            Is.EqualTo("(IReadOnlyList<VisitKey>before,IReadOnlyList<VisitKey>after)"));
        var loops = log.DescendantNodes().OfType<ForEachStatementSyntax>().ToList();
        Assert.That(loops, Has.Count.EqualTo(1));
        Assert.That(Squash(loops[0].Expression), Is.EqualTo("after"));
        var key = loops[0].Identifier.Text;
        Assert.That(((BlockSyntax)loops[0].Statement).Statements.Select(Squash), Is.EqualTo(new[]
        {
            $"if(before.Contains({key}))continue;", "Stats.Suspended++;",
            $"MpLog.Log(VisitLinkLog.Suspended({key}.HostMapId));",
        }));
    }

    // Task 25b: the rig's visit-limit verb shortens the running limit through one static, which only the driver sets.
    [Test]
    public void Census_ReadsTheLimitThroughTheOverride()
    {
        var run = ClientSource.Method(CensusFile, "VisitLinkCensus", "Run");
        var builds = Invocations(run, "VisitLinkObservations.Build");
        Assert.That(builds, Has.Count.EqualTo(1));
        Assert.That(Squash(builds[0].ArgumentList.Arguments.Last()),
            Is.EqualTo("MaxRunningOverride??VisitLinkRules.MaxRunningTicks"));
        // The constant is read once, as the right side of the ??, and nowhere else in the method.
        var constantReads = run.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Where(a => Squash(a) == "VisitLinkRules.MaxRunningTicks").ToList();
        Assert.That(constantReads, Has.Count.EqualTo(1));
        Assert.That(builds[0].Span.Contains(constantReads[0].Span), Is.True);

        // Nothing in the client or the common code assigns the field.
        var clientDir = Path.GetDirectoryName(Path.GetDirectoryName(ClientSource.File(CensusFile)))!;
        var sourceDir = Path.GetDirectoryName(clientDir)!;
        var assignment = new System.Text.RegularExpressions.Regex(@"MaxRunningOverride\s*(=(?!=)|\+\+|--|\+=|-=|\*=|/=|\?\?=)");
        foreach (var dir in new[] { clientDir, Path.Combine(sourceDir, "Common") })
        foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
            Assert.That(assignment.IsMatch(System.IO.File.ReadAllText(file)), Is.False, file);
        }
    }

    [Test]
    public void Override_IsNullByDefault()
    {
        var fields = ClientSource.Root(CensusFile).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "MaxRunningOverride")).ToList();
        Assert.That(fields, Has.Count.EqualTo(1));
        Assert.That(Squash(fields[0].Declaration.Type), Is.EqualTo("int?"));
        Assert.That(fields[0].Modifiers.Select(m => m.Text), Is.EqualTo(new[] { "public", "static" }));
        Assert.That(fields[0].Declaration.Variables.Single().Initializer, Is.Null);
    }
}

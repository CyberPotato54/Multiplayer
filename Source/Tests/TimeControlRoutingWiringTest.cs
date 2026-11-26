using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Tests cannot see the client, so these read TimeControlUI.cs and TimeControlRouting.cs with Roslyn (Task 20): every
// speed input of a linked map names the routed id, the colonist bar's button sends a vote while linked under
// LowestWins, and the vote display reads the votes of the whole group.
[TestFixture]
public class TimeControlRoutingWiringTest
{
    private const string UiFile = "AsyncTime/TimeControlUI.cs";
    private const string RoutingFile = "AsyncTime/TimeControlRouting.cs";

    private const string RoutedId = "TimeControlRouting.TargetFor(ViewedMap)";
    private const string RoutedVoteIds = "TimeControlRouting.VoteIdsFor(ViewedMap)";

    // The node's text with all whitespace removed, as VisitLinkWiringTest has it.
    private static string Squash(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static List<InvocationExpressionSyntax> Invocations(SyntaxNode node, string expression) =>
        node.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i => Squash(i.Expression) == expression)
            .ToList();

    private static List<string> Arguments(InvocationExpressionSyntax invocation) =>
        invocation.ArgumentList.Arguments.Select(a => Squash(a)).ToList();

    private static int MemberReads(SyntaxNode node, string access) =>
        node.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Count(m => Squash(m) == access);

    private static PropertyDeclarationSyntax Property(string relativePath, string type, string property)
    {
        var declarations = ClientSource.Root(relativePath).DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Where(p => p.Identifier.Text == property &&
                        p.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text == type)
            .ToList();
        Assert.That(declarations, Has.Count.EqualTo(1), $"{type}.{property} in {relativePath}");
        return declarations[0];
    }

    private static MethodDeclarationSyntax Ui(string method) => ClientSource.Method(UiFile, "TimeControlPatch", method);

    private static List<string> Parameters(MethodDeclarationSyntax method) =>
        method.ParameterList.Parameters.Select(p => Squash(p)).ToList();

    // The then branch of the nearest if around the node, or null when the node sits in an else branch or in no if.
    private static IfStatementSyntax? GuardOf(SyntaxNode node)
    {
        var guard = node.Ancestors().OfType<IfStatementSyntax>().FirstOrDefault();
        return guard != null && guard.Statement.Span.Contains(node.Span) ? guard : null;
    }

    [Test]
    public void SendTimeVote_UsesTheRoutedId()
    {
        // The controls show a map, or the world tickable (null), which is not routed.
        Assert.That(Squash(Property(UiFile, "TimeControlPatch", "ViewedMap").ExpressionBody!),
            Is.EqualTo("=>(TickableasAsyncTimeComp)?.map"));

        var send = Ui("SendTimeVote");
        var routes = Invocations(send, "TimeControlRouting.TargetFor");
        Assert.That(routes, Has.Count.EqualTo(1));
        var local = routes[0].Ancestors().OfType<VariableDeclaratorSyntax>().FirstOrDefault();
        Assert.That(local, Is.Not.Null, "the routed id is kept in a local");
        Assert.That(Squash(local!.Initializer!.Value), Is.EqualTo(RoutedId));
        var target = local.Identifier.Text;

        var commands = Invocations(send, "Multiplayer.Client.SendCommand");
        Assert.That(commands, Has.Count.EqualTo(1));
        Assert.That(Arguments(commands[0]),
            Is.EqualTo(new[] { "CommandType.TimeSpeedVote", "ScheduledCommand.Global", "(byte)vote", target }));

        var changes = Invocations(send, "MpTimeControls.SendTimeChange");
        Assert.That(changes, Has.Count.EqualTo(1));
        Assert.That(Arguments(changes[0]), Is.EqualTo(new[] { "Tickable", target, "(TimeSpeed)vote" }));

        Assert.That(MemberReads(send, "Tickable.TickableId"), Is.Zero);

        // The hotkeys go through SendTimeVote and send nothing of their own.
        var hotkeys = Ui("DoTimeControlsHotkeys");
        Assert.That(Invocations(hotkeys, "SendTimeVote"), Is.Not.Empty);
        Assert.That(hotkeys.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Count(i => Squash(i.Expression).EndsWith("SendCommand") || Squash(i.Expression).EndsWith("SendTimeChange")),
            Is.Zero);
    }

    [Test]
    public void SendTimeChange_ForAMapUnderLowestWins_SendsAVoteWhenLinked()
    {
        var change = ClientSource.Method(UiFile, "MpTimeControls", "SendTimeChange");
        Assert.That(Parameters(change), Is.EqualTo(new[] { "ITickabletickable", "inttarget", "TimeSpeednewSpeed" }));

        var sends = Invocations(change, "Multiplayer.Client.SendCommand");
        Assert.That(sends, Has.Count.EqualTo(3));
        InvocationExpressionSyntax Send(string type) => sends.Single(s => Arguments(s)[0] == type);

        var vote = Send("CommandType.TimeSpeedVote");
        Assert.That(Arguments(vote),
            Is.EqualTo(new[] { "CommandType.TimeSpeedVote", "ScheduledCommand.Global", "(byte)newSpeed", "target" }));
        var guard = GuardOf(vote);
        Assert.That(guard, Is.Not.Null, "the vote is the then branch of an if");
        Assert.That(Squash(guard!.Condition),
            Is.EqualTo("Multiplayer.GameComp.IsLowestWins&&TimeControlRouting.IsLinked(comp.map)"));

        // Otherwise the map's speed command, for the routed id.
        var map = Send("CommandType.MapTimeSpeed");
        Assert.That(Arguments(map), Is.EqualTo(new[] { "CommandType.MapTimeSpeed", "target", "(byte)newSpeed" }));
        Assert.That(guard.Else, Is.Not.Null);
        Assert.That(guard.Else!.Span.Contains(map.Span), Is.True, "MapTimeSpeed is the else branch");

        // Both sit in the map branch; the world keeps its global speed command.
        Assert.That(Squash(GuardOf(guard)!.Condition), Is.EqualTo("tickableisAsyncTimeCompcomp"));
        var world = Send("CommandType.GlobalTimeSpeed");
        Assert.That(Squash(GuardOf(world)!.Condition), Is.EqualTo("tickableisAsyncWorldTimeComp"));

        // The colonist bar's button and the world button route through it.
        var button = ClientSource.Method(UiFile, "MpTimeControls", "TimeControlButton");
        var calls = Invocations(button, "SendTimeChange");
        Assert.That(calls, Has.Count.EqualTo(1));
        Assert.That(Arguments(calls[0]).Take(2),
            Is.EqualTo(new[] { "tickable", "TimeControlRouting.TargetFor((tickableasAsyncTimeComp)?.map)" }));
    }

    [Test]
    public void CurTimeSpeedUI_ReadsTheRoutedVote()
    {
        var ui = Property(UiFile, "TimeControlPatch", "CurTimeSpeedUI");
        var reads = ui.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => Squash(i.Expression).EndsWith("GetTimeVoteOrNull")).ToList();
        Assert.That(reads, Has.Count.EqualTo(1));
        Assert.That(Arguments(reads[0]), Is.EqualTo(new[] { RoutedId }));
        Assert.That(MemberReads(ui, "Tickable.TickableId"), Is.Zero);
    }

    [Test]
    public void VoteDisplay_ReadsTheUnion()
    {
        // Each player counts once, at their lowest vote over the ids.
        foreach (var name in new[] { "AnyVotes", "PlayerVotes" })
        {
            var method = Ui(name);
            Assert.That(Parameters(method)[0], Is.EqualTo("IReadOnlyList<int>ids"), name);
            var votes = Invocations(method, "VisitLinkRouting.PlayerVote");
            Assert.That(votes, Has.Count.EqualTo(1), name);
            Assert.That(Arguments(votes[0])[0], Does.EndWith(".AllTimeVotes"), name);
            Assert.That(Arguments(votes[0])[1], Is.EqualTo("ids"), name);
            Assert.That(method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => Squash(i.Expression).EndsWith("GetTimeVoteOrNull")), Is.Zero, name);
        }

        // The callers pass the viewed map's vote ids.
        var any = Invocations(Ui("DoTimeControlsGUI"), "AnyVotes");
        Assert.That(any, Has.Count.EqualTo(1));
        Assert.That(Arguments(any[0]), Is.EqualTo(new[] { RoutedVoteIds }));

        var label = Invocations(Ui("VoteCountLabel"), "PlayerVotes");
        Assert.That(label, Has.Count.EqualTo(1));
        Assert.That(Arguments(label[0]), Is.EqualTo(new[] { RoutedVoteIds, "speed" }));

        var detailed = Ui("VoteCountDetailed");
        var ids = Invocations(detailed, "TimeControlRouting.VoteIdsFor");
        Assert.That(ids, Has.Count.EqualTo(1));
        var local = ids[0].Ancestors().OfType<VariableDeclaratorSyntax>().FirstOrDefault();
        Assert.That(local, Is.Not.Null);
        Assert.That(Squash(local!.Initializer!.Value), Is.EqualTo(RoutedVoteIds));
        var anyDetailed = Invocations(detailed, "AnyVotes");
        Assert.That(anyDetailed, Has.Count.EqualTo(1));
        Assert.That(Arguments(anyDetailed[0]), Is.EqualTo(new[] { local.Identifier.Text }));
        var playersDetailed = Invocations(detailed, "PlayerVotes");
        Assert.That(playersDetailed, Has.Count.EqualTo(1));
        Assert.That(Arguments(playersDetailed[0]), Is.EqualTo(new[] { local.Identifier.Text, "speed" }));
    }

    [Test]
    public void PlayerVotes_NoLongerReadsTheViewedMapForItsParameter()
    {
        var playerVotes = Ui("PlayerVotes");
        Assert.That(MemberReads(playerVotes, "Tickable.TickableId"), Is.Zero);
        var names = playerVotes.Body!.DescendantNodes().OfType<IdentifierNameSyntax>().Select(i => i.Identifier.Text)
            .ToList();
        Assert.That(names, Has.No.Member("Tickable"));
        Assert.That(names, Has.Member("ids"), "the body reads its own parameter");

        // No method of the display reads the viewed tickable's own id.
        foreach (var name in new[] { "AnyVotes", "VoteCountLabel", "VoteCountDetailed" })
            Assert.That(MemberReads(Ui(name), "Tickable.TickableId"), Is.Zero, name);
    }

    // The client side of the rule: the viewed map's group from the record's index, the parent faction of each map and
    // the player's real faction. The world view is not routed.
    [Test]
    public void TimeControlRouting_CallsTheRulesOverTheViewedMapsGroup()
    {
        var targetFor = ClientSource.Method(RoutingFile, "TimeControlRouting", "TargetFor");
        var rule = Invocations(targetFor, "VisitLinkRouting.TargetMapId");
        Assert.That(rule, Has.Count.EqualTo(1));
        Assert.That(Arguments(rule[0]), Is.EqualTo(new[]
        {
            "viewed.uniqueID", "GroupOf(viewed)", "ParentFactionOf", "Multiplayer.RealPlayerFaction?.loadID??-1",
        }));

        var voteIds = ClientSource.Method(RoutingFile, "TimeControlRouting", "VoteIdsFor");
        var ids = Invocations(voteIds, "VisitLinkRouting.VoteIds");
        Assert.That(ids, Has.Count.EqualTo(1));
        Assert.That(Arguments(ids[0]), Is.EqualTo(new[] { "viewed.uniqueID", "GroupOf(viewed)" }));

        // A null map is the world tickable: its own id, alone.
        foreach (var method in new[] { targetFor, voteIds })
            Assert.That(MemberReads(method, "Multiplayer.AsyncWorldTime.TickableId"), Is.EqualTo(1),
                method.Identifier.Text);

        var linked = ClientSource.Method(RoutingFile, "TimeControlRouting", "IsLinked");
        Assert.That(Squash(linked.ExpressionBody!), Is.EqualTo("=>map!=null&&GroupOf(map).Length>1"));

        var group = ClientSource.Method(RoutingFile, "TimeControlRouting", "GroupOf");
        Assert.That(Squash(group.ExpressionBody!),
            Is.EqualTo("=>Multiplayer.game?.worldComp?.visitLinks?.GroupOf(map.uniqueID)??new[]{map.uniqueID}"));

        var parent = ClientSource.Method(RoutingFile, "TimeControlRouting", "ParentFactionOf");
        Assert.That(Squash(parent.ExpressionBody!), Is.EqualTo("=>Find.Maps.GetById(mapId)?.ParentFaction?.loadID"));
    }
}

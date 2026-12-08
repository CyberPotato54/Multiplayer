using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// A joiner is in ClientPlaying from the moment it has handled Server_WorldData (ClientLoadingState.HandleWorldData), and
// the server counts it as playing from the moment it has sent that packet (ServerLoadingState.RunState). Every packet
// for playing players therefore reaches the joiner while its game loads:
// - first with no game at all: OnMainThread.Update handles no packet during the scene change, so the packets of those
//   seconds are handled in one go right after it, before the load has made Multiplayer.game;
// - then while a worker thread fills the new game (Root_Play.Start queues the load as an asynchronous long event) and
//   the main thread keeps handling packets.
// These tests read the client's source and pin what each thread may touch in that window (A204): the worker thread
// reads no held command, and a faction change for the joiner waits for the end of the load. They do not run the client
// code. The rig rows rejoin, restart, joinpoint, lag-joinpoint and vl14 run the load paths; no rig row yet changes a
// joiner's faction during its load.
[TestFixture]
public class LoadWindowWiringTest
{
    // The node's code without whitespace and without comments, which name the things the code must not touch.
    private static string Squash(SyntaxNode node) => string.Concat(node.DescendantTokens().Select(t => t.Text));

    // ---- The held commands (GameDataSnapshot.MapCmds) belong to the main thread ----

    private const string CompSource = "AsyncTime/AsyncTimeComp.cs";

    // MultiplayerSession.ScheduleCommand appends every arriving command to the held lists on the main thread and adds
    // lists to their dictionary. A map that initialises on a worker thread (the load of a join, or a map that a tick
    // generates in an asynchronous long event) must not read them (C's M6, J's sibling): a lookup while the dictionary
    // grows can return another map's list or throw, and an exception there ends the map's FinalizeLoading before the
    // patch that puts its time back has run. Off the main thread the method does exactly three things: it leaves an
    // empty queue, hands the read to the main thread for when the long event ends, and returns.
    [Test]
    public void FinalizeInit_OffTheMainThread_HandsTheReadToTheMainThread()
    {
        var statements = ClientSource.Method(CompSource, "AsyncTimeComp", "FinalizeInit").Body!.Statements;
        var guard = statements.First() as IfStatementSyntax;

        Assert.That(guard, Is.Not.Null, "the method starts with the thread guard");
        Assert.That(Squash(guard!.Condition), Is.EqualTo("!UnityData.IsInMainThread"));
        Assert.That(guard.Else, Is.Null);

        var block = guard.Statement as BlockSyntax;
        Assert.That(block, Is.Not.Null, "the guard has a block");
        Assert.That(block!.Statements.Select(Squash), Is.EqualTo(new[]
        {
            "cmds=newQueue<ScheduledCommand>();",
            "LongEventHandler.ExecuteWhenFinished(TakeHeldCommands);",
            "return;",
        }));

        Assert.That(statements.Skip(1).Select(Squash), Is.EqualTo(new[] { "TakeHeldCommands();" }),
            "on the main thread the method only takes the held commands");
    }

    // The read itself: the map's held commands without the ones the world queue holds (CommandQueues.ForNewMap). It is
    // null-safe, because at the end of a long event the session can be gone. Only FinalizeInit names it: directly on
    // the main thread, or through LongEventHandler.ExecuteWhenFinished, which runs it on the main thread after the
    // event's thread has ended.
    [Test]
    public void TakeHeldCommands_ReadsTheHeldCommands_AndOnlyFinalizeInitCallsIt()
    {
        var take = ClientSource.Method(CompSource, "AsyncTimeComp", "TakeHeldCommands");
        Assert.That(take.Modifiers.Select(m => m.Text), Does.Contain("private"));
        Assert.That(Squash(take), Does.Contain(
            "cmds=newQueue<ScheduledCommand>(CommandQueues.ForNewMap(" +
            "Multiplayer.session?.dataSnapshot?.MapCmds.GetValueSafe(map.uniqueID)," +
            "Multiplayer.game?.asyncWorldTimeComp?.cmds??newQueue<ScheduledCommand>()));"));

        var users = ClientSource.Root(CompSource).DescendantNodes().OfType<IdentifierNameSyntax>()
            .Where(n => n.Identifier.Text == "TakeHeldCommands")
            .Select(n => n.Ancestors().OfType<MethodDeclarationSyntax>().First().Identifier.Text).ToList();
        Assert.That(users, Is.EqualTo(new[] { "FinalizeInit", "FinalizeInit" }));
    }

    // ---- A faction change for the joiner while its game loads ----

    private static MethodDeclarationSyntax HandleSetFaction() =>
        ClientSource.Method("Networking/State/ClientPlayingState.cs", "ClientPlayingState", "HandleSetFaction");

    // Without a game that has its real faction installed (before the load made one, or while a worker thread fills it) the
    // faction is recorded in the session as it came, before the game is looked at any further, so the end of the load finds
    // it there (EveryMakerOfAGameSetsItsRealFaction pins that Loader.PostLoad reads it, through FactionMoves).
    [Test]
    public void HandleSetFaction_RecordsTheFactionInTheSessionWhenNoGameHasItsRealFaction()
    {
        var method = HandleSetFaction();
        var guard = method.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => Squash(i.Condition) == "Multiplayer.gameisnot{RealFactionInstalled:true}game");
        Assert.That(Squash(guard.Statement), Is.EqualTo("{Session.myFactionId=factionId;return;}"),
            "records the faction and goes no further");
    }

    // During the load there is no game, or a game that a worker thread is still filling: Find.FactionManager, the maps
    // and the faction context are the loading thread's. Only a game that has its real faction installed takes the change
    // here, and the handler reaches the game through that guard alone.
    [Test]
    public void HandleSetFaction_ChangesOnlyAGameThatHasItsRealFaction()
    {
        var method = HandleSetFaction();
        var changes = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString().EndsWith("ChangeRealPlayerFaction", StringComparison.Ordinal)).ToList();

        Assert.That(changes, Has.Count.EqualTo(1));
        Assert.That(Squash(changes[0]), Is.EqualTo("game.ChangeRealPlayerFaction(faction)"));

        var body = Squash(method);
        Assert.That(body.IndexOf("Multiplayer.gameisnot{RealFactionInstalled:true}game", StringComparison.Ordinal),
            Is.GreaterThanOrEqualTo(0).And.LessThan(body.IndexOf("game.ChangeRealPlayerFaction", StringComparison.Ordinal)),
            "the change comes after the guard");
        foreach (var loading in new[] { "Multiplayer.game.", "Find.", "Current.Game", "FactionContext" })
            Assert.That(body, Does.Not.Contain(loading), $"no use of {loading} in the handler");
    }

    // F4: the handler fails closed. It never throws for a player the session does not list, and a faction that is no
    // player colony with world data (FactionMoves.InstallableOrNull gives null: no such id, an NPC faction, no world data)
    // changes nothing: a warning, no new myFactionId, no ChangeRealPlayerFaction.
    [Test]
    public void HandleSetFaction_FailsClosed_ForAnUnknownPlayerAndForAFactionThatIsNoColony()
    {
        var method = HandleSetFaction();
        var body = Squash(method);

        Assert.That(body, Does.Contain("if(Session.GetPlayerInfo(playerId)is{}info)info.factionId=factionId;"),
            "no member access on a player that may be missing");
        Assert.That(body, Does.Contain("if(Session.playerId!=playerId)return;"), "another player's move records the id only");

        var resolve = method.DescendantNodes().OfType<VariableDeclaratorSyntax>().Single(v => v.Identifier.Text == "faction");
        Assert.That(Squash(resolve.Initializer!.Value), Is.EqualTo("FactionMoves.InstallableOrNull(factionId)"));

        var refusal = method.DescendantNodes().OfType<IfStatementSyntax>().Single(i => Squash(i.Condition) == "faction==null");
        Assert.That(Squash(refusal.Statement),
            Is.EqualTo("{Log.Warning(FactionTexts.ClientMoveIgnoredLog(factionId));return;}"),
            "one warning, then nothing changes");

        // The faction is recorded and installed after the refusal only.
        Assert.That(body.IndexOf("Session.myFactionId=factionId;game.ChangeRealPlayerFaction(faction);", StringComparison.Ordinal),
            Is.GreaterThan(body.IndexOf("faction==null", StringComparison.Ordinal)));
    }

    // The three facts FactionMoves reads, and what the game does with a faction that is no player colony.
    [Test]
    public void FactionMoves_ReadsTheDefAndTheWorldData_AndTheGameIgnoresAFactionThatIsNoColony()
    {
        var moves = Squash(ClientSource.Root("Factions/FactionMoves.cs"));
        Assert.That(moves, Does.Contain("FactionMoveRule.CanInstall(found,found&&faction.def?.isPlayer==true," +
                                        "found&&Multiplayer.WorldComp.factionData.ContainsKey(faction.loadID))"));
        Assert.That(moves, Does.Contain("FactionMoveRule.CanStartIn(found,found&&faction.def?.isPlayer==true)"));

        var change = ChangeRealPlayerFactionOf("Faction");
        var statements = change.Body!.Statements.Take(2).Select(Squash).ToList();
        Assert.That(statements[0], Is.EqualTo("RealFactionInstalled=true;"));
        Assert.That(statements[1], Is.EqualTo("if(newFaction==null||!newFaction.def.isPlayer)return;"),
            "the second statement, before the faction is changed in any way");
    }

    private static MethodDeclarationSyntax ChangeRealPlayerFactionOf(string parameterType) =>
        ClientSource.Root("MultiplayerGame.cs").DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "ChangeRealPlayerFaction" &&
                         m.ParameterList.Parameters[0].Type!.ToString() == parameterType);

    // The mark that the guard reads: every ChangeRealPlayerFaction sets it, and only the game itself can.
    [Test]
    public void ChangeRealPlayerFaction_MarksTheGame()
    {
        var change = ChangeRealPlayerFactionOf("Faction");
        Assert.That(Squash(change.Body!.Statements.First()), Is.EqualTo("RealFactionInstalled=true;"),
            "the first statement, so a change that throws later still leaves the game open to the next one");

        Assert.That(Squash(ChangeRealPlayerFactionOf("int")),
            Does.Contain("ChangeRealPlayerFaction(Find.FactionManager.GetById(newFaction));"), "the id overload forwards");

        var property = ClientSource.Root("MultiplayerGame.cs").DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Single(p => p.Identifier.Text == "RealFactionInstalled");
        Assert.That(Squash(property), Is.EqualTo("publicboolRealFactionInstalled{get;privateset;}"));
    }

    // Whatever makes a game sets its real faction on the main thread after the game is loaded; before that call the
    // game is not marked. If one of these calls goes, or a new place makes a game without one, a faction change in that
    // path would wait for ever. Two places make a game: the load patch (every load, followed by Loader.PostLoad or
    // SaveLoad.SaveAndReloadCore) and hosting from single player (followed by HostUtil.PrepareGame).
    [Test]
    public void EveryMakerOfAGameSetsItsRealFaction()
    {
        var clientDir = Path.GetDirectoryName(ClientSource.File("MultiplayerGame.cs"))!;
        var makers = Directory.GetFiles(clientDir, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .SelectMany(path => Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot()
                .DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Where(a => Squash(a.Left) == "Multiplayer.game" && Squash(a.Right) != "null")
                .Select(_ => Path.GetFileName(path)))
            .OrderBy(name => name).ToList();
        Assert.That(makers, Is.EqualTo(new[] { "HostUtil.cs", "SavingPatches.cs" }),
            "the places that set Multiplayer.game to a game");

        // A load from the session's data, after a scene change or in place: from the faction the session recorded.
        Assert.That(Squash(ClientSource.Method("Saving/Loader.cs", "Loader", "PostLoad")), Does.Contain(
            "Multiplayer.game.ChangeRealPlayerFaction(FactionMoves.PlayerFactionOrNull(Multiplayer.session.myFactionId)" +
            "??Multiplayer.WorldComp.spectatorFaction);"));

        // A save and reload in place (a join point): the faction the client had before it.
        Assert.That(Squash(ClientSource.Method("Saving/SaveLoad.cs", "SaveLoad", "SaveAndReloadCore")), Does.Contain(
            "Multiplayer.game.ChangeRealPlayerFaction(Find.FactionManager.GetById(localFactionId),"));

        // Hosting.
        Assert.That(Squash(ClientSource.Method("Networking/HostUtil.cs", "HostUtil", "PrepareGame")), Does.Contain(
            "Multiplayer.game.ChangeRealPlayerFaction(Faction.OfPlayer);"));
    }
}

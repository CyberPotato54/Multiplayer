using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// This project references Common only: the client needs the game's assemblies. CommandQueuesTest covers the helpers in
// Common that the client calls to fill its command queues; these tests read the client's source and check that the
// client methods still make those calls, and that the date notifier patch still pushes no faction (R19). They catch a
// merge or an edit that drops a call. They do not run the client code; the rig scenarios (Run-ReloadDesync-R1, -R3,
// -R18 and -R19, and VL14 for the command order of A194) do.
[TestFixture]
public class CommandQueuesWiringTest
{
    private static SyntaxNode Root(string relativePath) => ClientSource.Root(relativePath);

    private static MethodDeclarationSyntax Method(string relativePath, string type, string method) =>
        ClientSource.Method(relativePath, type, method);

    private static List<string> Calls(SyntaxNode node) => ClientSource.Calls(node);

    // The node's text with all whitespace removed.
    private static string Squash(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    // R1 and A194: the end of a load puts every held command in the world queue in send order, from the loaded
    // timer on, and empties the maps' queues, as a live client queues them.
    [Test]
    public void LoaderPostLoad_BuildsTheWorldQueueWithAfterLoad_AndEmptiesTheMapQueues()
    {
        var postLoad = Squash(Method("Saving/Loader.cs", "Loader", "PostLoad"));

        Assert.That(postLoad, Does.Contain("Multiplayer.AsyncWorldTime.cmds=newQueue<ScheduledCommand>(" +
                                           "CommandQueues.AfterLoad(Multiplayer.session.dataSnapshot.MapCmds,TickPatch.Timer));"));
        Assert.That(postLoad, Does.Contain("foreach(varmapinFind.Maps)map.AsyncTime().cmds=newQueue<ScheduledCommand>();"));
    }

    // A194: the run order that ClientCommandModel.RunOrder models. RunCmds walks AllTickables, the world first, and runs
    // every command on the tickable of its map id, whichever queue holds it.
    [Test]
    public void RunCmds_RunsTheWorldQueueFirst_OnTheTickableOfEachCommand()
    {
        var tickables = Squash(Root("Patches/TickPatch.cs").DescendantNodes()
            .OfType<PropertyDeclarationSyntax>().Single(p => p.Identifier.Text == "AllTickables"));
        Assert.That(tickables, Does.Contain("{yieldreturnMultiplayer.AsyncWorldTime;varmaps=Find.Maps;" +
                                            "for(inti=maps.Count-1;i>=0;i--)yieldreturnmaps[i].AsyncTime();}"));

        var runCmds = Squash(Method("Patches/TickPatch.cs", "TickPatch", "RunCmds"));
        Assert.That(runCmds, Does.Contain("foreach(ITickabletickableinAllTickables)"));
        Assert.That(runCmds, Does.Contain("while(tickable.Cmds.Count>0&&tickable.Cmds.Peek().ticks==curTimer)"));
        Assert.That(runCmds, Does.Contain("vartarget=TickableById(cmd.mapId);"));
        Assert.That(runCmds, Does.Contain("target.ExecuteCmd(cmd);"));
    }

    // A194: a client numbers the commands of a log it loads in send order before it holds any other command, and every
    // command that arrives after them.
    [Test]
    public void HandleWorldData_NumbersTheReceivedLogInSendOrder()
    {
        Assert.That(Squash(Method("Networking/State/ClientLoadingState.cs", "ClientLoadingState", "HandleWorldData")),
            Does.Contain("MultiplayerSession.nextCmdOrder=CommandQueues.NumberInSendOrder(mapCmdsDict,MultiplayerSession.nextCmdOrder);"));
    }

    [Test]
    public void ReplayLoadGameData_NumbersTheStoredLogInSendOrder()
    {
        Assert.That(Squash(Method("Saving/Replay.cs", "Replay", "LoadGameData")),
            Does.Contain("MultiplayerSession.nextCmdOrder=CommandQueues.NumberInSendOrder(mapCmdsDict,MultiplayerSession.nextCmdOrder);"));
    }

    [Test]
    public void ScheduleCommand_NumbersEachArrivingCommandBeforeHoldingIt()
    {
        var body = Squash(Method("Session/MultiplayerSession.cs", "MultiplayerSession", "ScheduleCommand"));
        var number = body.IndexOf("cmd.order=nextCmdOrder++;", StringComparison.Ordinal);
        var hold = body.IndexOf("dataSnapshot.MapCmds.GetOrAddNew(cmd.mapId).Add(cmd);", StringComparison.Ordinal);

        Assert.That(number, Is.GreaterThanOrEqualTo(0), "numbers the command");
        Assert.That(hold, Is.GreaterThan(number), "holds it after numbering it");
        Assert.That(body, Does.Contain("Multiplayer.AsyncWorldTime.Cmds.Enqueue(cmd);"), "the live world queue");
    }

    // R3: a map that initialises leaves out the commands that the world queue holds. FinalizeInit takes them on the
    // main thread (TakeHeldCommands; LoadWindowWiringTest pins when).
    [Test]
    public void AsyncTimeCompFinalizeInit_BuildsTheMapQueueWithForNewMap()
    {
        Assert.That(Calls(Method("AsyncTime/AsyncTimeComp.cs", "AsyncTimeComp", "FinalizeInit")),
            Does.Contain("TakeHeldCommands"));
        Assert.That(Calls(Method("AsyncTime/AsyncTimeComp.cs", "AsyncTimeComp", "TakeHeldCommands")),
            Does.Contain("CommandQueues.ForNewMap"));
    }

    // R18 part 1: a join point's reload keeps the held commands of maps that the save lacks. They sit in the world
    // queue (PostLoad, ScheduleCommand), whose copy is the snapshot's world list.
    [Test]
    public void CreateGameDataSnapshot_KeepsTheWorldQueue()
    {
        Assert.That(Squash(Method("Saving/SaveLoad.cs", "SaveLoad", "CreateGameDataSnapshot")),
            Does.Contain("mapCmdsDict[ScheduledCommand.Global]=newList<ScheduledCommand>(Multiplayer.AsyncWorldTime.cmds);"));
    }

    // R19: DateNotifierTick runs in the faction context of the world tick, which is the same on every client.
    [Test]
    public void DateNotifierPatch_PushesNoFaction()
    {
        var patch = Root("AsyncTime/AsyncTimePatches.cs").DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "DateNotifierPatch");

        Assert.That(Calls(patch), Has.None.StartsWith("FactionContext."));
    }
}

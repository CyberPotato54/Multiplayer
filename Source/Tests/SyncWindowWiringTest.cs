using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// This project references Common only: the client needs the game's assemblies. SyncWindowTest and KnownOpinionsTest
// cover the rules in Common (SyncOpinionPolicy, KnownOpinions) through ClientWindowModel; these tests read the
// client's source and check that it still has the shape the model assumes and still asks those rules. They catch a
// merge or an edit that drops a call. They do not run the client; the rig rows joinpoint (seed mf), lag-joinpoint,
// rejoin, restart and vl14 do.
[TestFixture]
public class SyncWindowWiringTest
{
    private const string TickerFile = "ConstantTicker.cs";
    private const string CoordinatorFile = "Desyncs/SyncCoordinator.cs";
    private const string OpinionFile = "Desyncs/ClientSyncOpinion.cs";
    private const string TickPatchFile = "Patches/TickPatch.cs";
    private const string WorldTimeFile = "AsyncTime/AsyncWorldTimeComp.cs";

    private static string Squash(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static string Method(string file, string type, string method) =>
        Squash(ClientSource.Method(file, type, method));

    private static T Member<T>(string file, string name) where T : MemberDeclarationSyntax =>
        ClientSource.Root(file).DescendantNodes().OfType<T>().Single(m => m switch
        {
            PropertyDeclarationSyntax property => property.Identifier.Text == name,
            ConstructorDeclarationSyntax constructor => constructor.Identifier.Text == name,
            _ => false,
        });

    private static int IndexOf(string body, string statement)
    {
        var index = body.IndexOf(statement, StringComparison.Ordinal);
        Assert.That(index, Is.GreaterThanOrEqualTo(0), statement);
        return index;
    }

    // ClientWindowModel.Entry: the first entry opens a window that begins at the current timer value.
    [Test]
    public void TheWindowInBuilding_BeginsAtTheTimerValueOfItsFirstEntry()
    {
        Assert.That(Squash(Member<PropertyDeclarationSyntax>(CoordinatorFile, "OpinionInBuilding")), Does.Contain(
            "currentOpinion??=newClientSyncOpinion(TickPatch.Timer){isLocalClientsOpinion=true};"));
        Assert.That(Squash(Member<PropertyDeclarationSyntax>(CoordinatorFile, "OpenWindowStart")),
            Does.Contain("=>currentOpinion?.startTick;"));
    }

    // ClientWindowModel.DoTick: the tickables, the boundary check, the census, then the timer moves on.
    [Test]
    public void DoTick_TicksThenChecksTheBoundaryThenRunsTheCensusThenMovesTheTimer()
    {
        var doTick = Method(TickPatchFile, "TickPatch", "DoTick");

        var ticks = IndexOf(doTick, "TickTickable(tickable);");
        var boundary = IndexOf(doTick, "ConstantTicker.Tick();");
        var census = IndexOf(doTick, "if(Timer%VisitLinkRules.CensusInterval==0)VisitLinkCensus.Run(Timer);");
        var moves = IndexOf(doTick, "Timer+=1;");

        Assert.That(new[] { ticks, boundary, census, moves }, Is.Ordered);
        Assert.That(Method(TickerFile, "ConstantTicker", "TickNonSimulation"), Does.Contain("TickSyncCoordinator();"));
    }

    // A197: the boundary asks the policy with the start tick of the window in building.
    [Test]
    public void TheBoundaryCheck_AsksThePolicyWithTheWindowsStartTick()
    {
        var check = Method(TickerFile, "ConstantTicker", "TickSyncCoordinator");

        Assert.That(check, Does.Contain("varsync=Multiplayer.game.sync;"));
        Assert.That(check, Does.Contain(
            "if(sync.OpenWindowStartis{}start&&SyncOpinionPolicy.ClosesAtBoundary(start,TickPatch.Timer))FinishSyncWindow(sync);"));
        // No boundary rule of its own.
        Assert.That(Squash(ClientSource.Root(TickerFile)), Does.Not.Contain("%30"));
    }

    // A finished window is sent when the client is not catching up, then checked, at the boundary and at a join point.
    [Test]
    public void AFinishedWindow_IsSentThenChecked()
    {
        var finish = Method(TickerFile, "ConstantTicker", "FinishSyncWindow");

        var taken = IndexOf(finish, "varopinion=sync.FinishLocalOpinion();");
        var sent = IndexOf(finish, "if(SyncOpinionPolicy.ShouldSend(TickPatch.Simulating,Multiplayer.LocalServer!=null," +
                                   "Multiplayer.arbiterInstance,Multiplayer.session?.ConnectedToStandaloneServer==true))" +
                                   "Multiplayer.Client.SendFragmented(newClientSyncInfoPacket{SyncOpinion=opinion.ToNet()}.Serialize());");
        var check = IndexOf(finish, "sync.AddClientOpinionAndCheckDesync(opinion);");

        Assert.That(new[] { taken, sent, check }, Is.Ordered);
        Assert.That(ClientSource.Calls(ClientSource.Root(TickerFile)).Count(c => c == "sync.FinishLocalOpinion"),
            Is.EqualTo(1));
    }

    // ClientWindowModel.JoinPoint: the join point's long event asks the policy about the window in building before it
    // saves and reloads.
    [Test]
    public void AJoinPoint_AsksThePolicyAboutTheWindowInBuilding_BeforeItReloads()
    {
        var joinPoint = Method(WorldTimeFile, "AsyncWorldTimeComp", "CreateJoinPointAndUpload");
        var finish = IndexOf(joinPoint, "ConstantTicker.FinishSyncWindowBeforeJoinPoint();");
        var reload = IndexOf(joinPoint, "SaveLoad.SaveReloadAndCreateSnapshot(");
        Assert.That(finish, Is.LessThan(reload));

        var before = Method(TickerFile, "ConstantTicker", "FinishSyncWindowBeforeJoinPoint");
        Assert.That(before, Does.Contain(
            "if(sync.OpenWindowStartis{}start&&SyncOpinionPolicy.ClosesBeforeJoinPoint(start,TickPatch.Timer))FinishSyncWindow(sync);"));

        // A client that asked to rejoin while the long event waited sends nothing and checks nothing: the server has
        // no handler for an opinion in its loading state and would close the connection.
        var playing = IndexOf(before, "if(Multiplayer.Clientisnot{State:ConnectionStateEnum.ClientPlaying})return;");
        Assert.That(playing, Is.LessThan(IndexOf(before, "varsync=Multiplayer.game.sync;")));
    }

    // Every client holds the same entries in the window a join point finishes: nothing joins it between the command
    // and the long event. The command queues the event, RunCmds stops at once, and neither caller ticks while an
    // event is queued. From the next frame on the event is the current one and TickPatch.ShouldHandle is false.
    [Test]
    public void NothingRunsBetweenTheJoinPointCommandAndItsLongEvent()
    {
        Assert.That(Method(WorldTimeFile, "AsyncWorldTimeComp", "ExecuteCmd"), Does.Contain(
            "LongEventHandler.QueueLongEvent(()=>CreateJoinPointAndUpload(issuedBySelf),\"MpCreatingJoinPoint\",false,null);"));
        Assert.That(Method(TickPatchFile, "TickPatch", "RunCmds"),
            Does.Contain("if(LongEventHandler.eventQueue.Count>0)returntrue;"));
        Assert.That(Method(TickPatchFile, "TickPatch", "Prefix"), Does.Contain(
            "RunCmds();if(LongEventHandler.eventQueue.Count==0){DoUpdate(outvarworked);if(worked)workTicks++;}"));
        Assert.That(Method(TickPatchFile, "TickPatch", "DoUpdate"),
            Does.Contain("if(RunCmds())return;if(DoTick(refworked))return;"));
        Assert.That(Squash(ClientSource.Root(TickPatchFile)), Does.Contain(
            "publicstaticboolShouldHandle=>LongEventHandler.currentEvent==null&&!Multiplayer.session.desynced;"));
    }

    // ClientWindowModel.Load: a reload's new SyncCoordinator takes over the known opinions and not the window in
    // building, and the load ends with one tick of every running tickable.
    [Test]
    public void AReload_DoesNotTakeOverTheWindowInBuilding()
    {
        var constructor = Squash(Member<ConstructorDeclarationSyntax>(CoordinatorFile, "SyncCoordinator"));

        Assert.That(constructor, Does.Contain("knownClientOpinions.AddRange(prev.knownClientOpinions);"));
        Assert.That(constructor, Does.Not.Contain("currentOpinion"));
        Assert.That(Method("Saving/LoadPatch.cs", "LoadPatch", "TickAfterLoad"), Does.Contain("tickable.Tick();"));
    }

    // KnownOpinionsTest runs the list's rules; the client hands them its list and its backlog.
    [Test]
    public void TheCheck_HandsEveryOpinionToTheListsRules()
    {
        var add = Method(CoordinatorFile, "SyncCoordinator", "AddClientOpinionAndCheckDesync");

        Assert.That(add, Does.Contain(
            "varstep=KnownOpinions.Add(knownClientOpinions,newOpinion,MaxBacklog,outvaroldOpinion);"));
        Assert.That(add, Does.Contain("if(step==KnownOpinionStep.Held)return;"));
        Assert.That(add, Does.Contain("vardesyncMessage=oldOpinion.CheckForDesync(newOpinion);"));
        Assert.That(Squash(ClientSource.Root(CoordinatorFile)), Does.Contain("privateconstintMaxBacklog=30;"));

        // Nothing else adds to the list or removes from it, except the take-over at a reload.
        var coordinator = Squash(ClientSource.Root(CoordinatorFile));
        foreach (var edit in new[] { "knownClientOpinions.Add(", "knownClientOpinions.Insert(", "knownClientOpinions.Remove" })
            Assert.That(coordinator, Does.Not.Contain(edit), edit);

        var opinion = Squash(ClientSource.Root(OpinionFile));
        Assert.That(opinion, Does.Contain("intISyncWindow.StartTick=>startTick;"));
        Assert.That(opinion, Does.Contain("boolISyncWindow.IsLocal=>isLocalClientsOpinion;"));
    }

    // The initial opinions of a join and the ones the server sends while playing take the same way into the list.
    [Test]
    public void InitialAndLiveOpinions_GoThroughTheCheck()
    {
        Assert.That(Method("Networking/State/ClientLoadingState.cs", "ClientLoadingState", "HandleWorldData"),
            Does.Contain("Multiplayer.game.sync.AddClientOpinionAndCheckDesync(opinion);"));
        Assert.That(Method("Networking/State/ClientPlayingState.cs", "ClientPlayingState", "HandleDesyncCheck"),
            Does.Contain("Multiplayer.game?.sync.AddClientOpinionAndCheckDesync(ClientSyncOpinion.FromNet(packet.SyncOpinion))"));
    }
}

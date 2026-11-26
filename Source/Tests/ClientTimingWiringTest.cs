using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin where the timing lines of
// plan mt-exp1 are written. The rig and the owner check run the code.
[TestFixture]
public class ClientTimingWiringTest
{
    [Test]
    public void DoAutosave_TimesItsPhasesInTodaysOrder()
    {
        var calls = ClientSource.Calls(ClientSource.Method("Session/Autosaving.cs", "Autosaving", "DoAutosave"));

        var save = calls.IndexOf("SaveLoad.SaveGameData");
        var encode = calls.IndexOf("SaveLoad.CreateGameDataSnapshot");
        var file = calls.IndexOf("SaveGameToFile_Overwrite");
        var request = calls.IndexOf("SendAutosavingRequest");
        Assert.That(save, Is.GreaterThanOrEqualTo(0));
        Assert.That(save, Is.LessThan(encode));
        Assert.That(encode, Is.LessThan(file));
        Assert.That(file, Is.LessThan(request));

        var logs = Enumerable.Range(0, calls.Count).Where(i => calls[i] == "ClientTiming.Log").ToList();
        Assert.That(logs, Has.Count.EqualTo(2));
        Assert.That(logs[0], Is.GreaterThan(file).And.LessThan(request));
        Assert.That(logs[1], Is.GreaterThan(request));
    }

    [Test]
    public void CreateJoinPointAndUpload_LogsItsPhasesForBothRoles()
    {
        var method = ClientSource.Method("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp",
            "CreateJoinPointAndUpload");
        var calls = ClientSource.Calls(method);

        var reload = calls.IndexOf("SaveLoad.SaveReloadAndCreateSnapshot");
        var policy = calls.IndexOf("JoinPointPolicy.ShouldUpload");
        var send = calls.IndexOf("SaveLoad.SendGameData");
        var log = calls.LastIndexOf("ClientTiming.Log");
        Assert.That(reload, Is.GreaterThanOrEqualTo(0));
        Assert.That(reload, Is.LessThan(policy));
        Assert.That(policy, Is.LessThan(send));
        Assert.That(send, Is.LessThan(log));
        Assert.That(method.DescendantNodes().OfType<ReturnStatementSyntax>(), Is.Empty);
    }

    [Test]
    public void SendGameData_LogsOnlyInTheEnqueuedAction()
    {
        var method = ClientSource.Method("Saving/SaveLoad.cs", "SaveLoad", "SendGameData");
        var enqueues = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "OnMainThread.Enqueue").ToList();
        Assert.That(enqueues, Has.Count.EqualTo(1));

        var lambda = enqueues[0].ArgumentList.Arguments.Select(a => a.Expression)
            .OfType<LambdaExpressionSyntax>().Single();
        var inLambda = ClientSource.Calls(lambda).Count(c => c == "MpLog.Log");
        var inMethod = ClientSource.Calls(method).Count(c => c == "MpLog.Log");
        Assert.That(inLambda, Is.GreaterThan(0));
        Assert.That(inMethod, Is.EqualTo(inLambda));
    }

    [Test]
    public void TickCode_FeedsTheTickAccumulator()
    {
        var doTick = ClientSource.Calls(ClientSource.Method("Patches/TickPatch.cs", "TickPatch", "DoTick"));
        var begin = doTick.IndexOf("ClientTiming.Ticks.BeginTimerTick");
        var tickable = doTick.IndexOf("TickTickable");
        var constant = doTick.IndexOf("ConstantTicker.Tick");
        var add = doTick.IndexOf("ClientTiming.Ticks.AddTimerTick");
        Assert.That(begin, Is.GreaterThanOrEqualTo(0));
        Assert.That(begin, Is.LessThan(tickable));
        Assert.That(tickable, Is.LessThan(constant));
        Assert.That(constant, Is.LessThan(add));

        var tickTickable = ClientSource.Method("Patches/TickPatch.cs", "TickPatch", "TickTickable");
        Assert.That(ClientSource.Calls(tickTickable), Does.Contain("ClientTiming.Ticks.AddTickable"));
        // One AddTickable per Tick() call: the call and the timestamps sit inside the while loop.
        var adds = tickTickable.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "ClientTiming.Ticks.AddTickable").ToList();
        Assert.That(adds, Has.Count.EqualTo(1));
        Assert.That(adds[0].Ancestors().OfType<WhileStatementSyntax>().Any(), Is.True);
        var stamps = tickTickable.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "TimingClock.Timestamp").ToList();
        Assert.That(stamps, Is.Not.Empty);
        Assert.That(stamps.All(i => i.Ancestors().OfType<WhileStatementSyntax>().Any()), Is.True);
        Assert.That(ClientSource.Calls(ClientSource.Method("AsyncTime/AsyncTimeComp.cs", "AsyncTimeComp", "Tick")),
            Does.Contain("ClientTiming.Ticks.AddMapParts"));
        Assert.That(ClientSource.Calls(ClientSource.Method("Patches/TickPatch.cs", "TickPatch", "Reset")),
            Does.Contain("ClientTiming.Ticks.Reset"));
    }

    [Test]
    public void TickCode_OnlyWritesTheTickAccumulator()
    {
        var allowed = new[]
        {
            "ClientTiming.Ticks.BeginTimerTick", "ClientTiming.Ticks.AddTimerTick", "ClientTiming.Ticks.AddTickable",
            "ClientTiming.Ticks.AddMapParts", "ClientTiming.Ticks.Reset"
        };
        foreach (var file in new[] { "Patches/TickPatch.cs", "AsyncTime/AsyncTimeComp.cs" })
        {
            var ticks = ClientSource.Calls(ClientSource.Root(file)).Where(c => c.StartsWith("ClientTiming.Ticks."));
            Assert.That(ticks, Is.All.AnyOf(allowed), file);
        }
    }

    [Test]
    public void CreateJoinPointAndUpload_ReportsTheTicksFirst()
    {
        var calls = ClientSource.Calls(ClientSource.Method("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp",
            "CreateJoinPointAndUpload"));
        var take = calls.IndexOf("ClientTiming.Ticks.TakeLine");
        var log = calls.IndexOf("ClientTiming.Log");
        var reload = calls.IndexOf("SaveLoad.SaveReloadAndCreateSnapshot");
        Assert.That(take, Is.GreaterThanOrEqualTo(0));
        Assert.That(take, Is.LessThan(log));
        Assert.That(log, Is.LessThan(reload));
    }

    [Test]
    public void ReplayBenchmark_ResetsAndWritesTheTickLine()
    {
        var calls = ClientSource.Calls(ClientSource.Method("MultiplayerStatic.cs", "MultiplayerStatic",
            "HandleCommandLine"));
        var tickables = calls.IndexOf("TickPatch.AllTickables.Do");
        var reset = calls.IndexOf("ClientTiming.Ticks.Reset");
        var take = calls.IndexOf("ClientTiming.Ticks.TakeLine");
        var write = calls.IndexOf("File.WriteAllText");
        Assert.That(tickables, Is.GreaterThanOrEqualTo(0));
        Assert.That(reset, Is.GreaterThan(tickables));
        Assert.That(take, Is.GreaterThanOrEqualTo(0));
        Assert.That(take, Is.LessThan(write));
    }
}

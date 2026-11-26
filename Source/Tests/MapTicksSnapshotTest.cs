using System.Collections;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;

namespace Tests;

// A joiner loads the game on a worker thread (Loader.ReloadGame queues an asynchronous long event) and is already in
// ClientPlaying, so the main thread keeps handling packets meanwhile. The first packet of a kind compiles its handler,
// and the mono JIT-done callback that JittedMethods installs reads the per-map ticks of Multiplayer.game.asyncTimeComps
// on the main thread while the worker thread adds to that list (SavingPatches.SaveMapComps). List<T>.Add stores the
// new count before the new item, so the reader can see a null entry; the exception then escaped the callback into the
// method being compiled, here the Server_SyncInfo handler, and the client stopped its session (A182 D6 run 1,
// A186 R1-red try 1; fixed in A190).
[TestFixture]
public class MapTicksSnapshotTest
{
    private sealed class Comp(int mapTicks)
    {
        public readonly int mapTicks = mapTicks;
    }

    // The list as the main thread sees it while the worker thread is inside List<T>.Add: the count already counts the
    // new comp, its slot is still empty.
    [Test]
    public void Take_MarksTheSlotAnAddOnAnotherThreadHasNotStoredYet()
    {
        var comps = new List<Comp?> { new(5), new(7), null };

        Assert.That(MapTicksSnapshot.Take(comps, c => c!.mapTicks),
            Is.EqualTo(new[] { 5, 7, MapTicksSnapshot.Missing }));
    }

    // An empty slot before a filled one (a weakly ordered processor) keeps the later comp at its position.
    [Test]
    public void Take_KeepsEveryCompAtItsPosition()
    {
        var comps = new List<Comp?> { new(5), null, new(9) };

        Assert.That(MapTicksSnapshot.Take(comps, c => c!.mapTicks),
            Is.EqualTo(new[] { 5, MapTicksSnapshot.Missing, 9 }));
    }

    // Any other exception from a list another thread is changing leaves the ticks out; it must not reach the method
    // being compiled.
    [Test]
    public void Take_ReturnsNullWhenTheListFailsWhileItIsRead()
    {
        Assert.That(MapTicksSnapshot.Take(new FailingList(), c => c.mapTicks), Is.Null);
    }

    [Test]
    public void Take_ReadsEveryCompInOrder()
    {
        var comps = new List<Comp> { new(3), new(1), new(2) };

        Assert.That(MapTicksSnapshot.Take(comps, c => c.mapTicks), Is.EqualTo(new[] { 3, 1, 2 }));
    }

    [Test]
    public void Take_WithoutAGameIsNull()
    {
        Assert.That(MapTicksSnapshot.Take<Comp>(null, c => c.mapTicks), Is.Null);
    }

    [Test]
    public void Take_OfAnEmptyListIsEmpty()
    {
        Assert.That(MapTicksSnapshot.Take(new List<Comp>(), c => c.mapTicks), Is.Empty);
    }

    // ---- the callback in the client ----

    private const string Source = "Desyncs/JittedMethods.cs";

    private static LambdaExpressionSyntax JitDoneCallback()
    {
        var init = ClientSource.Method(Source, "JittedMethods", "Init");
        var call = init.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "Native.mono_profiler_set_jit_done_callback");
        return call.ArgumentList.Arguments.Select(a => a.Expression).OfType<LambdaExpressionSyntax>().Single();
    }

    [Test]
    public void TheCallbackReadsTheMapTicksThroughTake()
    {
        var callback = JitDoneCallback();
        var calls = ClientSource.Calls(callback);

        Assert.That(calls, Does.Contain("MapTicksSnapshot.Take"));
        Assert.That(callback.ToString(), Does.Not.Contain("asyncTimeComps."), "no other read of the list");
    }

    // The callback runs inside the JIT, in whatever main-thread code first calls a method. An exception it lets out
    // fails that code instead, so the callback catches every exception.
    [Test]
    public void TheCallbackLetsNoExceptionOut()
    {
        var callback = JitDoneCallback();
        var body = (BlockSyntax)callback.Body;
        var tries = body.Statements.OfType<TryStatementSyntax>().ToList();

        Assert.That(tries, Has.Count.EqualTo(1));
        var guarded = tries[0].Block.Statements;
        var outside = body.Statements.Where(s => s != tries[0]).ToList();
        Assert.That(outside.Select(s => s.ToString().Replace(" ", "")), Is.EqualTo(new[] { "if(adding)return;" }),
            "only the reentry check sits outside the try");
        Assert.That(guarded, Is.Not.Empty);

        var catchAll = tries[0].Catches.Where(c =>
            c.Filter == null && (c.Declaration == null || c.Declaration.Type.ToString() is "Exception" or "System.Exception"));
        Assert.That(catchAll.ToList(), Has.Count.EqualTo(1), "one catch of every exception, without a filter");
        Assert.That(catchAll.Single().Block.DescendantNodes().OfType<ThrowStatementSyntax>(), Is.Empty,
            "the catch rethrows nothing");
    }

    // The worker thread's JIT callbacks must not clear the main thread's reentry flag.
    [Test]
    public void TheReentryFlagIsPerThread()
    {
        var field = ClientSource.Root(Source).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Single(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "adding"));

        Assert.That(field.AttributeLists.SelectMany(l => l.Attributes).Select(a => a.Name.ToString()),
            Does.Contain("ThreadStatic"));
    }

    private sealed class FailingList : IReadOnlyList<Comp>
    {
        public int Count => 2;

        public Comp this[int index] =>
            index == 0 ? new Comp(1) : throw new ArgumentOutOfRangeException(nameof(index));

        public IEnumerator<Comp> GetEnumerator() => throw new InvalidOperationException("Collection was modified");

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

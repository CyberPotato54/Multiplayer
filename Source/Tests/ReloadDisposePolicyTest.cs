using System.Runtime.CompilerServices;
using Multiplayer.Common;
using Decision = Multiplayer.Common.ReloadDisposePolicy.Decision;

namespace Tests;

// Every reload path of the client disposes the current game before it clears maps and world (ReloadDisposal, which
// asks ReloadDisposeGuard). The rule: dispose a game that exists, once, and only on the main thread, where Map.Dispose
// can call Object.Destroy and Resources.UnloadUnusedAssets. Off the main thread it would throw and abort the reload.
[TestFixture]
public class ReloadDisposePolicyTest
{
    [TestCase(true, false, true, ExpectedResult = Decision.Dispose)]           // a reload with a game on the main thread
    [TestCase(false, false, true, ExpectedResult = Decision.NoGame)]           // the first join from the main menu
    [TestCase(false, false, false, ExpectedResult = Decision.NoGame)]
    [TestCase(true, true, true, ExpectedResult = Decision.AlreadyDisposed)]    // a second path on the same game
    [TestCase(true, true, false, ExpectedResult = Decision.AlreadyDisposed)]
    [TestCase(true, false, false, ExpectedResult = Decision.NotOnMainThread)]  // a long event's worker thread
    public Decision Decide(bool gameExists, bool alreadyDisposed, bool onMainThread) =>
        ReloadDisposePolicy.Decide(gameExists, alreadyDisposed, onMainThread);

    [Test]
    public void EveryCombination_DisposesOnlyAnExistingUndisposedGameOnTheMainThread()
    {
        foreach (var gameExists in new[] { false, true })
        foreach (var alreadyDisposed in new[] { false, true })
        foreach (var onMainThread in new[] { false, true })
        {
            var decision = ReloadDisposePolicy.Decide(gameExists, alreadyDisposed, onMainThread);
            var expected = !gameExists ? Decision.NoGame
                : alreadyDisposed ? Decision.AlreadyDisposed
                : onMainThread ? Decision.Dispose
                : Decision.NotOnMainThread;
            Assert.That(decision, Is.EqualTo(expected),
                $"gameExists={gameExists} alreadyDisposed={alreadyDisposed} onMainThread={onMainThread}");
        }
    }

    private class FakeGame;

    [Test]
    public void Guard_DisposesEachGameOnce()
    {
        var guard = new ReloadDisposeGuard<FakeGame>();
        var game = new FakeGame();

        Assert.That(guard.Decide(game, onMainThread: true), Is.EqualTo(Decision.Dispose));
        Assert.That(guard.Decide(game, onMainThread: true), Is.EqualTo(Decision.AlreadyDisposed));
        Assert.That(guard.Decide(game, onMainThread: false), Is.EqualTo(Decision.AlreadyDisposed));
    }

    [Test]
    public void Guard_DisposesTheNextGameAfterAReload()
    {
        var guard = new ReloadDisposeGuard<FakeGame>();
        var first = new FakeGame();
        var second = new FakeGame();

        Assert.That(guard.Decide(first, onMainThread: true), Is.EqualTo(Decision.Dispose));
        Assert.That(guard.Decide(second, onMainThread: true), Is.EqualTo(Decision.Dispose));
        Assert.That(guard.Decide(second, onMainThread: true), Is.EqualTo(Decision.AlreadyDisposed));
    }

    [Test]
    public void Guard_WithoutAGame_DisposesNothing()
    {
        var guard = new ReloadDisposeGuard<FakeGame>();

        Assert.That(guard.Decide(null, onMainThread: true), Is.EqualTo(Decision.NoGame));
        Assert.That(guard.Decide(null, onMainThread: false), Is.EqualTo(Decision.NoGame));
    }

    [Test]
    public void Guard_OffTheMainThread_RefusesAndDoesNotMarkTheGame()
    {
        var guard = new ReloadDisposeGuard<FakeGame>();
        var game = new FakeGame();

        Assert.That(guard.Decide(game, onMainThread: false), Is.EqualTo(Decision.NotOnMainThread));
        Assert.That(guard.Decide(game, onMainThread: true), Is.EqualTo(Decision.Dispose));
    }

    [Test]
    public void Guard_DoesNotKeepTheDisposedGameAlive()
    {
        var guard = new ReloadDisposeGuard<FakeGame>();
        var weak = DisposeAndForget(guard);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.That(weak.IsAlive, Is.False);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference DisposeAndForget(ReloadDisposeGuard<FakeGame> guard)
    {
        var game = new FakeGame();
        Assert.That(guard.Decide(game, onMainThread: true), Is.EqualTo(Decision.Dispose));
        return new WeakReference(game);
    }
}

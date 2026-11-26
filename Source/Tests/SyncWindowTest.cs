using Multiplayer.Common;

namespace Tests;

// The windows of the desync check: which ticks one sync opinion of a client covers. A window is named by its start
// tick alone, on the client (KnownOpinions) and on a standalone server (StandaloneSyncMonitor), so no client may build
// two windows with one start tick, and every client must build the same windows.
//
// A197: a join point on a multiple of 60 made every client send two windows that begin at its tick, the short one the
// tick after the load opened and the one the visit link census opened. The server compared the long one of a player
// with the short one of the reference and reported a desync that was none (rig B, joinpoint, window 4920).
//
// The model is ClientWindowModel; SyncWindowWiringTest ties it to the client's source.
[TestFixture]
public class SyncWindowTest
{
    private static readonly bool[] Both = [false, true];

    // Join point timer values around two boundaries: multiples of 60 and of 30, the values next to them, others.
    private static IEnumerable<int> JoinPointTimers() => Enumerable.Range(4861, 130);

    // A client that has played since a boundary, runs a join point at the given timer value, then plays on. One
    // command runs at the join point's timer value before it and one after it.
    private static ClientWindowModel Reloaded(int joinPoint, bool census, bool running = true, int until = 0)
    {
        var client = new ClientWindowModel(4831, census, running);
        client.DoTicksUntil(joinPoint);
        client.Command("before");
        client.JoinPoint();
        AfterJoinPoint(client, until > 0 ? until : joinPoint + 100);
        return client;
    }

    // What every client runs from a join point on, also a player who joins from it.
    private static void AfterJoinPoint(ClientWindowModel client, int until)
    {
        client.Command("after");
        client.DoTicksUntil(until);
    }

    private static List<string> Texts(IEnumerable<ClientWindowModel.Window> windows) =>
        windows.Select(w => w.ToString()).ToList();

    [TestCase(4891, 4920, ExpectedResult = true)]
    [TestCase(4860, 4890, ExpectedResult = true)]
    [TestCase(0, 30, ExpectedResult = true)]
    [TestCase(4891, 4919, ExpectedResult = false)]
    [TestCase(4891, 4921, ExpectedResult = false)]
    // A window that began at the boundary's own timer value stays open.
    [TestCase(4920, 4920, ExpectedResult = false)]
    [TestCase(5010, 5010, ExpectedResult = false)]
    [TestCase(0, 0, ExpectedResult = false)]
    public bool ClosesAtBoundary(int startTick, int timer) => SyncOpinionPolicy.ClosesAtBoundary(startTick, timer);

    [TestCase(4891, 4920, ExpectedResult = true)]
    [TestCase(4919, 4920, ExpectedResult = true)]
    [TestCase(4920, 4925, ExpectedResult = true)]
    // A window that began at the join point's timer value holds only commands of that value. It is dropped.
    [TestCase(4920, 4920, ExpectedResult = false)]
    public bool ClosesBeforeJoinPoint(int startTick, int timer) =>
        SyncOpinionPolicy.ClosesBeforeJoinPoint(startTick, timer);

    // Away from a load the windows are the ones every build so far made: from the tick after a boundary to the next
    // boundary, and with the visit link census from the census of a multiple of 60 to the next boundary.
    [Test]
    public void WithoutAJoinPoint_WindowsRunFromBoundaryToBoundary()
    {
        var plain = new ClientWindowModel(4831, census: false);
        plain.DoTicksUntil(4951);
        Assert.That(plain.Starts, Is.EqualTo(new[] { 4831, 4861, 4891, 4921 }));
        Assert.That(plain.Finished[1].Entries, Is.EqualTo(Enumerable.Range(4861, 30).Select(t => $"tick@{t}")));

        var linked = new ClientWindowModel(4831, census: true);
        linked.DoTicksUntil(4951);
        Assert.That(linked.Starts, Is.EqualTo(new[] { 4831, 4860, 4891, 4920 }));
        Assert.That(linked.Finished[1].Entries,
            Is.EqualTo(new[] { "census@4860" }.Concat(Enumerable.Range(4861, 30).Select(t => $"tick@{t}"))));
    }

    // A197, the rig's numbers: a join point at 4920 in an async multifaction game.
    [Test]
    public void AJoinPointOnAMultipleOf60_StartsOneWindowAtItsTick()
    {
        var client = Reloaded(4920, census: true, until: 5011);

        Assert.That(client.Starts.Count(s => s == 4920), Is.EqualTo(1), string.Join(", ", client.Starts));
        Assert.That(client.Starts, Is.Unique);
    }

    // That one window holds the tick after the load, the rest of the join point's timer value, the census and the next
    // thirty ticks: what the two windows held before.
    [Test]
    public void AJoinPointOnAMultipleOf60_ItsWindowRunsFromTheLoadToTheNextBoundary()
    {
        var client = Reloaded(4920, census: true, until: 5011);

        var window = client.Finished.First(w => w.Start == 4920);
        Assert.That(window.Entries, Is.EqualTo(
            new[] { "afterload@4920", "after@4920", "tick@4920", "census@4920" }
                .Concat(Enumerable.Range(4921, 30).Select(t => $"tick@{t}"))));
        Assert.That(client.Starts.SkipWhile(s => s != 4920), Is.EqualTo(new[] { 4920, 4951, 4980 }));
    }

    // The same without the census (a join point on a multiple of 30): one window to the next boundary, where a short
    // one and a full one were sent before.
    [Test]
    public void AJoinPointOnAMultipleOf30_ItsWindowRunsFromTheLoadToTheNextBoundary()
    {
        var client = Reloaded(5010, census: true, until: 5101);

        var window = client.Finished.First(w => w.Start == 5010);
        Assert.That(window.Entries, Is.EqualTo(
            new[] { "afterload@5010", "after@5010", "tick@5010" }
                .Concat(Enumerable.Range(5011, 30).Select(t => $"tick@{t}"))));
        Assert.That(client.Starts.SkipWhile(s => s != 5010), Is.EqualTo(new[] { 5010, 5040, 5071 }));
    }

    // A197's second trigger: in a paused game the first command after an idle stretch opens a window. On a multiple
    // of 60 the boundary closed it at once and the census opened another with the same start tick.
    [Test]
    public void TheFirstCommandAfterAnIdleStretch_OnACensusTick_StartsOneWindow()
    {
        var client = new ClientWindowModel(4831, census: true, running: false);
        client.DoTicksUntil(4980);
        client.Command("speed");
        client.DoTicksUntil(5041);

        Assert.That(client.Starts, Is.EqualTo(new[] { 4860, 4920, 4980 }));
        Assert.That(client.Finished[2].Entries, Is.EqualTo(new[] { "speed@4980", "census@4980" }));
    }

    [Test]
    public void NoTwoWindowsStartAtTheSameTick_WhereverAJoinPointLands()
    {
        foreach (var joinPoint in JoinPointTimers())
        foreach (var census in Both)
        foreach (var running in Both)
        {
            var client = Reloaded(joinPoint, census, running);
            Assert.That(client.Starts, Is.Unique,
                $"join point {joinPoint}, census {census}, running {running}: {string.Join(", ", client.Starts)}");
            Assert.That(client.Starts, Is.Ordered, $"join point {joinPoint}, census {census}, running {running}");
        }
    }

    // A player who joins from the join point starts with the tick after the load. Every window a client that reloaded
    // there builds from that tick on must be the window the joiner builds: the joiner compares its own against them,
    // and a difference is a desync report against a player who has none.
    [Test]
    public void APlayerWhoJoinsFromAJoinPoint_BuildsTheWindowsOfTheClientsThatReloadedThere()
    {
        foreach (var joinPoint in JoinPointTimers())
        foreach (var census in Both)
        foreach (var running in Both)
        {
            var reloaded = Reloaded(joinPoint, census, running);
            var joiner = ClientWindowModel.Joiner(joinPoint, census, running);
            AfterJoinPoint(joiner, joinPoint + 100);

            var where = $"join point {joinPoint}, census {census}, running {running}";
            Assert.That(Texts(reloaded.Finished.Where(w => w.Start >= joinPoint)), Is.EqualTo(Texts(joiner.Finished)),
                where);

            // No window runs across the reload: a joiner could not build it.
            foreach (var window in reloaded.Finished.Where(w => w.Start < joinPoint))
                Assert.That(window.Entries, Has.None.StartsWith("afterload@").And.None.StartsWith("after@"), where);
        }
    }

    // The older gap A197 noted: the reload started a new SyncCoordinator without the window in building, so the ticks
    // since the last boundary (4891 to 4919 at the rig's join point) were never checked.
    [Test]
    public void AJoinPoint_FinishesTheWindowInBuilding()
    {
        var client = Reloaded(4920, census: true);

        var window = client.Finished.SingleOrDefault(w => w.Start == 4891);
        Assert.That(window, Is.Not.Null, string.Join(", ", client.Starts));
        Assert.That(window!.Entries, Is.EqualTo(
            Enumerable.Range(4891, 29).Select(t => $"tick@{t}").Concat(["before@4920", "joinpoint@4920"])));
    }

    [Test]
    public void EveryTickBeforeAJoinPoint_IsInOneFinishedWindow()
    {
        foreach (var joinPoint in JoinPointTimers())
        foreach (var census in Both)
        {
            var client = Reloaded(joinPoint, census);
            var entries = client.Finished.SelectMany(w => w.Entries).ToList();

            foreach (var tick in Enumerable.Range(4831, joinPoint - 4831))
                Assert.That(entries.Count(e => e == $"tick@{tick}"), Is.EqualTo(1),
                    $"join point {joinPoint}, census {census}, tick {tick}");
        }
    }

    // The join point command can open the window itself: the tick before was a boundary, or the game is paused. That
    // window holds only the commands of this timer value. It is dropped, as before: sent, it would share its start tick
    // with the window the load opens.
    [Test]
    public void AWindowThatBeganAtTheJoinPointsTimerValue_IsDropped()
    {
        var client = Reloaded(4861, census: false);

        Assert.That(client.Starts.Take(2), Is.EqualTo(new[] { 4831, 4861 }));
        Assert.That(client.Finished[1].Entries.Take(3), Is.EqualTo(new[] { "afterload@4861", "after@4861", "tick@4861" }));
        Assert.That(client.Finished.SelectMany(w => w.Entries), Has.None.EqualTo("joinpoint@4861"));
    }
}

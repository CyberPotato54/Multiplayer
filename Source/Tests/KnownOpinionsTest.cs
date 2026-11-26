using Multiplayer.Common;

namespace Tests;

// The list a client keeps its own sync opinions and the reference's in until the counterpart arrives
// (SyncCoordinator.knownClientOpinions, rules in KnownOpinions).
//
// A player who joins gets the reference's newest opinions with the world (the initial opinions) and adds them once the
// load has ended. The connection is already in the playing state while the game loads, so opinions the reference sends
// meanwhile reach the list first. The initial ones were appended behind them. The oldest known opinion was then a newer
// one, every window of the catch-up was skipped as "not lined up" until the joiner reached it, and the initial opinions
// were removed as too old without a comparison (lane J's Important; "oldest known one" in 312 joiner logs). A194's
// "known opinions are not sorted" is the same list seen in a resync: 16080 and later sat in front of 15480 to 15960.
[TestFixture]
public class KnownOpinionsTest
{
    private const int MaxBacklog = 30;

    private sealed class Window(int startTick, bool isLocal, string content = "") : ISyncWindow
    {
        public int StartTick => startTick;
        public bool IsLocal => isLocal;
        public string Content => content;
        public bool Cleared { get; private set; }
        public void Clear() => Cleared = true;
        public override string ToString() => $"{(isLocal ? "local" : "remote")} {startTick}{content}";
    }

    private static Window Local(int startTick, string content = "") => new(startTick, true, content);
    private static Window Remote(int startTick, string content = "") => new(startTick, false, content);

    // A client's list and what its check did with each opinion.
    private sealed class Client
    {
        public readonly List<Window> Known = [];
        public readonly List<(Window Old, Window New)> Compared = [];
        public readonly List<Window> NotAligned = [];

        public KnownOpinionStep Add(Window opinion)
        {
            var step = KnownOpinions.Add(Known, opinion, MaxBacklog, out var counterpart);
            if (step == KnownOpinionStep.Compare) Compared.Add((counterpart!, opinion));
            if (step == KnownOpinionStep.NotAligned) NotAligned.Add(opinion);
            return step;
        }

        public void AddAll(IEnumerable<Window> opinions)
        {
            foreach (var opinion in opinions) Add(opinion);
        }

        public IEnumerable<int> KnownStarts => Known.Select(w => w.StartTick);
        public IEnumerable<int> ComparedStarts => Compared.Select(pair => pair.New.StartTick);
    }

    // Start ticks from first to last in steps of 30.
    private static IEnumerable<int> Every30(int first, int last) =>
        Enumerable.Range(0, (last - first) / 30 + 1).Select(i => first + i * 30);

    // ---- The rules that stay as they were ----

    [Test]
    public void TheFirstOpinion_Waits()
    {
        var client = new Client();

        Assert.That(client.Add(Local(31)), Is.EqualTo(KnownOpinionStep.Held));
        Assert.That(client.KnownStarts, Is.EqualTo(new[] { 31 }));
    }

    [Test]
    public void AClientAheadOfTheReference_ComparesEachWindowWhenTheReferencesArrives()
    {
        var client = new Client();
        client.AddAll([Local(31), Local(61), Local(91)]);

        Assert.That(client.Add(Remote(31)), Is.EqualTo(KnownOpinionStep.Compare));
        Assert.That(client.Add(Remote(61)), Is.EqualTo(KnownOpinionStep.Compare));

        Assert.That(client.ComparedStarts, Is.EqualTo(new[] { 31, 61 }));
        Assert.That(client.Compared.Select(pair => pair.Old.IsLocal), Is.All.True);
        Assert.That(client.KnownStarts, Is.EqualTo(new[] { 91 }));
    }

    [Test]
    public void AnOpinionOfTheOtherSide_RemovesTheOlderOnes()
    {
        var client = new Client();
        var old = new[] { Local(31), Local(61) };
        client.AddAll(old);
        client.Add(Local(91));

        Assert.That(client.Add(Remote(91)), Is.EqualTo(KnownOpinionStep.Compare));

        Assert.That(old.Select(w => w.Cleared), Is.All.True);
        Assert.That(client.Known, Is.Empty);
    }

    [Test]
    public void AnOpinionOfTheOtherSideNewerThanEveryKnownOne_Waits()
    {
        var client = new Client();
        client.AddAll([Local(31), Local(61)]);

        Assert.That(client.Add(Remote(121)), Is.EqualTo(KnownOpinionStep.Held));

        Assert.That(client.Known.Select(w => w.ToString()), Is.EqualTo(new[] { "remote 121" }));
    }

    [Test]
    public void AnOpinionThatDoesNotLineUp_IsNotKept_AndTheListStays()
    {
        var client = new Client();
        client.AddAll([Remote(61), Remote(91)]);
        var early = Local(31);

        Assert.That(client.Add(early), Is.EqualTo(KnownOpinionStep.NotAligned));

        Assert.That(client.KnownStarts, Is.EqualTo(new[] { 61, 91 }));
        Assert.That(client.Compared, Is.Empty);
        // The caller clears it (SyncCoordinator.AddClientOpinionAndCheckDesync).
        Assert.That(early.Cleared, Is.False);
    }

    [Test]
    public void AClientsOwnBacklog_KeepsItsNewestOpinions()
    {
        var client = new Client();
        var own = Every30(31, 31 + 34 * 30).Select(t => Local(t)).ToList();
        client.AddAll(own);

        Assert.That(client.KnownStarts, Is.EqualTo(own.Skip(5).Select(w => w.StartTick)));
        Assert.That(own.Take(5).Select(w => w.Cleared), Is.All.True);
        Assert.That(own.Skip(5).Select(w => w.Cleared), Is.All.False);
    }

    // ---- Lane J: the initial opinions behind a live one ----

    // The numbers of run 20261118-184426-second-colony, b\Player.log:4188-4245: "Initial sync opinions: 541...811",
    // then "local starts at 0, the oldest known one at 871".
    [Test]
    public void InitialOpinionsAddedBehindALiveOne_AreComparedDuringTheCatchUp()
    {
        var client = new Client();

        // During the load: the reference's next opinion arrives.
        client.Add(Remote(871));
        // After the load: the initial opinions.
        client.AddAll(Every30(541, 811).Select(t => Remote(t)));

        // The catch-up from the join point at 0.
        client.Add(Local(0));
        client.AddAll(Every30(31, 901).Select(t => Local(t)));

        // The reference sent no window 841 here, so the joiner's has nothing to be compared with.
        Assert.That(client.ComparedStarts, Is.EqualTo(Every30(541, 811).Append(871)));
        Assert.That(client.NotAligned.Select(w => w.StartTick),
            Is.EqualTo(new[] { 0 }.Concat(Every30(31, 511)).Append(841)));
    }

    // A194, run 20261120-064501-vl14, b\Player.log:4502-4531: initial opinions 15480 to 15960, and 16080, 16111 and
    // 16140 in front of them.
    [Test]
    public void TheReferencesOpinions_AreListedByStartTick_HoweverTheyArrive()
    {
        var client = new Client();
        var initial = new[] { 15480, 15511, 15540, 15600, 15660, 15720, 15780, 15840, 15900, 15960 };

        client.AddAll(new[] { 16080, 16111, 16140 }.Select(t => Remote(t)));
        client.AddAll(initial.Select(t => Remote(t)));
        client.Add(Remote(16171));

        Assert.That(client.KnownStarts, Is.Ordered);
        Assert.That(client.KnownStarts, Is.EqualTo(initial.Concat([16080, 16111, 16140, 16171])));
    }

    // Two opinions with one start tick keep the order they were sent in, so the first is compared with the first.
    [Test]
    public void OpinionsWithOneStartTick_KeepTheirOrder()
    {
        var client = new Client();
        client.AddAll([Remote(4951), Remote(4920, " short"), Remote(4920, " long"), Remote(4891)]);

        Assert.That(client.Known.Select(w => w.ToString()),
            Is.EqualTo(new[] { "remote 4891", "remote 4920 short", "remote 4920 long", "remote 4951" }));

        client.Add(Local(4920));
        client.Add(Local(4920));
        Assert.That(client.Compared.Select(pair => pair.Old.Content), Is.EqualTo(new[] { " short", " long" }));
    }

    // A full list of the reference's opinions: the joiner is more than thirty windows behind. It reaches the oldest
    // ones first, so those stay and a newer one is not taken. Before, the oldest was removed for each new one, and a
    // joiner whose load or catch-up outlasted the backlog compared nothing until it was nearly level
    // (run 20261120-090724-vl14, b\Player.log: all ten initial opinions and six live ones left unchecked).
    [Test]
    public void AFullBacklogOfTheReference_KeepsTheOldestOpinions()
    {
        var client = new Client();
        var live = Every30(1231, 1231 + 39 * 30).Select(t => Remote(t)).ToList();
        var initial = Every30(931, 1201).Select(t => Remote(t)).ToList();

        // A slow load: forty opinions arrive before the initial ones are added.
        client.AddAll(live);
        client.AddAll(initial);

        Assert.That(client.Known, Has.Count.EqualTo(MaxBacklog));
        Assert.That(client.KnownStarts, Is.EqualTo(Every30(931, 931 + 29 * 30)));
        Assert.That(initial.Select(w => w.Cleared), Is.All.False);
        Assert.That(live.Skip(20).Select(w => w.Cleared), Is.All.True);

        // The catch-up reaches them in order.
        client.AddAll(Every30(31, 1231).Select(t => Local(t)));
        Assert.That(client.ComparedStarts, Is.EqualTo(Every30(931, 1231)));
    }

    // While the joiner compares, the list has room again and takes the reference's new opinions.
    [Test]
    public void AfterAComparison_TheListTakesTheNextOpinionOfTheReference()
    {
        var client = new Client();
        client.AddAll(Every30(31, 31 + 29 * 30).Select(t => Remote(t)));
        var refused = Remote(31 + 30 * 30);
        client.Add(refused);
        Assert.That(refused.Cleared, Is.True);

        Assert.That(client.Add(Local(31)), Is.EqualTo(KnownOpinionStep.Compare));
        var next = Remote(31 + 31 * 30);
        client.Add(next);

        Assert.That(next.Cleared, Is.False);
        Assert.That(client.Known.Last(), Is.SameAs(next));
        Assert.That(client.Known, Has.Count.EqualTo(MaxBacklog));
    }

    // ---- No comparison of windows that are not the same window ----

    // Whatever order opinions arrive in, a comparison pairs one local and one remote opinion with one start tick, the
    // list holds one side, and it is in start tick order.
    [Test]
    public void InAnyArrivalOrder_OnlyOpinionsWithOneStartTickAreCompared()
    {
        for (var seed = 1; seed <= 200; seed++)
        {
            var random = new Random(seed);
            var client = new Client();

            // A joiner: a batch of live opinions, then a batch of older initial ones, then catch-up windows and more
            // live ones in a random interleaving. Some start ticks are off the 30 grid on both sides (a join point).
            var grid = Enumerable.Range(0, 80).Select(i => i * 30 + (random.Next(8) == 0 ? random.Next(1, 30) : 1))
                .Distinct().OrderBy(t => t).ToList();
            var joinAt = random.Next(20, 60);
            var liveDuringLoad = random.Next(0, 5);

            foreach (var t in grid.Skip(joinAt).Take(liveDuringLoad)) client.Add(Remote(t));
            foreach (var t in grid.Skip(joinAt - 10).Take(10)) client.Add(Remote(t));

            var locals = new Queue<int>(grid.Skip(random.Next(0, joinAt - 10)));
            var remotes = new Queue<int>(grid.Skip(joinAt + liveDuringLoad));
            while (locals.Count > 0 || remotes.Count > 0)
            {
                // The joiner replays faster than the reference plays.
                var local = remotes.Count == 0 || locals.Count > 0 && random.Next(4) != 0;
                client.Add(local ? Local(locals.Dequeue()) : Remote(remotes.Dequeue()));

                Assert.That(client.Known.Select(w => w.IsLocal).Distinct().Count(), Is.LessThanOrEqualTo(1), $"seed {seed}");
                Assert.That(client.KnownStarts, Is.Ordered, $"seed {seed}");
                Assert.That(client.Known, Has.Count.LessThanOrEqualTo(MaxBacklog), $"seed {seed}");
            }

            foreach (var (old, @new) in client.Compared)
            {
                Assert.That(old.StartTick, Is.EqualTo(@new.StartTick), $"seed {seed}");
                Assert.That(old.IsLocal, Is.Not.EqualTo(@new.IsLocal), $"seed {seed}");
            }

            Assert.That(client.ComparedStarts, Is.Unique, $"seed {seed}");
        }
    }

    // What every client runs from a join point on: a command every 77 timer values, the first right after the join
    // point's reload, so a paused game has windows too.
    private static void Play(ClientWindowModel client, int joinPoint, int until)
    {
        while (client.Timer < until)
        {
            if ((client.Timer - joinPoint) % 77 == 0) client.Command("cmd");
            client.DoTick();
        }
    }

    // The whole join in one piece, with the windows of ClientWindowModel: the reference reloaded at the join point, the
    // joiner loads it and catches up. One opinion of the reference arrives during the load, the initial ones are added
    // behind it. Every window of the joiner that the reference also sent is compared, and each pair holds the same
    // entries: a joiner without a desync is never reported.
    [Test]
    public void AJoinersCatchUp_ComparesEveryWindowTheReferenceSent_AndEachPairIsEqual()
    {
        foreach (var joinPoint in new[] { 4861, 4875, 4890, 4891, 4920, 4921, 4935, 4950, 4980 })
        foreach (var census in new[] { false, true })
        foreach (var running in new[] { false, true })
        {
            var where = $"join point {joinPoint}, census {census}, running {running}";

            var reference = new ClientWindowModel(4831, census, running);
            reference.DoTicksUntil(joinPoint);
            reference.JoinPoint();
            Play(reference, joinPoint, joinPoint + 400);

            var joiner = ClientWindowModel.Joiner(joinPoint, census, running);
            Play(joiner, joinPoint, joinPoint + 400);

            // The joiner asks for the world when the reference has sent its windows up to 200 ticks past the join
            // point. The server holds the newest ten of them.
            var sent = reference.Finished.Where(w => w.Start < joinPoint + 200).ToList();
            var initial = sent.Skip(Math.Max(0, sent.Count - 10)).ToList();
            var later = reference.Finished.Skip(sent.Count).ToList();

            var client = new Client();
            client.Add(Remote(later[0].Start, later[0].ToString()));
            client.AddAll(initial.Select(w => Remote(w.Start, w.ToString())));
            client.AddAll(joiner.Finished.Select(w => Local(w.Start, w.ToString())));
            client.AddAll(later.Skip(1).Select(w => Remote(w.Start, w.ToString())));

            foreach (var (old, @new) in client.Compared)
                Assert.That(old.Content, Is.EqualTo(@new.Content), where);

            var known = initial.Concat(later).Select(w => w.Start).ToHashSet();
            var expected = joiner.Finished.Select(w => w.Start).Where(known.Contains).ToList();
            Assert.That(expected, Is.Not.Empty, where);
            Assert.That(client.ComparedStarts, Is.EquivalentTo(expected), where);
        }
    }
}

using Multiplayer.Common;

namespace Tests;

// v0.1.3 item 5: the tail of a join point upload that lists the world's factions and its id counter.
[TestFixture]
public class FactionListTest
{
    private static byte[] Tail(int next, params (int Id, bool IsPlayer)[] factions)
    {
        var w = new ByteWriter();
        FactionList.Write(w, next, factions);
        return w.ToArray();
    }

    [Test]
    public void AWellFormedTail_ReadsBack()
    {
        var list = FactionList.TryRead(new ByteReader(Tail(40, (3, true), (7, false))), out var reason);

        Assert.That(reason, Is.Null);
        Assert.That(list, Is.Not.Null);
        Assert.That(list!.NextId, Is.EqualTo(40));
        Assert.That(list.IsPlayerById, Is.EquivalentTo(new Dictionary<int, bool> { [3] = true, [7] = false }));
    }

    [Test]
    public void NoBytes_GiveNullWithNoReason()
    {
        Assert.That(FactionList.TryRead(new ByteReader([]), out var reason), Is.Null);
        Assert.That(reason, Is.Null);
    }

    [Test]
    public void AnotherVersion_GivesNullWithAReason()
    {
        var bytes = Tail(40, (3, true));
        bytes[0] = 2;
        Assert.That(FactionList.TryRead(new ByteReader(bytes), out var reason), Is.Null);
        Assert.That(reason, Does.Contain("version 2"));
    }

    [Test]
    public void ACountAboveTheCap_GivesNull()
    {
        var w = new ByteWriter();
        w.WriteByte(FactionList.Version);
        w.WriteInt32(10);
        w.WriteInt32(5000);
        Assert.That(FactionList.TryRead(new ByteReader(w.ToArray()), out var reason), Is.Null);
        Assert.That(reason, Does.Contain("5000"));
    }

    [Test]
    public void ACountLargerThanTheBytes_GivesNull()
    {
        var w = new ByteWriter();
        w.WriteByte(FactionList.Version);
        w.WriteInt32(10);
        w.WriteInt32(3);
        w.WriteInt32(1);
        w.WriteByte(1);
        Assert.That(FactionList.TryRead(new ByteReader(w.ToArray()), out var reason), Is.Null);
        Assert.That(reason, Is.Not.Null);
    }

    [Test]
    public void ATruncatedHeader_GivesNull()
    {
        Assert.That(FactionList.TryRead(new ByteReader([FactionList.Version, 1, 0]), out var reason), Is.Null);
        Assert.That(reason, Is.Not.Null);
    }

    [Test]
    public void ADuplicateId_KeepsTheFirst()
    {
        var w = new ByteWriter();
        w.WriteByte(FactionList.Version);
        w.WriteInt32(10);
        w.WriteInt32(2);
        w.WriteInt32(4);
        w.WriteByte(1);
        w.WriteInt32(4);
        w.WriteByte(0);

        var list = FactionList.TryRead(new ByteReader(w.ToArray()), out _);

        Assert.That(list!.IsPlayerById[4], Is.True);
    }

    [Test]
    public void WriteThenRead_RoundTrips()
    {
        var factions = Enumerable.Range(0, 50).Select(i => (i * 3, i % 4 == 0)).ToList();
        var list = FactionList.TryRead(new ByteReader(Tail(999, factions.ToArray())), out _)!;

        Assert.That(list.NextId, Is.EqualTo(999));
        Assert.That(list.IsPlayerById.Count, Is.EqualTo(50));
        Assert.That(list.IsPlayerById.All(kv => kv.Value == (kv.Key / 3 % 4 == 0)));
    }

    [Test]
    public void TheWriterKeepsAtMost4096_PlayerFactionsFirst()
    {
        // 5000 NPC factions listed before 10 player factions: every player faction must survive the cut.
        var factions = Enumerable.Range(0, 5000).Select(i => (i, false))
            .Concat(Enumerable.Range(10000, 10).Select(i => (i, true))).ToArray();

        var list = FactionList.TryRead(new ByteReader(Tail(20000, factions)), out var reason)!;

        Assert.That(reason, Is.Null);
        Assert.That(list.IsPlayerById.Count, Is.EqualTo(FactionList.MaxFactions));
        Assert.That(Enumerable.Range(10000, 10).All(id => list.IsPlayerById.TryGetValue(id, out var p) && p));
        Assert.That(list.IsPlayerById.ContainsKey(0), Is.True);
        Assert.That(list.IsPlayerById.ContainsKey(4999), Is.False);
    }

    [TestCase(-1, new[] { 3 }, true)]
    [TestCase(3, new[] { 3 }, true)]
    [TestCase(2, new[] { 3, 9 }, true)]
    [TestCase(4, new[] { 3 }, false)]
    [TestCase(100003, new[] { 3 }, false)]
    [TestCase(100004, new[] { 3 }, true)]
    [TestCase(0, new int[0], false)]
    [TestCase(100000, new int[0], false)]
    [TestCase(100001, new int[0], true)]
    [TestCase(int.MaxValue, new[] { int.MaxValue - 1 }, false)]
    [TestCase(int.MaxValue, new[] { int.MaxValue }, true)]
    [TestCase(int.MaxValue, new[] { 5 }, true)]
    [TestCase(10, new[] { int.MinValue }, false)]
    public void CounterReason_FollowsTheThreeRules(int next, int[] ids, bool unusable) =>
        Assert.That(FactionList.CounterReason(next, ids) != null, Is.EqualTo(unusable));

    // A DOCUMENTED LIMIT, not covered behaviour: the counter is checked only against the ids the issuer itself lists, so
    // a lying issuer that lists one huge fake id with a matching counter gets its list accepted, and honest new colonies
    // read Stale until the next honest join point or a restart. The join point's issuer is trusted for the list as it is
    // for the world (docs/hosting-unraid.md). Do not read this test as proof that a liar is stopped.
    [Test]
    public void CounterReason_AcceptsALyingIssuersHugeFakeIdWithAMatchingCounter_KnownLimit() =>
        Assert.That(FactionList.CounterReason(int.MaxValue, new[] { int.MaxValue - 1 }), Is.Null);
}

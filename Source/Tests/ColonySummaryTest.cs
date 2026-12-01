using Multiplayer.Common;
using Multiplayer.Common.Social;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Notes;
using Multiplayer.Server.Social;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class ColonySummaryTest
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Since = Now.AddDays(-2);

    private static JournalEntry E(string kind, DateTime at, string name = "", string text = "") => new(at, kind, name, text);

    private static MailAccount Account(string key, DateTime seen) => new() { Key = key, Name = key, FirstSeenUtc = Since.AddDays(-9), LastSeenUtc = seen };

    private static ColonyInput Colony(int id, string label, params string[] members) =>
        new(id, label, members.Select(m => (m, char.ToUpperInvariant(m[0]) + m.Substring(1))).ToList());

    private static SummaryResult Build(IReadOnlyList<ColonyInput> colonies, IReadOnlyList<JournalEntry>? entries = null,
        IReadOnlyList<MailAccount>? accounts = null, IReadOnlyList<BoardLine>? board = null, string[]? online = null,
        DateTime? since = null, Func<string, string>? nameKey = null) =>
        ColonySummaries.Build(accounts ?? [], entries ?? [], colonies, board ?? [], new HashSet<string>(online ?? []),
            since ?? Since, Now, nameKey);

    // ---- one card ----

    [Test]
    public void AnOnlineColony_IsOnline_WithNoLastSeen()
    {
        var result = Build([Colony(1, "ben's colony", "ben")], accounts: [Account("ben", Now.AddHours(-1))], online: ["ben"]);
        var card = result.Colonies.Single();
        Assert.That((card.FactionId, card.Label, card.OnlineNow, card.LastSeenUtc), Is.EqualTo((1, "ben's colony", true, (DateTime?)null)));
    }

    [Test]
    public void AnAwayColony_HasTheNewestLastSeenOfItsMembers()
    {
        var accounts = new[] { Account("ben", Now.AddHours(-30)), Account("cid", Now.AddHours(-5)), Account("dee", Now.AddHours(-1)) };
        var result = Build([Colony(1, "ben and cid's colony", "ben", "cid")], accounts: accounts);
        var card = result.Colonies.Single();
        Assert.That(card.OnlineNow, Is.False);
        Assert.That(card.LastSeenUtc, Is.EqualTo(Now.AddHours(-5)), "dee is not a member");
    }

    [Test]
    public void AColonyWithNoMembers_IsAnEmptyCard()
    {
        var result = Build([new ColonyInput(7, "colony 7 (no members)", [])]);
        var card = result.Colonies.Single();
        Assert.That((card.Members, card.OnlineNow, card.LastSeenUtc, card.JoinsSince, card.DistressSince, card.BoardLines),
            Is.EqualTo((new string[0], false, (DateTime?)null, 0, 0, 0)));
    }

    [Test]
    public void Joins_AreCountedOnlyAfterSince_ForMembers_CaseInsensitively_NotFormerMembers()
    {
        var entries = new[]
        {
            E("joined", Since.AddHours(-1), "Ben"),      // before
            E("joined", Since.AddHours(1), "BEN"),
            E("joined", Since.AddHours(2), "ben"),
            E("joined", Since.AddHours(3), "cid"),
            E("joined", Since.AddHours(4), "former"),     // left the colony
        };

        var result = Build([Colony(1, "ben and cid's colony", "ben", "cid")], entries);

        Assert.That(result.Colonies.Single().JoinsSince, Is.EqualTo(3));
    }

    [Test]
    public void Distress_IsCountedForTheLabel_AfterSince_WithTheLastKind()
    {
        var label = "ben's colony";
        var entries = new[]
        {
            E("distress", Since.AddHours(-1), label, "raid"),
            E("distress", Since.AddHours(1), label, "siege"),
            E("distress", Since.AddHours(3), label.ToUpperInvariant(), "mechs"),
            E("distress", Since.AddHours(2), "cid's colony", "raid"),
        };

        var result = Build([Colony(1, label, "ben"), Colony(2, "cid's colony", "cid")], entries);

        Assert.That((result.Colonies[0].DistressSince, result.Colonies[0].LastDistressKind), Is.EqualTo((2, "mechs")));
        Assert.That((result.Colonies[1].DistressSince, result.Colonies[1].LastDistressKind), Is.EqualTo((1, "raid")));
    }

    [Test]
    public void ALabelOverFortyCharacters_IsMatchedByItsCutForm()
    {
        var label = "a very long colony label that is over forty characters";
        var entries = new[] { E("distress", Since.AddHours(1), label.Substring(0, 40), "raid") };
        Assert.That(Build([Colony(1, label, "ben")], entries).Colonies.Single().DistressSince, Is.EqualTo(1));
    }

    [Test]
    public void BoardLines_AreTheOpenOnesOfTheMembers()
    {
        var board = new[]
        {
            new BoardLine { Id = 1, Key = "ben", CreatedUtc = Now.AddDays(-1) },
            new BoardLine { Id = 2, Key = "ben", CreatedUtc = Now.AddDays(-1), FilledUtc = Now.AddHours(-1) },
            new BoardLine { Id = 3, Key = "ben", CreatedUtc = Now.AddDays(-30) },
            new BoardLine { Id = 4, Key = "cid", CreatedUtc = Now.AddDays(-1) },
            new BoardLine { Id = 5, Key = "eve", CreatedUtc = Now.AddDays(-1) },
        };
        var result = Build([Colony(1, "ben and cid's colony", "ben", "cid")], board: board);
        Assert.That(result.Colonies.Single().BoardLines, Is.EqualTo(2), "an open line of each member; not filled, not expired, not eve's");
    }

    // ---- since ----

    [Test]
    public void AFirstVisit_GivesAnEmptySummary()
    {
        var result = ColonySummaries.Build([], [E("rollback", Now.AddHours(-1))], [Colony(1, "x", "ben")], [], new HashSet<string>(), null, Now);
        Assert.That(result.Colonies, Is.Empty);
        Assert.That(result.World, Is.EqualTo(WorldSummary.None));
    }

    [Test]
    public void ASinceOlderThanThirtyDays_IsClampedToThirty()
    {
        Assert.That(ColonySummaries.ClampSince(Now.AddDays(-90), Now), Is.EqualTo(Now.AddDays(-30)));
        Assert.That(ColonySummaries.ClampSince(Now.AddDays(-3), Now), Is.EqualTo(Now.AddDays(-3)));

        var entries = new[] { E("joined", Now.AddDays(-40), "ben"), E("joined", Now.AddDays(-20), "ben") };
        var result = Build([Colony(1, "x", "ben")], entries, since: Now.AddDays(-90));
        Assert.That(result.Colonies.Single().JoinsSince, Is.EqualTo(1), "the join 40 days ago is before the clamp");
    }

    // ---- the world part ----

    [Test]
    public void TheWorldRow_HoldsWhatTheDigestReports_ForTheSameEntries()
    {
        var entries = new List<JournalEntry>
        {
            E("started", Since.AddDays(-5), text: "build-a"),
            E("joined", Since.AddHours(1), "ben"),
            E("rollback", Since.AddHours(2), text: "3 game days 4 hours"),
            E("rollback", Since.AddHours(3)),
            E("mods", Since.AddHours(4)),
            E("started", Since.AddHours(5), text: "build-b"),
        };

        var world = ColonySummaries.World(entries, Since);
        var lines = JournalDigest.Lines(entries, Since, Now, "someone").Select(l => l.Text).ToList();

        Assert.That((world.NewBuild, world.RolledBack.Count, world.ModsChanged), Is.EqualTo(("build-b", 2, true)));
        Assert.That(lines.Last(), Is.EqualTo("[Back] Since then: the server moved to build build-b; the world was rolled back twice; the mod list changed."),
            "an entry with no text keeps the old words for the whole line");
    }

    [Test]
    public void TheWorldRow_UsesTheWordingOfOwnerSafety_ForARolledBackEntryWithText()
    {
        var entries = new List<JournalEntry> { E("rollback", Since.AddHours(2), text: "3 game days 4 hours") };
        var line = JournalDigest.Lines(entries, Since, Now, "someone").Last().Text;
        Assert.That(line, Is.EqualTo("[Back] Since then: the world was rolled back once (3 game days 4 hours of play went back)."));
        Assert.That(ColonySummaries.World(entries, Since).RolledBack.Single().Text, Is.EqualTo("3 game days 4 hours"));
    }

    [Test]
    public void TheWorldRow_IsTheSameForEveryCard()
    {
        var entries = new[] { E("mods", Since.AddHours(1)) };
        var result = Build([Colony(1, "a", "ben"), Colony(2, "b", "cid")], entries);
        Assert.That(result.World.ModsChanged, Is.True);
        Assert.That(result.Colonies, Has.Count.EqualTo(2));
    }

    // ---- cost ----

    [Test]
    public void SixtyFourColonies_OfSixteenMembers_And200Entries_ReadInOnePass()
    {
        var colonies = Enumerable.Range(0, 64).Select(c =>
            new ColonyInput(c, "colony" + c, Enumerable.Range(0, 16).Select(m => ("k" + c + "_" + m, "m" + c + "_" + m)).ToList())).ToList();
        var entries = Enumerable.Range(0, 200).Select(i => E(i % 2 == 0 ? "joined" : "distress", Since.AddMinutes(i + 1), "m" + (i % 64) + "_0")).ToList();
        var calls = 0;

        var result = Build(colonies, entries, nameKey: n => { calls++; return n.ToLowerInvariant(); });

        Assert.That(result.Colonies, Has.Count.EqualTo(64));
        Assert.That(calls, Is.LessThanOrEqualTo(200 + 64 * 16 + 64), "entries + members + labels, not entries times members");
    }

    [Test]
    public void MoreThan64Colonies_Or16Members_AreCut()
    {
        var colonies = Enumerable.Range(0, 70).Select(c =>
            new ColonyInput(c, "c" + c, Enumerable.Range(0, 20).Select(m => ("k" + m, "m" + m)).ToList())).ToList();
        var result = Build(colonies);
        Assert.That(result.Colonies, Has.Count.EqualTo(64));
        Assert.That(result.Colonies[0].Members, Has.Count.EqualTo(16));
    }

    // ---- the service and the page ----

    [Test]
    public void TheViewersSince_IsThePreviousVisit_ClearedWhenThePlayerLeaves()
    {
        using var rig = new NotesRig();
        rig.Start();
        var notes = Multiplayer.Server.Modules.NotesModule.For(rig.Server)!;

        var first = rig.Join("ben");
        rig.Second();
        Assert.That(notes.AwaySince(first), Is.Null, "a first visit has none");

        rig.Leave(first);
        rig.Second();
        rig.Now = rig.Now.AddDays(3);
        var second = rig.Join("ben");
        rig.Second();

        Assert.That(notes.AwaySince(second), Is.Not.Null);
        Assert.That(notes.AwaySince(second)!.Value, Is.LessThan(rig.Now.AddDays(-2)));
        rig.Leave(second);
        rig.Second();
        Assert.That(notes.AwaySince(second), Is.Null);
    }

    [Test]
    public void ASinceOlderThan30Days_IsClampedForTheViewer()
    {
        using var rig = new NotesRig();
        rig.Start();
        var notes = Multiplayer.Server.Modules.NotesModule.For(rig.Server)!;
        var first = rig.Join("ben");
        rig.Second();
        rig.Leave(first);
        rig.Second();
        rig.Now = rig.Now.AddDays(90);
        var second = rig.Join("ben");
        rig.Second();
        Assert.That(notes.AwaySince(second)!.Value, Is.GreaterThanOrEqualTo(rig.Now.AddDays(-31)));
    }

    [Test]
    public void ThePage_IsRegistered_HasTheWorldRowFirst_AndTheColonyRowsOfTheDesign()
    {
        using var rig = new NotesRig();
        rig.Start();
        PageModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        var saved = Path.Combine(rig.Dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        rig.Server.factionMemory = new FactionMemory(rig.Server, saved, FactionMemoryMode.Owned);
        rig.Server.factionMemory.AddMember("ben", "ben", 11, "test");
        rig.Server.factionMemory.AddMember("cid", "cid", 12, "test");
        Assert.That(PageModule.For(rig.Server)!.Has(PageKind.Summary), Is.True);

        var first = rig.Join("dee");
        rig.Second();
        var ben = rig.Join("ben");
        rig.Second();
        rig.Leave(ben);
        rig.Second();
        rig.Now = rig.Now.AddHours(5);
        rig.Server.events.Raise("mods.pinned", "x");
        rig.Say(first, "note hi");
        var viewer = rig.Join("cid");
        rig.Second();
        rig.Leave(viewer);
        rig.Second();
        rig.Now = rig.Now.AddHours(1);
        var again = rig.Join("cid");
        rig.Second();

        var rows = SocialModule.For(rig.Server)!.SummaryRows(again);

        Assert.That(rows[0].f0, Is.EqualTo("world"));
        Assert.That(rows.Skip(1).Select(r => r.f0), Is.EqualTo(new[] { "11", "12" }));
        var benRow = rows.Single(r => r.f0 == "11");
        Assert.That(benRow.f1, Is.EqualTo("ben's colony").Or.StartsWith("Colony"));
        Assert.That(benRow.f2, Is.EqualTo("0"));
        Assert.That(long.Parse(benRow.f3), Is.GreaterThan(0));
        Assert.That(benRow.f5, Does.Contain("|"));
        Assert.That(rows.Single(r => r.f0 == "12").f2, Is.EqualTo("1"), "the viewer is online");
        Assert.That(rows.Single(r => r.f0 == "12").f3, Is.EqualTo("-1"));
    }

    [Test]
    public void AFirstVisitor_GetsNoRows()
    {
        using var rig = new NotesRig();
        rig.Start();
        PageModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        var ben = rig.Join("ben");
        rig.Second();
        Assert.That(SocialModule.For(rig.Server)!.SummaryRows(ben), Is.Empty);
    }

    [Test]
    public void ThePage_KeepsTheWorldRowAnd63Colonies_WithTheMaximumOf64Colonies()
    {
        using var rig = new NotesRig();
        rig.Start();
        PageModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
        var saved = Path.Combine(rig.Dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        var memory = new FactionMemory(rig.Server, saved, FactionMemoryMode.Owned);
        rig.Server.factionMemory = memory;
        for (var i = 0; i < FactionMemory.MaxColonies; i++) Assert.That(memory.AddMember("mem" + i, "mem" + i, 100 + i, "test"), Is.True);
        Assert.That(memory.AddMember("extra", "extra", 999, "test"), Is.False, "the memory itself holds 64 colonies");

        var first = rig.Join("ben");
        rig.Second();
        rig.Leave(first);
        rig.Second();
        var viewer = rig.Join("ben");
        rig.Second();

        var rows = SocialModule.For(rig.Server)!.SummaryRows(viewer);

        Assert.That(rows, Has.Count.EqualTo(64));
        Assert.That(rows[0].f0, Is.EqualTo("world"));
        Assert.That(rows.Count(r => r.f0 == "world"), Is.EqualTo(1));
        Assert.That(rows.Skip(1).Select(r => r.f0), Is.EqualTo(Enumerable.Range(100, 63).Select(i => i.ToString())));
    }
}

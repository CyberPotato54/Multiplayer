using System.IO.Compression;
using System.Text;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class ModDiffTest
{
    private static DiffMod M(string id, string name, params string[] files) => new(id, name, files);

    private static ModDiffInput Input(IReadOnlyList<DiffMod> pinned, IReadOnlyList<DiffMod> planned,
        IReadOnlyDictionary<string, ModHit>? hits = null) =>
        new(pinned, planned, 312, "3f9a1c2e", 11, 14, hits ?? new Dictionary<string, ModHit>());

    [Test]
    public void Compare_FindsAdded_Removed_AndOrderOnly()
    {
        var a = M("a.mod", "A"); var b = M("b.mod", "B"); var c = M("c.mod", "C");

        var (added, removed, order) = ModDiff.Compare([a, b], [a, b, c]);
        Assert.That(added.Select(m => m.PackageId), Is.EqualTo(new[] { "c.mod" }));
        Assert.That(removed, Is.Empty);
        Assert.That(order, Is.False);

        (added, removed, order) = ModDiff.Compare([a, b, c], [b, a]);
        Assert.That(removed.Select(m => m.PackageId), Is.EqualTo(new[] { "c.mod" }));
        Assert.That(order, Is.True);

        (added, removed, order) = ModDiff.Compare([a, b], [b, a]);
        Assert.That((added.Count, removed.Count, order), Is.EqualTo((0, 0, true)));
    }

    [Test]
    public void Compare_IgnoresCase_AndTheSteamSuffix()
    {
        var (added, removed, order) = ModDiff.Compare([M("Author.Mod_steam", "A")], [M("author.mod", "A")]);
        Assert.That((added.Count, removed.Count, order), Is.EqualTo((0, 0, false)));
    }

    [Test]
    public void Assemblies_AreTheDllNamesWithoutTheExtension()
    {
        Assert.That(ModDiff.AssembliesOf(["Assemblies/Old.Mod.dll", "Defs/x.xml", "Assemblies\\Other.DLL", "About/About.xml"]),
            Is.EqualTo(new[] { "Old.Mod", "Other" }));
        Assert.That(ModDiff.AssembliesOf(["Defs/x.xml"]), Is.Empty);
    }

    [Test]
    public void Verdict_FollowsTheRules()
    {
        var old = M("old.mod", "Old Mod", "Assemblies/Old.Mod.dll");
        var plain = M("plain.mod", "Plain");
        var hit = new Dictionary<string, ModHit> { ["Old.Mod"] = new("Old.Mod", 41, ["map 12"]) };
        var miss = new Dictionary<string, ModHit> { ["Old.Mod"] = new("Old.Mod", 0, []) };

        Assert.That(ModDiff.Verdict([], [old], false, hit), Is.EqualTo(ModVerdict.DoNotShip));
        Assert.That(ModDiff.Verdict([], [old], false, miss), Is.EqualTo(ModVerdict.CheckFirst));
        Assert.That(ModDiff.Verdict([], [plain], false, null), Is.EqualTo(ModVerdict.CheckFirst));
        Assert.That(ModDiff.Verdict([plain], [], false, null), Is.EqualTo(ModVerdict.CheckFirst));
        Assert.That(ModDiff.Verdict([], [], true, null), Is.EqualTo(ModVerdict.CheckFirst));
        Assert.That(ModDiff.Verdict([], [], false, null), Is.EqualTo(ModVerdict.NothingFound));
    }

    [Test]
    public void Lines_HaveTheDocumentedShape_AndNeverSayShip()
    {
        var old = M("old.mod", "Old Mod", "Assemblies/Old.Mod.dll");
        var other = M("other.mod", "Other Mod");
        var kept = M("kept.mod", "Kept");
        var added = M("new.mod", "New Mod");
        var hits = new Dictionary<string, ModHit> { ["Old.Mod"] = new("Old.Mod", 41, ["map 12 (alice's colony)", "map 15"]) };

        var lines = ModDiff.Lines(Input([kept, old, other], [added, kept], hits));

        Assert.That(lines[0], Is.EqualTo("Mods diff: pinned list (3 mods) against the planned list (2 mods)."));
        Assert.That(lines[1], Is.EqualTo("Added (1): New Mod (new.mod)"));
        Assert.That(lines[2], Is.EqualTo("Removed (2): Old Mod (old.mod), Other Mod (other.mod)"));
        Assert.That(lines[3], Is.EqualTo("Order changed: no."));
        Assert.That(lines, Does.Contain("Removed mods and the stored world:"));
        Assert.That(lines, Does.Contain("  Old Mod: its assembly names the namespace \"Old.Mod\". The newest stored world uses it in at least 41 places, in map 12 (alice's colony), map 15."));
        Assert.That(lines, Does.Contain("  Other Mod: has no assembly, so the world cannot be checked for it."));
        Assert.That(lines.Any(l => l.StartsWith("Def types of the pinned reference: 312, hash 3f9a1c2e.") && l.Contains("never def names")), Is.True);
        Assert.That(lines, Does.Contain("Stored generations written under the pinned reference: 11 of 14."));
        Assert.That(lines, Does.Contain("Verdict: DO NOT SHIP"));
        Assert.That(lines.Last(), Is.EqualTo("This checks package ids and class names in the stored world. It cannot see def names. Test the new list on a copy first (rwmp trial)."));
        Assert.That(string.Join("\n", lines).ToLowerInvariant(), Does.Not.Contain("safe to ship"));
    }

    [Test]
    public void Lines_IdenticalLists_SayNothingFound_AndAScanProblemIsNamed()
    {
        var a = M("a.mod", "A");
        Assert.That(ModDiff.Lines(Input([a], [a])), Does.Contain("Verdict: NOTHING FOUND"));

        var old = M("old.mod", "Old", "Assemblies/Old.Mod.dll");
        var lines = ModDiff.Lines(new ModDiffInput([old], [], 1, "h", 1, 1, null, "took too long"));
        Assert.That(lines, Does.Contain("  Old: the stored world could not be scanned (took too long)."));
    }

    [Test]
    public void Lines_CutAtForty()
    {
        var many = Enumerable.Range(0, 50).Select(i => M($"m{i}.mod", "M" + i, $"Assemblies/M{i}.dll")).ToArray();
        var lines = ModDiff.Lines(Input(many, [], new Dictionary<string, ModHit>()));

        Assert.That(lines.Count, Is.EqualTo(ModDiff.MaxLines));
        Assert.That(lines.Last(), Does.StartWith("... and ").And.EndWith(" more"));
    }

    private static byte[] Gz(string xml)
    {
        using var raw = new MemoryStream();
        using (var gz = new GZipStream(raw, CompressionLevel.Optimal, true))
        {
            var bytes = new UTF8Encoding(false).GetBytes(xml);
            gz.Write(bytes, 0, bytes.Length);
        }
        return raw.ToArray();
    }

    [Test]
    public void Scan_CountsClassesOfTheHint_AndNamesWhereTheyAre()
    {
        var arrays = new List<(string, byte[])>
        {
            ("map 12", Gz("<li><things><thing Class=\"Old.Mod.Foo\"/><thing Class=\"Old.Modern.X\"/></things></li>")),
            ("map 15", Gz("<li><x Class=\"Old.Mod.Bar\"/><y Class=\"Old.Mod.Baz\"/></li>")),
            ("", Gz("<game/>")),
        };

        var (hits, problem) = ModDiff.Scan(arrays, ["Old.Mod", "Absent"]);

        Assert.That(problem, Is.Null);
        Assert.That(hits!["Old.Mod"].Count, Is.EqualTo(3));
        Assert.That(hits["Old.Mod"].Where, Is.EqualTo(new[] { "map 12", "map 15" }));
        Assert.That(hits["Absent"].Count, Is.EqualTo(0));
    }

    [Test]
    public void Scan_AnUnreadableArray_GivesAProblemAndNoHits()
    {
        var (hits, problem) = ModDiff.Scan([("map 1", new byte[] { 1, 2, 3 })], ["Old.Mod"]);
        Assert.That(hits, Is.Null);
        Assert.That(problem, Is.Not.Null);
    }
}

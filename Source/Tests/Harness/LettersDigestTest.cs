using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>The level 1 digest field f&lt;id&gt;.letters (world news design 8.2): per faction, a SetHash of
/// ArchiveCheck.LetterItem over the letters of that faction's archive. The game types cannot be built here, so the
/// combining rule is pure and the call sites are pinned, as DigestFactionMapsTest does.</summary>
[TestFixture]
public class LettersDigestTest
{
    // A letter is (letter id, letter def short hash).
    private static SetHash Letters(params (int id, int def)[] letters)
    {
        var set = new SetHash();
        foreach (var letter in letters)
            set.Add(ArchiveCheck.LetterItem(letter.id, letter.def));
        return set;
    }

    [Test]
    public void ALetterMovedToAnotherFaction_ChangesBothSets()
    {
        var before16 = Letters((5, 100));
        var before17 = Letters((6, 100), (7, 200));
        var after16 = Letters((5, 100), (7, 200));
        var after17 = Letters((6, 100));

        after16.ToString().Should().NotBe(before16.ToString());
        after17.ToString().Should().NotBe(before17.ToString());
    }

    [Test]
    public void TheWalkOrderOfLetters_DoesNotChangeASet()
    {
        Letters((5, 100), (6, 100), (7, 200)).ToString().Should()
            .Be(Letters((7, 200), (5, 100), (6, 100)).ToString());
    }

    [Test]
    public void TheLetterId_IsPartOfTheItem()
    {
        ArchiveCheck.LetterItem(5, 100).Should().NotBe(ArchiveCheck.LetterItem(6, 100));
        ArchiveCheck.LetterItem(5, 100).Should().NotBe(ArchiveCheck.LetterItem(5, 101));
    }

    [Test]
    public void Level1_EndsWithTheLettersField()
    {
        var digest = File.ReadAllText(Path.Combine(Root(), "Source", "HarnessDriver", "Digest.cs"));
        var body = System.Text.RegularExpressions.Regex
            .Match(digest, @"Level1 = new List<Action<DigestFields>>\s*\{([^}]*)\}").Groups[1].Value;
        var entries = body.Split(',').Select(e => e.Trim()).Where(e => e.Length > 0).ToList();

        entries.Should().NotBeEmpty();
        entries.Last().Should().Be("WorldNewsDigest.LetterSets");
    }

    [Test]
    public void LetterSets_HashesTheLettersOfEveryFactionsArchive()
    {
        var source = File.ReadAllText(Path.Combine(Root(), "Source", "HarnessDriver", "WorldNewsVerbs.cs"));
        var at = source.IndexOf("public static void LetterSets(DigestFields fields)", StringComparison.Ordinal);
        at.Should().BeGreaterThan(0);
        var body = source.Substring(at, Math.Min(900, source.Length - at));

        body.Should().Contain("Mp.FactionArchives()").And.Contain("is Letter").And
            .Contain("ArchiveCheck.LetterItem(").And.Contain("\".letters\"");
        body.Should().NotContain("Find.Archive").And.NotContain("Find.History");
    }

    [Test]
    public void TheMpAccessors_ReadTheWorldCompsFactionDataWithPlainLoops()
    {
        var mp = File.ReadAllText(Path.Combine(Root(), "Source", "HarnessDriver", "Mp.cs"));

        foreach (var name in new[] { "> FactionArchives()", " FactionArchive(int factionId)" })
        {
            var at = mp.IndexOf(name, StringComparison.Ordinal);
            at.Should().BeGreaterThan(0, name);
            var body = mp.Substring(at, Math.Min(700, mp.Length - at));
            body.Should().Contain("factionData").And.Contain("history");
        }
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "HarnessDriver", "Digest.cs")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("the repository root is not above the tests");
    }
}

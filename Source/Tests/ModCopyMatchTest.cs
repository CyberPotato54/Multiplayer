using Multiplayer.Common;

namespace Tests;

// Item 3: the per-mod reason in the Mod list tab, a pure function over the server's files and every installed copy.
[TestFixture]
public class ModCopyMatchTest
{
    private static Dictionary<string, int> Files(params (string, int)[] files) => files.ToDictionary(f => f.Item1, f => f.Item2);

    private static readonly Dictionary<string, int> Server = Files(("Assemblies/A.dll", 11), ("Defs/D.xml", 22));

    private static ModCopy Steam(params (string, int)[] files) => new(CopyKind.Steam, "2009463077", Files(files));
    private static ModCopy Local(params (string, int)[] files) => new(CopyKind.Local, "2009463077", Files(files));

    [Test]
    public void ALocalCopyThatMatches_IsTheFrozenCopy()
    {
        var reason = ModCopyMatch.Reason(Server, [Local(("Assemblies/A.dll", 11), ("Defs/D.xml", 22))]);
        Assert.That(reason, Is.EqualTo(ModMatchReason.MatchesLocal));
    }

    [Test]
    public void ASteamCopyThatMatchesAndNoLocalCopy_IsNotFrozenYet()
    {
        var reason = ModCopyMatch.Reason(Server, [Steam(("Assemblies/A.dll", 11), ("Defs/D.xml", 22))]);
        Assert.That(reason, Is.EqualTo(ModMatchReason.MatchesSteam));
    }

    [Test]
    public void BothCopies_LocalWinsWhenItMatches_AndSteamWhenOnlyItMatches()
    {
        var good = new[] { ("Assemblies/A.dll", 11), ("Defs/D.xml", 22) };
        var bad = new[] { ("Assemblies/A.dll", 12), ("Defs/D.xml", 22) };
        Assert.That(ModCopyMatch.Reason(Server, [Steam(good), Local(good)]), Is.EqualTo(ModMatchReason.MatchesLocal));
        Assert.That(ModCopyMatch.Reason(Server, [Steam(good), Local(bad)]), Is.EqualTo(ModMatchReason.MatchesSteam));
        Assert.That(ModCopyMatch.Reason(Server, [Steam(bad), Local(good)]), Is.EqualTo(ModMatchReason.MatchesLocal));
    }

    [Test]
    public void CopiesThatAllDiffer_AreNewerOrOlderThanTheList()
    {
        var bad = new[] { ("Assemblies/A.dll", 12), ("Defs/D.xml", 22) };
        Assert.That(ModCopyMatch.Reason(Server, [Steam(bad)]), Is.EqualTo(ModMatchReason.Differs));
        Assert.That(ModCopyMatch.Reason(Server, [Steam(bad), Local(bad)]), Is.EqualTo(ModMatchReason.Differs));
    }

    [Test]
    public void AFileAddedOrRemoved_IsADifference()
    {
        Assert.That(ModCopyMatch.Matches(Server, Steam(("Assemblies/A.dll", 11))), Is.False);
        Assert.That(ModCopyMatch.Matches(Server,
            Steam(("Assemblies/A.dll", 11), ("Defs/D.xml", 22), ("Defs/E.xml", 5))), Is.False);
    }

    [Test]
    public void NoCopyAtAll_IsMissing() =>
        Assert.That(ModCopyMatch.Reason(Server, []), Is.EqualTo(ModMatchReason.Missing));

    [Test]
    public void AModWithNoComparedFiles_MatchesAnyCopyWithNoComparedFiles()
    {
        Assert.That(ModCopyMatch.Reason(Files(), [Steam()]), Is.EqualTo(ModMatchReason.MatchesSteam));
        Assert.That(ModCopyMatch.Reason(Files(), [Steam(("Defs/D.xml", 1))]), Is.EqualTo(ModMatchReason.Differs));
    }

    [Test]
    public void TheTexts_NameEachState()
    {
        Assert.That(ModCopyMatch.Text(ModMatchReason.MatchesLocal), Is.EqualTo("Matches (frozen copy)"));
        Assert.That(ModCopyMatch.Text(ModMatchReason.MatchesSteam), Is.EqualTo("Matches (Steam copy, not frozen yet)"));
        Assert.That(ModCopyMatch.Text(ModMatchReason.Differs),
            Is.EqualTo("Steam has a newer or older version than the server's list"));
        Assert.That(ModCopyMatch.Text(ModMatchReason.Missing),
            Is.EqualTo("Missing: press Get the server's mods or Subscribe to missing on the Mod list tab"));
    }

    [Test]
    public void TheTexts_FitTheCase()
    {
        Assert.That(ModCopyMatch.Text(ModMatchReason.Differs, [Local(("Assemblies/A.dll", 1))]),
            Is.EqualTo("Your copy in the Mods folder has another version than the server's list"));
        Assert.That(ModCopyMatch.Text(ModMatchReason.Differs,
                [Local(("Assemblies/A.dll", 1)), Steam(("Assemblies/A.dll", 2))]),
            Is.EqualTo("Steam has a newer or older version than the server's list"));
        Assert.That(ModCopyMatch.Text(ModMatchReason.Missing, null, false),
            Is.EqualTo("Missing: this mod is not on the Workshop; ask the owner for it"));
    }
}

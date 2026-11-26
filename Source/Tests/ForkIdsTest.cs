using System.Text.RegularExpressions;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ForkIdsTest
{
    [Test]
    public void TheIds_AreTheForksAndUpstreams()
    {
        Assert.That(ForkIds.PackageId, Is.EqualTo("LordRevan.Multiplayer"));
        Assert.That(ForkIds.PackageIdLower, Is.EqualTo(ForkIds.PackageId.ToLowerInvariant()));
        Assert.That(ForkIds.UpstreamPackageId, Is.EqualTo("rwmt.Multiplayer"));
        Assert.That(ForkIds.UpstreamPackageIdLower, Is.EqualTo(ForkIds.UpstreamPackageId.ToLowerInvariant()));
        Assert.That(ForkIds.WorkshopTitle, Is.EqualTo("Multiplayer (LordRevan)"));
        Assert.That(ForkIds.IsFork("LORDREVAN.multiplayer"), Is.True);
        Assert.That(ForkIds.IsFork("rwmt.multiplayer"), Is.False);
        Assert.That(ForkIds.IsUpstream("RWMT.Multiplayer"), Is.True);
        Assert.That(ForkIds.IsUpstream("rwmt.multiplayercompatibility"), Is.False);
    }

    [TestCase("rwmt.Multiplayer", true)]
    [TestCase(" RWMT.MULTIPLAYER ", true)]
    [TestCase("rwmt.MultiplayerCompatibility", false)]
    [TestCase("LordRevan.Multiplayer", false)]
    [TestCase(null, false)]
    public void SatisfiesDependency_OnlyForUpstream(string? id, bool met) =>
        Assert.That(ForkIds.SatisfiesDependency(id), Is.EqualTo(met));

    [TestCase("rwmt.multiplayer", true, true, true)]
    [TestCase("rwmt.multiplayer", false, true, false)]
    [TestCase("rwmt.multiplayer", true, false, false)]
    [TestCase("lordrevan.multiplayer", true, true, false)]
    public void IsOldForkCopy(string id, bool modsFolder, bool buildFile, bool old) =>
        Assert.That(ForkIds.IsOldForkCopy(id, modsFolder, buildFile), Is.EqualTo(old));

    [Test]
    public void OldCopy_IsTheSpecText() =>
        Assert.That(WorkshopTexts.OldCopy("X"), Is.EqualTo(
            "An old copy of the Multiplayer mod is in X. The Steam Workshop copy replaces it. Remove the old folder?"));

    // The loader may read these before MultiplayerCommon loads.
    [Test]
    public void TheLoadersMembers_AreConstants()
    {
        Assert.That(typeof(ForkIds).GetField(nameof(ForkIds.UpstreamPackageIdLower))!.IsLiteral, Is.True);
        Assert.That(typeof(WorkshopTexts).GetField(nameof(WorkshopTexts.BothActive))!.IsLiteral, Is.True);
    }

    // The product builds this text from ForkIds constants. The test spells it out so the words cannot drift.
    [Test]
    public void BothActive_IsTheSpecText() =>
        Assert.That(WorkshopTexts.BothActive, Is.EqualTo(
            "Two copies of Multiplayer are active: this one (LordRevan.Multiplayer) and rwmt.Multiplayer. " +
            "Multiplayer stays off. Open Mods, turn rwmt.Multiplayer off and restart the game."));

    // Product code names the old id only in ForkIds. HarnessDriver is left out: its Harmony ids are names.
    [Test]
    public void NoProductSource_NamesTheOldIdOutsideForkIds()
    {
        var old = new Regex(@"rwmt\.multiplayer(?!compatibility)", RegexOptions.IgnoreCase);
        var source = RepoDir("Source");
        var hits = new[] { "Client", "Common", "Server", "MultiplayerLoader", "Harness", "HarnessShared", "ServerProbe" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(source, d), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && Path.GetFileName(f) != "ForkIds.cs"
                        && old.IsMatch(File.ReadAllText(f)))
            .ToList();
        Assert.That(hits, Is.Empty);
    }

    private static string RepoDir(string name)
    {
        var dir = TestContext.CurrentContext.TestDirectory;
        while (!File.Exists(Path.Combine(dir, "Source", "Common", "ForkIds.cs")))
            dir = Path.GetDirectoryName(dir) ?? throw new DirectoryNotFoundException("repository root not found");
        return Path.Combine(dir, name);
    }
}

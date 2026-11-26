using System.Xml.Linq;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class AboutFolderTest
{
    [Test]
    public void TheAboutFile_NamesTheFork_AndMarksUpstreamIncompatible()
    {
        var root = XDocument.Load(RepoFile("About", "About.xml")).Root!;
        List<string> Items(string e) => root.Element(e)!.Elements("li").Select(li => li.Value.Trim()).ToList();
        Assert.That(root.Element("packageId")!.Value, Is.EqualTo(ForkIds.PackageId));
        Assert.That(root.Element("name")!.Value, Is.EqualTo(ForkIds.ModName));
        Assert.That(root.Element("author")!.Value, Is.EqualTo("LordRevan"));
        Assert.That(Items("incompatibleWith"), Is.EqualTo(new[] { ForkIds.UpstreamPackageId }));
        Assert.That(root.Element("modDependencies")!.Elements("li").Select(li => li.Element("packageId")!.Value),
            Is.EqualTo(new[] { "zetrith.prepatcher" }));
        Assert.That(Items("loadBefore"), Is.SupersetOf(new[]
            { "rwmt.MultiplayerCompatibility", "brrainz.achtung", "adaptive.storage.framework" }));
        var description = root.Element("description")!.Value;
        Assert.That(description, Does.Contain("https://github.com/rwmt/Multiplayer").And.Contain("MIT license")
            .And.Contain(ForkIds.UpstreamPackageId));
    }

    [Test]
    public void NoUpstreamItemIdAndNoUpstreamManifestShip()
    {
        var id = RepoFile("About", "PublishedFileId.txt");
        if (File.Exists(id))
        {
            var text = File.ReadAllText(id).Trim();
            Assert.That(text, Does.Match("^[0-9]+$"));
            Assert.That(text, Is.Not.EqualTo("2606448745").And.Not.EqualTo("1752864297"));
        }
        Assert.That(File.Exists(RepoFile("About", "Manifest.xml")), Is.False);
    }

    // A272: v0.1.0 created the fork's Workshop item. tools/workshop-release.sh reads its id from this file, so later
    // uploads update that item and an upload without the file cannot create a second one.
    [Test]
    public void TheItemIdFile_HoldsTheForksWorkshopItem()
    {
        var id = RepoFile("About", "PublishedFileId.txt");
        Assert.That(File.Exists(id), Is.True);
        Assert.That(File.ReadAllText(id).Trim(), Is.EqualTo("3845506957"));
    }

    // A272: the mod's url is the fork's public repository; the description keeps the upstream credit.
    [Test]
    public void TheAboutFilesUrl_IsTheForksRepository()
    {
        var root = XDocument.Load(RepoFile("About", "About.xml")).Root!;
        Assert.That(root.Element("url")!.Value, Is.EqualTo("https://github.com/CyberPotato54/Multiplayer"));
    }

    [Test]
    public void ThePreview_IsAPngUnderTheWorkshopLimit()
    {
        var bytes = File.ReadAllBytes(RepoFile("About", "Preview.png"));
        Assert.That(bytes.Length, Is.LessThanOrEqualTo(1_000_000));
        Assert.That(bytes.Take(8), Is.EqualTo(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));
    }

    private static string RepoFile(params string[] parts)
    {
        var dir = TestContext.CurrentContext.TestDirectory;
        while (!File.Exists(Path.Combine(dir, "About", "About.xml")))
            dir = Path.GetDirectoryName(dir) ?? throw new DirectoryNotFoundException("repository root not found");
        return Path.Combine(new[] { dir }.Concat(parts).ToArray());
    }
}

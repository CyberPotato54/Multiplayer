using System.Xml.Linq;
using Multiplayer.Common;

namespace Tests;

/// <summary>
/// A271: the mod uses the game's own System.IO.Compression (Mono, MIT, 4.0.0.0 in RimWorldWin64_Data\Managed) and
/// ships no copy of the NuGet package System.IO.Compression 4.3.0, whose licence is the Microsoft .NET Library licence.
/// The projects compile against the copy in Krafs.Rimworld.Ref, so no game install is needed to build. The server runs
/// on .NET, whose framework has its own.
/// </summary>
[TestFixture]
public class GameCompressionTest
{
    [Test]
    public void MultiplayerCommon_ReferencesTheGamesCompressionAssembly()
    {
        var refs = typeof(MpZipFile).Assembly.GetReferencedAssemblies()
            .Where(a => a.Name == "System.IO.Compression").ToList();

        Assert.That(refs, Has.Count.EqualTo(1));
        Assert.That(refs[0].Version, Is.EqualTo(new Version(4, 0, 0, 0)),
            "MultiplayerCommon must bind to the game's System.IO.Compression 4.0.0.0. The NuGet package's is 4.1.2.0.");
    }

    [Test]
    public void NoProject_ReferencesTheNuGetCompressionPackage()
    {
        var hits = Directory.EnumerateFiles(RepoPath("Source"), "*.csproj", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Where(f => XDocument.Load(f).Descendants("PackageReference").Any(p =>
                string.Equals(((string?)p.Attribute("Include") ?? (string?)p.Attribute("Update"))?.Trim(),
                    "System.IO.Compression", StringComparison.OrdinalIgnoreCase)))
            .Select(f => Path.GetRelativePath(RepoPath(), f))
            .ToList();

        Assert.That(hits, Is.Empty);
    }

    [Test]
    public void TheClientBuild_RemovesAStaleCompressionCopyFromTheModFolder()
    {
        // Builds up to the first upload (0.1.0+135baeb) copied the NuGet DLL into Assemblies/, and the copy target
        // never removes a file.
        var target = XDocument.Load(RepoPath("Source", "Client", "Multiplayer.csproj")).Descendants("Target")
            .Single(t => (string?)t.Attribute("Name") == "CopyToRimworld");
        var deletes = target.Elements("Delete").Select(d => ((string?)d.Attribute("Files") ?? "").Replace('/', '\\'));

        Assert.That(deletes, Has.Some.EqualTo("$(ModOutputPath)\\Assemblies\\System.IO.Compression.dll"));
        Assert.That(target.Attribute("AfterTargets")?.Value, Is.EqualTo("Build"));
    }

    [Test]
    public void TheNotices_NameNoMicrosoftLibrary()
    {
        var notices = File.ReadAllText(RepoPath("THIRD-PARTY-NOTICES.txt"));

        Assert.That(notices, Does.Not.Contain("System.IO.Compression"));
        Assert.That(notices, Does.Not.Contain("MICROSOFT .NET LIBRARY"));
        Assert.That(notices, Does.Not.Contain("Microsoft .NET Library"));
    }

    private static string RepoPath(params string[] parts)
    {
        var dir = TestContext.CurrentContext.TestDirectory;
        while (!File.Exists(Path.Combine(dir, "THIRD-PARTY-NOTICES.txt")))
            dir = Path.GetDirectoryName(dir) ?? throw new DirectoryNotFoundException("repository root not found");
        return Path.Combine(new[] { dir }.Concat(parts).ToArray());
    }
}

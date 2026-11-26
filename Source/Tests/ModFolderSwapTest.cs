using Multiplayer.Common;

namespace Tests;

// Item 3: the folder swap of Sync with server, in a temp folder.
[TestFixture]
public class ModFolderSwapTest
{
    private string root = null!;
    private string mods = null!;
    private string staging = null!;
    private string source = null!;

    [SetUp]
    public void SetUp()
    {
        root = Path.Combine(Path.GetTempPath(), "mpswap-" + Guid.NewGuid().ToString("N"));
        mods = Path.Combine(root, "Mods");
        staging = Path.Combine(root, "MpModSync");
        source = Path.Combine(root, "workshop", "123");
        Directory.CreateDirectory(mods);
        Write(Path.Combine(source, "About", "About.xml"), "about");
        Write(Path.Combine(source, "Assemblies", "A.dll"), "dll1");
        Write(Path.Combine(source, "Defs", "D.xml"), "defs");
    }

    [TearDown]
    public void TearDown() => Directory.Delete(root, true);

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string Target => Path.Combine(mods, "123");

    // A copy an earlier sync made holds the marker
    private void MarkTarget() => Write(Path.Combine(Target, ModFolderSwap.MarkerFile), ModFolderSwap.MarkerText);

    [Test]
    public void ACopy_LandsAtTheTarget_AndLeavesNothingBehind()
    {
        var result = ModFolderSwap.Replace(source, Target, staging, false);
        Assert.That(result, Is.EqualTo(SwapResult.Swapped));
        Assert.That(File.ReadAllText(Path.Combine(Target, "Assemblies", "A.dll")), Is.EqualTo("dll1"));
        Assert.That(Directory.GetDirectories(mods).Select(Path.GetFileName), Is.EqualTo(new[] { "123" }));
        Assert.That(Directory.GetDirectories(staging), Is.Empty);
    }

    [Test]
    public void AFailedCopy_LeavesNoFolderInTheModsFolder_AndNoStagedFolder()
    {
        var n = 0;
        Assert.Throws<IOException>(() => ModFolderSwap.Replace(source, Target, staging, false,
            (a, b) =>
            {
                if (++n == 2) throw new IOException("disk full");
                File.Copy(a, b, true);
            }));
        Assert.That(Directory.GetDirectories(mods), Is.Empty);
        Assert.That(Directory.GetDirectories(staging), Is.Empty);
    }

    [Test]
    public void AFailedCopy_KeepsTheOldFrozenCopy()
    {
        Write(Path.Combine(Target, "About", "About.xml"), "old");
        MarkTarget();
        Assert.Throws<IOException>(() => ModFolderSwap.Replace(source, Target, staging, true,
            (_, _) => throw new IOException("locked")));
        Assert.That(File.ReadAllText(Path.Combine(Target, "About", "About.xml")), Is.EqualTo("old"));
        Assert.That(Directory.GetDirectories(mods).Length, Is.EqualTo(1));
    }

    [Test]
    public void AFailedSwap_MovesTheOldCopyBack()
    {
        Write(Path.Combine(Target, "About", "About.xml"), "old");
        MarkTarget();
        // The staged folder vanishes after its last file, as when a scanner takes it: the move into place then fails.
        Assert.Catch<IOException>(() => ModFolderSwap.Replace(source, Target, staging, true, (a, b) =>
        {
            File.Copy(a, b, true);
            if (a.EndsWith("About.xml")) Directory.Delete(Path.Combine(staging, "123.mpsync"), true);
        }));
        Assert.That(File.ReadAllText(Path.Combine(Target, "About", "About.xml")), Is.EqualTo("old"));
        Assert.That(Directory.GetDirectories(staging), Is.Empty);
    }

    [Test]
    public void AboutIsCopiedLast()
    {
        var order = new List<string>();
        ModFolderSwap.Replace(source, Target, staging, false, (a, b) =>
        {
            order.Add(Path.GetFileName(Path.GetDirectoryName(a))!);
            File.Copy(a, b, true);
        });
        Assert.That(order.Last(), Is.EqualTo("About"));
        Assert.That(order.IndexOf("Assemblies"), Is.LessThan(order.IndexOf("About")));
    }

    [Test]
    public void AReplacement_ReplacesTheOldCopy()
    {
        Write(Path.Combine(Target, "Assemblies", "A.dll"), "stale");
        Write(Path.Combine(Target, "Extra.txt"), "x");
        MarkTarget();
        Assert.That(ModFolderSwap.Replace(source, Target, staging, true), Is.EqualTo(SwapResult.Swapped));
        Assert.That(File.ReadAllText(Path.Combine(Target, "Assemblies", "A.dll")), Is.EqualTo("dll1"));
        Assert.That(File.Exists(Path.Combine(Target, "Extra.txt")), Is.False);
        Assert.That(ModFolderSwap.IsMadeBySync(Target), Is.True, "the new copy is marked too");
    }

    // Final sweep L-7: every copy a sync makes holds the marker, so a later sync can tell it from the player's own.
    [Test]
    public void ACopy_HoldsTheSyncMarker_AndNotTheSteamFolder()
    {
        ModFolderSwap.Replace(source, Target, staging, false);
        Assert.That(File.ReadAllText(Path.Combine(Target, ModFolderSwap.MarkerFile)), Is.EqualTo(ModFolderSwap.MarkerText));
        Assert.That(File.Exists(Path.Combine(source, ModFolderSwap.MarkerFile)), Is.False);
    }

    // Final sweep L-7: a folder without the marker is the player's own, even when the plan expected a frozen copy.
    [Test]
    public void AnUnmarkedFolder_IsRefusedAndKept_EvenWhenThePlanExpectedAFrozenCopy()
    {
        Write(Path.Combine(Target, "Assemblies", "A.dll"), "my edits");
        var e = Assert.Throws<IOException>(() => ModFolderSwap.Replace(source, Target, staging, true));
        Assert.That(e!.Message, Does.Contain(Target).And.Contain("not a copy this sync made"));
        Assert.That(File.ReadAllText(Path.Combine(Target, "Assemblies", "A.dll")), Is.EqualTo("my edits"));
        Assert.That(Directory.Exists(staging) ? Directory.GetDirectories(staging) : Array.Empty<string>(), Is.Empty);
    }

    [Test]
    public void AFolderInTheWayThatThePlanDidNotExpect_IsRefusedAndKept()
    {
        Write(Path.Combine(Target, "About", "About.xml"), "other package");
        var e = Assert.Throws<IOException>(() => ModFolderSwap.Replace(source, Target, staging, false));
        Assert.That(e!.Message, Does.Contain(Target));
        Assert.That(File.ReadAllText(Path.Combine(Target, "About", "About.xml")), Is.EqualTo("other package"));
    }

    [Test]
    public void ClearLeftovers_RemovesStagedFoldersOfBothBuilds_AndOldCopiesWhoseModFolderExists()
    {
        Write(Path.Combine(mods, "9.mpsync", "About", "About.xml"), "x");
        Write(Path.Combine(mods, "9.mpold", "a"), "x");
        Write(Path.Combine(staging, "5.mpsync", "a"), "x");
        Write(Path.Combine(staging, "123.mpold", "a"), "x");
        Directory.CreateDirectory(Target);
        ModFolderSwap.ClearLeftovers(mods, staging);
        Assert.That(Directory.GetDirectories(mods).Select(Path.GetFileName), Is.EqualTo(new[] { "123" }));
        Assert.That(Directory.GetDirectories(staging), Is.Empty);
    }

    [Test]
    public void ClearLeftovers_MovesAnOldCopyBack_WhenTheModFolderIsGone()
    {
        Write(Path.Combine(staging, "123.mpold", "About", "About.xml"), "kept");
        ModFolderSwap.ClearLeftovers(mods, staging);
        Assert.That(File.ReadAllText(Path.Combine(Target, "About", "About.xml")), Is.EqualTo("kept"));
        Assert.That(Directory.GetDirectories(staging), Is.Empty);
    }
}

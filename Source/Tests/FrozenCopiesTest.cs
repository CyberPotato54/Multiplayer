using System.Reflection;
using Multiplayer.Common;

namespace Tests;

// Q4: the rules of the Frozen mod copies window, in temp folders that each test makes.
[TestFixture]
public class FrozenCopiesTest
{
    private static readonly DateTime Day = new(2026, 11, 29);

    private string root = null!;
    private string mods = null!;
    private string staging = null!;

    [SetUp]
    public void SetUp()
    {
        root = Path.Combine(Path.GetTempPath(), "mpfrozen-" + Guid.NewGuid().ToString("N"));
        mods = Path.Combine(root, "Mods");
        staging = Path.Combine(root, "MpModSync");
        Directory.CreateDirectory(mods);
        Directory.CreateDirectory(staging);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(root, true);

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Plain(string name, string? parent = null) =>
        Write(Path.Combine(parent ?? mods, name, "About", "About.xml"), "about");

    private void Frozen(string name, string? parent = null)
    {
        Plain(name, parent);
        Write(Path.Combine(parent ?? mods, name, ModFolderSwap.MarkerFile), ModFolderSwap.MarkerText);
    }

    private static List<string> Names(IEnumerable<string> dirs) => dirs.Select(d => Path.GetFileName(d)!).ToList();

    private FrozenRemovalResult Move(IEnumerable<string> folders, IEnumerable<string>? active = null) =>
        FrozenCopies.MoveToRemoved(mods, staging, folders, active ?? Array.Empty<string>(), Day);

    [Test]
    public void MarkedFolders_ListsOnlyFoldersWithTheMarker()
    {
        Frozen("a");
        Plain("b");
        Frozen("c");
        File.WriteAllText(Path.Combine(mods, "d.txt"), "x");
        Frozen("e.mpsync");
        Assert.That(FrozenCopies.MarkedFolders(mods), Is.EqualTo(new[] { "a", "c" }));
    }

    [Test]
    public void MarkedFolders_OfAMissingFolder_IsEmpty() =>
        Assert.That(FrozenCopies.MarkedFolders(Path.Combine(root, "nothing")), Is.Empty);

    [Test]
    public void StagingRootOf_IsBesideTheModsFolder() =>
        Assert.That(FrozenCopies.StagingRootOf(mods + Path.DirectorySeparatorChar), Is.EqualTo(staging));

    private static readonly FrozenCopy[] Three =
    {
        new("a", "A", "p.a", true, false),
        new("b", "B", "p.b", false, true),
        new("c", "C", "p.c", false, false),
    };

    [Test]
    public void Select_Unused_SkipsActiveCopiesAndCopiesOfActiveMods() =>
        Assert.That(FrozenCopies.Select(Three, FrozenRemoval.Unused).Select(c => c.Folder), Is.EqualTo(new[] { "c" }));

    [Test]
    public void Select_All_SkipsOnlyActiveCopies() =>
        Assert.That(FrozenCopies.Select(Three, FrozenRemoval.All).Select(c => c.Folder), Is.EqualTo(new[] { "b", "c" }));

    [Test]
    public void MoveToRemoved_MovesAMarkedFolder_IntoTheDatedFolder()
    {
        Frozen("a");
        var result = Move(new[] { "a" });
        Assert.That(Directory.Exists(Path.Combine(mods, "a")), Is.False);
        Assert.That(File.Exists(Path.Combine(staging, "removed-2026-11-29", "a", ModFolderSwap.MarkerFile)), Is.True);
        Assert.That(File.Exists(Path.Combine(staging, "removed-2026-11-29", "a", "About", "About.xml")), Is.True);
        Assert.That(result.Moved, Is.EqualTo(new[] { "a" }));
        Assert.That(result.Failed, Is.Empty);
        Assert.That(result.Destination, Is.EqualTo(FrozenCopies.RemovedFolderFor(staging, Day)));
    }

    [Test]
    public void MoveToRemoved_LeavesAFolderWithoutTheMarker()
    {
        Plain("p");
        var result = Move(new[] { "p" });
        Assert.That(result.Moved, Is.Empty);
        Assert.That(Directory.Exists(Path.Combine(mods, "p", "About")), Is.True);
    }

    [Test]
    public void MoveToRemoved_LeavesAnActiveFolder_ComparedByFullPath()
    {
        Frozen("123");
        // A trailing separator must not matter.
        var result = Move(new[] { "123" }, new[] { Path.Combine(mods, "123") + "/" });
        Assert.That(result.Moved, Is.Empty);
        Assert.That(Directory.Exists(Path.Combine(mods, "123")), Is.True);

        // The Steam folder of the same name is another folder: the frozen copy is not active through it.
        result = Move(new[] { "123" }, new[] { Path.Combine(root, "workshop", "123") });
        Assert.That(result.Moved, Is.EqualTo(new[] { "123" }));
        Assert.That(Directory.Exists(Path.Combine(mods, "123")), Is.False);
    }

    [Test]
    public void MoveToRemoved_RefusesNamesThatLeaveTheModsFolder()
    {
        Frozen("outside", root);
        Frozen("a");
        Frozen("b", Path.Combine(mods, "a"));
        FrozenRemovalResult result = null!;
        Assert.DoesNotThrow(() =>
            result = Move(new[] { "..", ".", "", "../outside", "..\\outside", "a/b", Path.Combine(root, "outside") }));
        Assert.That(result.Moved, Is.Empty);
        Assert.That(File.Exists(Path.Combine(root, "outside", ModFolderSwap.MarkerFile)), Is.True);
        Assert.That(File.Exists(Path.Combine(mods, "a", "b", ModFolderSwap.MarkerFile)), Is.True);
        Assert.That(Directory.Exists(Path.Combine(mods, "a")), Is.True);
    }

    [Test]
    public void MoveToRemoved_TakesNoNameThatTheListingDidNotGive()
    {
        // A folder that exists with the marker but is a stage folder is not listed, so it is never moved.
        Frozen("x.mpsync");
        Frozen("y.mpold");
        var result = Move(new[] { "x.mpsync", "y.mpold", "missing" });
        Assert.That(result.Moved, Is.Empty);
        Assert.That(Directory.Exists(Path.Combine(mods, "x.mpsync")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(mods, "y.mpold")), Is.True);
    }

    [Test]
    public void MoveToRemoved_TheSameNameTwice_KeepsBoth()
    {
        Frozen("a");
        Move(new[] { "a" });
        Frozen("a");
        var result = Move(new[] { "a" });
        Assert.That(result.Moved, Is.EqualTo(new[] { "a" }));
        Assert.That(Names(Directory.GetDirectories(result.Destination)).OrderBy(n => n, StringComparer.Ordinal),
            Is.EqualTo(new[] { "a", "a-2" }));
    }

    [Test]
    public void MoveToRemoved_AMoveThatThrows_IsListedAsFailed_AndTheRestGoOn()
    {
        // The dated folder is a file, so creating it throws an IOException.
        File.WriteAllText(Path.Combine(staging, "removed-2026-11-29"), "in the way");
        Frozen("a");
        Frozen("b");
        var result = Move(new[] { "a", "b" });
        Assert.That(result.Failed, Is.EqualTo(new[] { "a", "b" }));
        Assert.That(result.Moved, Is.Empty);
        Assert.That(File.Exists(Path.Combine(mods, "a", ModFolderSwap.MarkerFile)), Is.True);
        Assert.That(File.Exists(Path.Combine(mods, "b", ModFolderSwap.MarkerFile)), Is.True);
    }


    [Test]
    public void MoveToRemoved_OneFailure_DoesNotStopTheNext()
    {
        Frozen("a");
        Frozen("b");
        var dated = Path.Combine(staging, "removed-2026-11-29");
        Directory.CreateDirectory(dated);
        // A plain file already holds the name "a" at the target, so the move of "a" throws and "b" still moves.
        File.WriteAllText(Path.Combine(dated, "a"), "x");
        var result = Move(new[] { "a", "b" });
        Assert.That(result.Failed, Is.EqualTo(new[] { "a" }));
        Assert.That(result.Moved, Is.EqualTo(new[] { "b" }));
        Assert.That(File.Exists(Path.Combine(mods, "a", ModFolderSwap.MarkerFile)), Is.True);
        Assert.That(File.Exists(Path.Combine(mods, "a", "About", "About.xml")), Is.True);
        Assert.That(File.Exists(Path.Combine(dated, "b", ModFolderSwap.MarkerFile)), Is.True);
    }

    [Test]
    public void MoveToRemoved_RefusesASymbolicLink_AndDoesNotFollowIt()
    {
        var real = Path.Combine(root, "elsewhere", "real");
        Frozen("real", Path.Combine(root, "elsewhere"));
        var link = Path.Combine(mods, "link");
        try
        {
            Directory.CreateSymbolicLink(link, real);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Assert.Ignore("This system does not let the test make a symbolic link: " + e.Message);
        }

        Assert.That(FrozenCopies.MarkedFolders(mods), Is.EqualTo(new[] { "link" }));
        var result = Move(new[] { "link" });
        Assert.That(result.Moved, Is.Empty);
        Assert.That(result.Failed, Is.EqualTo(new[] { "link" }));
        Assert.That(new DirectoryInfo(link).Attributes & FileAttributes.ReparsePoint, Is.Not.EqualTo((FileAttributes)0));
        Assert.That(File.Exists(Path.Combine(real, ModFolderSwap.MarkerFile)), Is.True);
        Assert.That(Directory.Exists(Path.Combine(staging, "removed-2026-11-29", "link")), Is.False);
    }

    [Test]
    public void ClearLeftovers_KeepsTheRemovedFolders()
    {
        Write(Path.Combine(staging, "removed-2026-11-29", "a", ModFolderSwap.MarkerFile), "m");
        Directory.CreateDirectory(Path.Combine(staging, "old.mpsync"));
        Directory.CreateDirectory(Path.Combine(staging, "b.mpold"));
        Plain("b");

        ModFolderSwap.ClearLeftovers(mods, staging);

        Assert.That(File.Exists(Path.Combine(staging, "removed-2026-11-29", "a", ModFolderSwap.MarkerFile)), Is.True);
        Assert.That(Directory.Exists(Path.Combine(staging, "old.mpsync")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(staging, "b.mpold")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(mods, "b")), Is.True);
    }

    [Test]
    public void StateOf_ReadsTheThreeStates()
    {
        Assert.That(FrozenCopies.StateOf(new FrozenCopy("a", "A", "p", true, false)), Is.EqualTo(FrozenCopiesTexts.StateInUse));
        Assert.That(FrozenCopies.StateOf(new FrozenCopy("a", "A", "p", false, true)),
            Is.EqualTo(FrozenCopiesTexts.StateSteamActive));
        Assert.That(FrozenCopies.StateOf(new FrozenCopy("a", "A", "p", false, false)),
            Is.EqualTo(FrozenCopiesTexts.StateNotInUse));
    }

    [Test]
    public void TheTexts_HaveNoEmDash()
    {
        var texts = typeof(FrozenCopiesTexts).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!).ToList();
        texts.Add(FrozenCopiesTexts.ConfirmRemoveAll(1));
        texts.Add(FrozenCopiesTexts.ConfirmRemoveAll(2));
        texts.Add(FrozenCopiesTexts.Moved(1, 0, "x"));
        texts.Add(FrozenCopiesTexts.Moved(2, 1, "x"));
        Assert.That(texts, Has.Count.GreaterThan(15));
        foreach (var text in texts) Assert.That(text, Does.Not.Contain("\u2014"));
    }

    [Test]
    public void ConfirmRemoveAll_SaysCopyForOne_AndCopiesForMore()
    {
        Assert.That(FrozenCopiesTexts.ConfirmRemoveAll(1), Does.Contain("1 frozen copy "));
        Assert.That(FrozenCopiesTexts.ConfirmRemoveAll(2), Does.Contain("2 frozen copies "));
    }

    [Test]
    public void TheCommonCode_NeverDeletes()
    {
        string? path = null;
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "Source", "Common", "ModSync", "FrozenCopies.cs");
            if (File.Exists(candidate))
            {
                path = candidate;
                break;
            }
        }

        Assert.That(path, Is.Not.Null);
        var text = File.ReadAllText(path!);
        Assert.That(text, Does.Not.Contain("Delete"));
        Assert.That(text, Does.Not.Contain("recursive"));
    }

    [Test]
    public void ClearLeftovers_KeepsDatedRemovedFolders_WithAndWithoutContent()
    {
        Write(Path.Combine(staging, "removed-2026-11-29", "a", ModFolderSwap.MarkerFile), "m");
        Write(Path.Combine(staging, "removed-2026-11-29", "a-2", ModFolderSwap.MarkerFile), "m");
        Directory.CreateDirectory(Path.Combine(staging, "removed-2026-11-30"));

        ModFolderSwap.ClearLeftovers(mods, staging);

        Assert.That(File.Exists(Path.Combine(staging, "removed-2026-11-29", "a", ModFolderSwap.MarkerFile)), Is.True);
        Assert.That(File.Exists(Path.Combine(staging, "removed-2026-11-29", "a-2", ModFolderSwap.MarkerFile)), Is.True);
        Assert.That(Directory.Exists(Path.Combine(staging, "removed-2026-11-30")), Is.True);
    }

    [Test]
    public void ClearLeftovers_HandlesRemovedLookalikes_AsBeforeTheFix()
    {
        // The leftover of a mod whose folder is named removed-foo: restored because the mod folder is gone.
        Write(Path.Combine(staging, "removed-foo.mpold", "About", "About.xml"), "old");
        // A staged copy of that kind of mod, a plain staging folder named removed-foo, and names that are not dates.
        Directory.CreateDirectory(Path.Combine(staging, "removed-foo.mpsync"));
        Directory.CreateDirectory(Path.Combine(staging, "removed-foo"));
        Directory.CreateDirectory(Path.Combine(staging, "removed-2026-11-29-2"));
        Directory.CreateDirectory(Path.Combine(staging, "removed-2026-13-45"));
        Directory.CreateDirectory(Path.Combine(staging, "removed-2026-11-29.mpold"));

        ModFolderSwap.ClearLeftovers(mods, staging);

        Assert.That(File.Exists(Path.Combine(mods, "removed-foo", "About", "About.xml")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(staging, "removed-foo.mpold")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(staging, "removed-foo.mpsync")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(staging, "removed-foo")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(staging, "removed-2026-11-29-2")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(staging, "removed-2026-13-45")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(staging, "removed-2026-11-29.mpold")), Is.False);
    }

    [Test]
    public void IsRemovedFolderName_AcceptsExactlyWhatRemovedFolderForMakes()
    {
        Assert.That(FrozenCopies.IsRemovedFolderName(Path.GetFileName(FrozenCopies.RemovedFolderFor(staging, Day))), Is.True);
        Assert.That(FrozenCopies.IsRemovedFolderName("removed-2026-01-05"), Is.True);
        foreach (var name in new[]
                 {
                     "", "removed-", "removed-foo", "removed-foo.mpold", "removed-foo.mpsync", "removed-2026-11-29.mpold",
                     "removed-2026-11-29-2", "removed-2026-13-45", "removed-2026-1-5", "Removed-2026-11-29", "x-2026-11-29"
                 })
            Assert.That(FrozenCopies.IsRemovedFolderName(name), Is.False, name);
    }

    [Test]
    public void MoveFailed_NamesTheType_AndNoPath()
    {
        var text = FrozenCopiesTexts.MoveFailed("IOException");
        Assert.That(text, Does.Contain("IOException"));
        Assert.That(text, Does.Contain("Nothing could be moved"));
        Assert.That(text, Does.Not.Contain("\u2014"));
    }
}

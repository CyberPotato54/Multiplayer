using Multiplayer.Common;
using Multiplayer.Server.Notes;
using Tomlyn.Model;

namespace Tests;

[TestFixture]
public class SmallTomlStoreTest
{
    private const string Name = "thing.toml";
    private TempDataDir dir = null!;
    private List<string> info = null!;
    private List<string> errors = null!;
    private List<string> items = null!;
    private int shrinkCalls;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        info = [];
        errors = [];
        items = [];
        shrinkCalls = 0;
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        dir.Dispose();
    }

    private string Path => dir.File(Name);

    private SmallTomlStore NewStore(int maxBytes = 4096, bool withShrink = false)
    {
        Func<bool>? shrink = null;
        if (withShrink)
            shrink = () =>
            {
                shrinkCalls++;
                if (items.Count == 0) return false;
                items.RemoveAt(0);
                return true;
            };
        var store = new SmallTomlStore(Path, maxBytes, 1, Build, Apply, shrink);
        store.Load();
        return store;
    }

    private TomlTable Build()
    {
        var array = new TomlArray();
        foreach (var i in items) array.Add(i);
        return new TomlTable { ["items"] = array };
    }

    private void Apply(TomlTable root)
    {
        var loaded = new List<string>();
        if (root.TryGetValue("items", out var v))
        {
            if (v is not TomlArray array) throw new FormatException("items is not a list");
            foreach (var e in array)
            {
                if (e is not string s) throw new FormatException("item is not text");
                loaded.Add(s);
            }
        }

        items.Clear();
        items.AddRange(loaded);
    }

    [Test]
    public void AMissingFile_IsEmpty_AndLogsNothing()
    {
        NewStore();
        Assert.That(items, Is.Empty);
        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void TheContent_RoundTripsThroughTheFile()
    {
        var store = NewStore();
        items.AddRange(["a", "b"]);
        store.MarkDirty();
        store.Flush();

        items.Clear();
        NewStore();

        Assert.That(items, Is.EqualTo(new[] { "a", "b" }));
    }

    [Test]
    public void ANonParsingFile_IsSetAsideAsBad_WithOneLogLineThatHoldsNoContent()
    {
        File.WriteAllText(Path, "version = 1\nitems = [ \"topsecret\"\n");
        NewStore();

        Assert.That(items, Is.Empty);
        Assert.That(File.Exists(Path), Is.False);
        Assert.That(File.Exists(Path + ".bad"), Is.True);
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain(Name).And.Not.Contain("topsecret"));
    }

    [Test]
    public void AnUnknownVersion_IsSetAside()
    {
        File.WriteAllText(Path, "version = 2\n");
        NewStore();
        Assert.That(File.Exists(Path + ".bad"), Is.True);
        Assert.That(errors, Has.Count.EqualTo(1));
    }

    [Test]
    public void ABadValue_IsSetAside_AndTheLogNamesTheFileOnly()
    {
        File.WriteAllText(Path, "version = 1\nitems = [ 5 ]\n");
        NewStore();
        Assert.That(File.Exists(Path + ".bad"), Is.True);
        Assert.That(errors.Single(), Does.Contain(Name));
    }

    [Test]
    public void AnUnreadableFile_StartsEmpty_AndLogsOnce()
    {
        File.WriteAllText(Path, "version = 1\n");
        var store = new SmallTomlStore(Path, 4096, 1, Build, Apply) { ReadText = _ => throw new IOException("denied") };
        store.Load();
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(items, Is.Empty);
    }

    [Test]
    public void AFileOverTheLoadLimit_IsSetAsideWithoutBeingRead()
    {
        File.WriteAllText(Path, "version = 1\n# " + new string('x', 2 * 100));
        var read = false;
        var store = new SmallTomlStore(Path, 100, 1, Build, Apply) { ReadText = _ => { read = true; return ""; } };
        store.Load();
        Assert.That(read, Is.False);
        Assert.That(File.Exists(Path + ".bad"), Is.True);
        Assert.That(errors, Has.Count.EqualTo(1));
    }

    [Test]
    public void AFileAtTheLoadLimit_IsStillRead()
    {
        var text = "version = 1\nitems = [\"a\"]\n#";
        text += new string('x', 200 - text.Length);
        File.WriteAllText(Path, text);
        Assert.That(new FileInfo(Path).Length, Is.EqualTo(200));
        var store = new SmallTomlStore(Path, 100, 1, Build, Apply);
        store.Load();
        Assert.That(items, Is.EqualTo(new[] { "a" }));
        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void AFailedSetAside_BlocksWritesUntilRestart_AndKeepsTheFile()
    {
        File.WriteAllText(Path, "not toml [[[");
        var store = new SmallTomlStore(Path, 4096, 1, Build, Apply)
            { SetAside = (_, _) => throw new IOException("locked") };
        store.Load();
        Assert.That(errors, Has.Count.EqualTo(2));

        items.Add("x");
        store.MarkDirty();
        store.Flush();

        Assert.That(File.ReadAllText(Path), Is.EqualTo("not toml [[["));
    }

    [Test]
    public void TheWrite_IsSecret_AndAtomic()
    {
        var seen = new List<string>();
        var old = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = seen.Add;
        try
        {
            var store = NewStore();
            items.Add("a");
            store.MarkDirty();
            store.Flush();
        }
        finally
        {
            AtomicFile.RestrictToOwner = old;
        }

        Assert.That(seen.Single(), Does.EndWith(Name + ".tmp"));
        Assert.That(File.Exists(Path), Is.True);
        Assert.That(File.Exists(Path + ".tmp"), Is.False);
    }

    [Test]
    public void TheFile_HasMode600_OnLinux()
    {
        Assume.That(OperatingSystem.IsLinux());
        var old = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = Multiplayer.Server.Modules.ServerFileMode.RestrictToOwner;
        try
        {
            var store = NewStore();
            items.Add("a");
            store.MarkDirty();
            store.Flush();
        }
        finally
        {
            AtomicFile.RestrictToOwner = old;
        }

        Assert.That(File.GetUnixFileMode(Path), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void TheWrite_HappensAfterTheCountdown_NotAtOnce()
    {
        var store = NewStore();
        items.Add("a");
        store.MarkDirty();
        Assert.That(File.Exists(Path), Is.False);

        for (var i = 0; i < SmallTomlStore.WriteSeconds - 1; i++) store.OnSecond();
        Assert.That(File.Exists(Path), Is.False);

        store.OnSecond();
        Assert.That(File.Exists(Path), Is.True);
        Assert.That(store.Dirty, Is.False);
    }

    [Test]
    public void AShorterCountdown_WinsOverALongerOne()
    {
        var store = NewStore();
        items.Add("a");
        store.MarkDirty();
        store.MarkDirty(2);
        store.OnSecond();
        store.OnSecond();
        Assert.That(File.Exists(Path), Is.True);
    }

    [Test]
    public void Flush_WritesAtOnce_AndDoesNothingWhenClean()
    {
        var store = NewStore();
        store.Flush();
        Assert.That(File.Exists(Path), Is.False);

        items.Add("a");
        store.MarkDirty();
        store.Flush();
        Assert.That(File.Exists(Path), Is.True);
    }

    [Test]
    public void AFailingWrite_KeepsTheMemory_LogsOnce_AndSucceedsLater()
    {
        var old = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => throw new IOException("disk full");
        var store = NewStore();
        items.Add("a");
        store.MarkDirty();
        try
        {
            store.Flush();
            store.Flush();
            for (var i = 0; i < SmallTomlStore.WriteSeconds * 2; i++) store.OnSecond();

            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(store.WriteFailing, Is.True);
            Assert.That(store.Dirty, Is.True);
            Assert.That(items, Is.EqualTo(new[] { "a" }));
        }
        finally
        {
            AtomicFile.RestrictToOwner = old;
        }

        store.Flush();
        Assert.That(store.WriteFailing, Is.False);
        Assert.That(File.Exists(Path), Is.True);
        Assert.That(info.Any(l => l.Contains("saved again")), Is.True);
    }

    [Test]
    public void TheFile_StaysUnderTheCap_ByDroppingTheOldestFirst()
    {
        var store = NewStore(maxBytes: 600, withShrink: true);
        for (var i = 0; i < 50; i++) items.Add("item-number-" + i);
        store.MarkDirty();
        store.Flush();

        Assert.That(new FileInfo(Path).Length, Is.LessThanOrEqualTo(600));
        Assert.That(shrinkCalls, Is.GreaterThan(0));
        Assert.That(items[^1], Is.EqualTo("item-number-49"));
        Assert.That(items, Does.Not.Contain("item-number-0"));
    }

    [Test]
    public void WithNothingLeftToDrop_TheShrinkStops_AndNothingOverTheCapIsWritten()
    {
        var store = NewStore(maxBytes: 10, withShrink: true);
        items.Add("a");
        store.MarkDirty();
        store.Flush();
        Assert.That(items, Is.Empty);
        Assert.That(File.Exists(Path), Is.False);
        Assert.That(errors, Has.Count.EqualTo(1));
        store.MarkDirty();
        store.Flush();
        Assert.That(errors, Has.Count.EqualTo(1), "logged once");
    }

    [Test]
    public void WithoutAShrink_AnOverCapText_IsRefused_NotWritten()
    {
        var store = NewStore(maxBytes: 40);
        for (var i = 0; i < 20; i++) items.Add("item-number-" + i);
        store.MarkDirty();
        store.Flush();

        Assert.That(File.Exists(Path), Is.False);
        Assert.That(items, Has.Count.EqualTo(20), "memory is kept");
        Assert.That(errors.Single(), Does.Contain(Name));
    }

    [Test]
    public void ABadFileHalfApplied_IsResetBeforeTheSetAside()
    {
        File.WriteAllText(Path, "version = 1\nitems = [ \"a\", 5 ]\n");
        var store = new SmallTomlStore(Path, 4096, 1, Build, root =>
        {
            items.Add("partial");
            Apply(root);
        }, reset: () => items.Clear());
        store.Load();

        Assert.That(items, Is.Empty);
        Assert.That(File.Exists(Path + ".bad"), Is.True);
    }
}

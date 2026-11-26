using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class AtomicFileTest
{
    [TearDown]
    public void TearDown()
    {
        AtomicFile.RestrictToOwner = null;
    }

    [Test]
    public void Write_NewFile_HasTheBytes_AndLeavesNoTempFile()
    {
        using var dir = new TempDataDir();
        var p = dir.File("a.bin");
        AtomicFile.Write(p, [1, 2, 3]);
        Assert.That(File.ReadAllBytes(p), Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(File.Exists(p + ".tmp"), Is.False);
    }

    [Test]
    public void Write_ExistingFile_IsReplaced()
    {
        using var dir = new TempDataDir();
        var p = dir.File("a.bin");
        AtomicFile.Write(p, [1]);
        AtomicFile.Write(p, [2, 2]);
        Assert.That(File.ReadAllBytes(p), Is.EqualTo(new byte[] { 2, 2 }));
    }

    [Test]
    public void Write_NotDurable_WritesTheSameBytes()
    {
        using var dir = new TempDataDir();
        var p = dir.File("a.bin");
        AtomicFile.Write(p, [7, 8], durable: false);
        Assert.That(File.ReadAllBytes(p), Is.EqualTo(new byte[] { 7, 8 }));
    }

    [Test]
    public void WriteText_IsUtf8WithoutBom_AndLf()
    {
        using var dir = new TempDataDir();
        var p = dir.File("t.txt");
        AtomicFile.WriteText(p, "é\r\nx");
        Assert.That(File.ReadAllBytes(p), Is.EqualTo(new byte[] { 0xC3, 0xA9, 0x0A, 0x78 }));
    }

    [Test]
    public void Secret_RestrictsTheTempFileBeforeTheFirstByte()
    {
        using var dir = new TempDataDir();
        var p = dir.File("s.bin");
        var records = new List<(string, long)>();
        AtomicFile.RestrictToOwner = path => records.Add((path, new FileInfo(path).Length));
        AtomicFile.Write(p, [1, 2, 3], secret: true);
        Assert.That(records, Is.EqualTo(new List<(string, long)> { (p + ".tmp", 0L) }));
        Assert.That(File.ReadAllBytes(p), Is.EqualTo(new byte[] { 1, 2, 3 }));
    }

    [Test]
    public void NotSecret_NeverCallsTheHook()
    {
        using var dir = new TempDataDir();
        AtomicFile.RestrictToOwner = _ => Assert.Fail("hook must not run");
        AtomicFile.Write(dir.File("n.bin"), [1]);
    }

    [Test]
    public void Secret_WithoutAHook_StillWrites()
    {
        using var dir = new TempDataDir();
        var p = dir.File("s.bin");
        AtomicFile.RestrictToOwner = null;
        AtomicFile.Write(p, [9], secret: true);
        Assert.That(File.ReadAllBytes(p), Is.EqualTo(new byte[] { 9 }));
    }

    [Test]
    public void Secret_HookThrows_LeavesTheTargetAndNoTempFile()
    {
        using var dir = new TempDataDir();
        var p = dir.File("s.bin");
        AtomicFile.Write(p, [1]);
        AtomicFile.RestrictToOwner = _ => throw new IOException("denied");
        Assert.Throws<IOException>(() => AtomicFile.Write(p, [2], secret: true));
        Assert.That(File.ReadAllBytes(p), Is.EqualTo(new byte[] { 1 }));
        Assert.That(File.Exists(p + ".tmp"), Is.False);
    }

    [Test]
    public void WriteFlushed_WritesInPlace()
    {
        using var dir = new TempDataDir();
        var p = dir.File("f.bin");
        AtomicFile.WriteFlushed(p, [4, 5]);
        Assert.That(File.ReadAllBytes(p), Is.EqualTo(new byte[] { 4, 5 }));
        Assert.That(File.Exists(p + ".tmp"), Is.False);
    }
}

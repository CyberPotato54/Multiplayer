using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class SaveFilesTest
{
    private string dir = null!;

    [SetUp]
    public void SetUp()
    {
        dir = Path.Combine(Path.GetTempPath(), "mp-savefiles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(dir, true); }
        catch (IOException) { }
    }

    [Test]
    public void Names_AreSaveTickSuffixAndExtension()
    {
        SaveFiles.Stem(6044).Should().Be("save-6044");
        SaveFiles.Sha(6044).Should().Be("save-6044.sha");
        SaveFiles.Xml(6044).Should().Be("save-6044.xml.gz");
        SaveFiles.Sha(6044, SaveFiles.Before).Should().Be("save-6044-before.sha");
        SaveFiles.Xml(6044, SaveFiles.After).Should().Be("save-6044-after.xml.gz");
    }

    [TestCase("save-1.sha", true)]
    [TestCase("save-1-before.xml.gz", true)]
    [TestCase("save-1.sha.tmp", false)]
    [TestCase("save-1.xml.gz.tmp", false)]
    [TestCase("digest.log", false)]
    [TestCase("xsave-1.sha", false)]
    public void IsSaveFile_TakesTheTwoFinalNamesOnly(string name, bool expected)
    {
        SaveFiles.IsSaveFile(name).Should().Be(expected);
    }

    [Test]
    public void WriteWhole_WritesTheFileAndLeavesNoTemporaryName()
    {
        var path = Path.Combine(dir, "save-1.sha");

        SaveFiles.WriteWhole(path, s => s.Write(new byte[] { 1, 2, 3 }, 0, 3));

        File.ReadAllBytes(path).Should().Equal(1, 2, 3);
        Directory.GetFiles(dir).Should().Equal(path);
    }

    [Test]
    public void WriteWhole_ReplacesAnExistingFile()
    {
        var path = Path.Combine(dir, "save-1.sha");
        File.WriteAllText(path, "old old old");

        SaveFiles.WriteWhole(path, s => s.WriteByte(7));

        File.ReadAllBytes(path).Should().Equal(7);
    }

    [Test]
    public void WriteWhole_AFailedWriteLeavesNoFileAndNoTemporaryName()
    {
        var path = Path.Combine(dir, "save-1.sha");

        var act = () => SaveFiles.WriteWhole(path, s =>
        {
            s.WriteByte(1);
            throw new IOException("cut");
        });

        act.Should().Throw<IOException>();
        Directory.GetFiles(dir).Should().BeEmpty();
    }

    [Test]
    public void WriteWhole_AFailedWriteKeepsTheFileThatWasThere()
    {
        var path = Path.Combine(dir, "save-1.sha");
        File.WriteAllText(path, "whole");

        var act = () => SaveFiles.WriteWhole(path, _ => throw new IOException("cut"));

        act.Should().Throw<IOException>();
        File.ReadAllText(path).Should().Be("whole");
    }
}

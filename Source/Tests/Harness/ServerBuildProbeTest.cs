using System.Text;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class ServerBuildProbeTest
{
    private string dir = null!;

    [SetUp]
    public void SetUp() => dir = Directory.CreateTempSubdirectory("mp-probe-").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(dir, true);

    private static byte[] Padded(byte[] marker) =>
        new byte[] { 1, 2, 3 }.Concat(marker).Concat(new byte[] { 9, 9 }).ToArray();

    [Test]
    public void KnowsDesyncTable_TrueForAnAssemblyWithTheLiteral()
    {
        File.WriteAllBytes(Path.Combine(dir, "x.dll"), Padded(Encoding.Unicode.GetBytes("healsPerHour")));

        ServerBuildProbe.KnowsDesyncTable(dir).Should().BeTrue();
    }

    [Test]
    public void KnowsDesyncTable_TrueForUtf8()
    {
        File.WriteAllBytes(Path.Combine(dir, "Server.exe"), Padded(Encoding.UTF8.GetBytes("healsPerHour")));

        ServerBuildProbe.KnowsDesyncTable(dir).Should().BeTrue();
    }

    [Test]
    public void KnowsDesyncTable_FalseWithoutIt()
    {
        File.WriteAllBytes(Path.Combine(dir, "x.dll"), Padded(Encoding.Unicode.GetBytes("autosaveMinutes")));

        ServerBuildProbe.KnowsDesyncTable(dir).Should().BeFalse();
    }

    [Test]
    public void KnowsDesyncTable_FalseForAMissingFolder() =>
        ServerBuildProbe.KnowsDesyncTable(Path.Combine(dir, "nope")).Should().BeFalse();

    [Test]
    public void KnowsDesyncTable_IgnoresOtherExtensions()
    {
        File.WriteAllBytes(Path.Combine(dir, "x.txt"), Padded(Encoding.UTF8.GetBytes("healsPerHour")));

        ServerBuildProbe.KnowsDesyncTable(dir).Should().BeFalse();
    }

    [TestCase(null, true, DesyncTableChoice.Auto)]
    [TestCase("auto", true, DesyncTableChoice.Auto)]
    [TestCase("on", true, DesyncTableChoice.On)]
    [TestCase("off", true, DesyncTableChoice.Off)]
    [TestCase("yes", false, DesyncTableChoice.Auto)]
    [TestCase("ON", false, DesyncTableChoice.Auto)]
    public void TryParseChoice_Table(string? text, bool ok, DesyncTableChoice choice)
    {
        ServerBuildProbe.TryParseChoice(text, out var parsed).Should().Be(ok);
        parsed.Should().Be(choice);
    }

    [TestCase(DesyncTableChoice.Auto, true, true)]
    [TestCase(DesyncTableChoice.Auto, false, false)]
    [TestCase(DesyncTableChoice.On, false, true)]
    [TestCase(DesyncTableChoice.Off, true, false)]
    public void Knows_AutoScans_OnAndOffOverrideTheScan(DesyncTableChoice choice, bool scan, bool expected) =>
        ServerBuildProbe.Knows(choice, () => scan).Should().Be(expected);

    [Test]
    public void Knows_OnAndOff_DoNotScan()
    {
        ServerBuildProbe.Knows(DesyncTableChoice.On, () => throw new InvalidOperationException()).Should().BeTrue();
        ServerBuildProbe.Knows(DesyncTableChoice.Off, () => throw new InvalidOperationException()).Should().BeFalse();
    }

    [TestCase(null, true, StandaloneDesyncCheck.Log, false)]
    [TestCase(null, false, StandaloneDesyncCheck.Log, null)]
    [TestCase(null, true, StandaloneDesyncCheck.Report, null)]
    [TestCase(null, true, StandaloneDesyncCheck.Off, null)]
    [TestCase(true, true, StandaloneDesyncCheck.Log, true)]
    public void EffectiveHeal_Table(bool? row, bool known, StandaloneDesyncCheck mode, bool? expected) =>
        ServerBuildProbe.EffectiveHeal(row, known, mode).Should().Be(expected);
}

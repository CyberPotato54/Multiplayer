using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class DesyncSettingsTest
{
    private static SettingsRead Read(string toml) => SettingsFile.Read(toml);

    [TearDown]
    public void TearDown() => MultiplayerServer.instance = null;

    [Test]
    public void MissingTable_GivesTheSharedDefault()
    {
        var read = Read("gameName = \"T\"\n");
        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.Desync, Is.SameAs(DesyncSettings.Default));
        Assert.That(DesyncSettings.Default.Heal, Is.True);
        Assert.That(DesyncSettings.Default.HealsPerHour, Is.EqualTo(3));
    }

    [Test]
    public void EveryKey_IsRead()
    {
        var read = Read("[desync]\nheal = false\nhealsPerHour = 7\n");
        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.Desync.Heal, Is.False);
        Assert.That(read.Tables.Desync.HealsPerHour, Is.EqualTo(7));
    }

    [TestCase(0)]
    [TestCase(21)]
    public void HealsPerHourOutOfRange_IsAProblem(int value)
    {
        var read = Read($"[desync]\nhealsPerHour = {value}\n");
        Assert.That(read.Problem, Is.Not.Null);
        Assert.That((read.Problem!.Kind, read.Problem.Key),
            Is.EqualTo((SettingsProblemKind.OutOfRange, "healsPerHour")));
    }

    [Test]
    public void TheStormKeys_HaveTheirDefaults_AndAreRead()
    {
        Assert.That(DesyncSettings.Default.StormHeals, Is.EqualTo(4));
        Assert.That(DesyncSettings.Default.StormPauseMinutes, Is.EqualTo(60));
        var read = Read("[desync]\nstormHeals = 0\nstormMinutes = 10\nstormPauseMinutes = 720\n");
        Assert.That(read.Problem, Is.Null);
        Assert.That((read.Tables.Desync.StormHeals, read.Tables.Desync.StormMinutes, read.Tables.Desync.StormPauseMinutes),
            Is.EqualTo((0, 10, 720)));
    }

    [TestCase("stormHeals", 21)]
    [TestCase("stormHeals", -1)]
    [TestCase("stormPauseMinutes", 4)]
    [TestCase("stormPauseMinutes", 721)]
    public void TheStormKeysOutOfRange_AreAProblem(string key, int value)
    {
        var read = Read($"[desync]\n{key} = {value}\n");
        Assert.That((read.Problem!.Kind, read.Problem.Key), Is.EqualTo((SettingsProblemKind.OutOfRange, key)));
    }

    [Test]
    public void ATypoOfAStormKey_IsAnUnknownKey()
    {
        var read = Read("[desync]\nstormHeal = 4\n");
        Assert.That(read.Problem!.Kind, Is.EqualTo(SettingsProblemKind.UnknownKey));
    }

    [Test]
    public void StormMinutes_DefaultsToThirty_AndIsRead()
    {
        Assert.That(DesyncSettings.Default.StormMinutes, Is.EqualTo(30));
        Assert.That(Read("[desync]\nstormMinutes = 45\n").Tables.Desync.StormMinutes, Is.EqualTo(45));
    }

    [TestCase(4)]
    [TestCase(241)]
    public void StormMinutesOutOfRange_IsAProblem(int value)
    {
        var read = Read($"[desync]\nstormMinutes = {value}\n");
        Assert.That((read.Problem!.Kind, read.Problem.Key), Is.EqualTo((SettingsProblemKind.OutOfRange, "stormMinutes")));
    }

    [Test]
    public void UnknownKey_IsAProblem()
    {
        var read = Read("[desync]\nhealing = true\n");
        Assert.That(read.Problem, Is.Not.Null);
        Assert.That(read.Problem!.Kind, Is.EqualTo(SettingsProblemKind.UnknownKey));
    }

    [Test]
    public void OfServer_ReadsTheServersSettings()
    {
        var server = TestServers.Standalone();
        Assert.That(DesyncSettings.Of(server), Is.SameAs(DesyncSettings.Default));

        var custom = new DesyncSettings { Heal = false };
        server.standaloneSettings = new StandaloneSettings { Desync = custom };
        Assert.That(DesyncSettings.Of(server), Is.SameAs(custom));
    }

    [Test]
    public void TheExampleFile_ParsesAndHoldsTheDefaultsOfAllFiveKeys()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "deploy", "settings.example.toml")))
            dir = Path.GetDirectoryName(dir);
        Assert.That(dir, Is.Not.Null);

        var read = Read(File.ReadAllText(Path.Combine(dir!, "deploy", "settings.example.toml")));

        Assert.That(read.Problem, Is.Null);
        var d = read.Tables.Desync;
        Assert.That((d.Heal, d.HealsPerHour, d.StormHeals, d.StormMinutes, d.StormPauseMinutes), Is.EqualTo((true, 3, 4, 30, 60)));
    }
}

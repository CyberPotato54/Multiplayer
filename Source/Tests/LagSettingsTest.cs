using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class LagSettingsTest
{
    private static SettingsRead Read(string toml) => SettingsFile.Read(toml);

    private const string AllKeys =
        "gameName = \"T\"\n[lag]\npauseBehindTicks = 120\nmaxSlowdownPercent = 50\nmaxFrameTimePercent = 150\n" +
        "waitSeconds = 20\ncatchUpTicks = 40\n[offline]\nholdMaps = true\nreassertSeconds = 0\n" +
        "maxMapsPerFaction = 2\nmapSpeed = \"Owners\"\n";

    [Test]
    public void MissingTables_GiveDefaultItself()
    {
        var read = Read("gameName = \"T\"\n");
        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.Lag, Is.SameAs(LagSettings.Default));
        Assert.That(LagSettings.Default.Limits, Is.EqualTo(LagLimits.Default));
    }

    [Test]
    public void EveryKey_IsRead()
    {
        var read = Read(AllKeys);
        Assert.That(read.Problem, Is.Null);
        var s = read.Tables.Lag;
        Assert.That(s.PauseBehindTicks, Is.EqualTo(120));
        Assert.That(s.MaxSlowdownPercent, Is.EqualTo(50));
        Assert.That(s.MaxFrameTimePercent, Is.EqualTo(150));
        Assert.That(s.WaitSeconds, Is.EqualTo(20));
        Assert.That(s.CatchUpTicks, Is.EqualTo(40));
        Assert.That(s.HoldMaps, Is.True);
        Assert.That(s.ReassertSeconds, Is.EqualTo(0));
        Assert.That(s.MaxMapsPerFaction, Is.EqualTo(2));
        Assert.That(s.MapSpeed, Is.EqualTo(MapSpeedRule.Owners));
        Assert.That(s.Limits, Is.EqualTo(new LagLimits(120, 0.5f, 1.5f)));
    }

    [Test]
    public void OnlyOneTable_GivesDefaultsForTheOther()
    {
        var read = Read("[offline]\nholdMaps = true\n");
        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.Lag.HoldMaps, Is.True);
        Assert.That(read.Tables.Lag.PauseBehindTicks, Is.EqualTo(90));
    }

    [TestCase("lag", "pauseBehindTicks", 29)]
    [TestCase("lag", "pauseBehindTicks", 3601)]
    [TestCase("lag", "maxSlowdownPercent", -1)]
    [TestCase("lag", "maxSlowdownPercent", 201)]
    [TestCase("lag", "maxFrameTimePercent", 99)]
    [TestCase("lag", "maxFrameTimePercent", 401)]
    [TestCase("lag", "waitSeconds", -1)]
    [TestCase("lag", "waitSeconds", 3601)]
    [TestCase("lag", "catchUpTicks", 4)]
    [TestCase("lag", "catchUpTicks", 601)]
    [TestCase("offline", "reassertSeconds", -1)]
    [TestCase("offline", "reassertSeconds", 3601)]
    [TestCase("offline", "maxMapsPerFaction", 0)]
    [TestCase("offline", "maxMapsPerFaction", 33)]
    public void OutOfRange_NamesTableAndKey(string table, string key, int value)
    {
        var read = Read($"gameName = \"T\"\n[{table}]\n{key} = {value}\n");
        Assert.That(read.Problem, Is.Not.Null);
        Assert.That(read.Problem!.Render(), Is.EqualTo($"settings.toml, {table}.{key}: out of range"));
    }

    [Test]
    public void CatchUpTicks_NotBelowPause_IsOutOfRange()
    {
        var read = Read("[lag]\npauseBehindTicks = 60\ncatchUpTicks = 60\n");
        Assert.That(read.Problem, Is.Not.Null);
        Assert.That(read.Problem!.Render(), Is.EqualTo("settings.toml, lag.catchUpTicks: out of range"));
    }

    [Test]
    public void UnknownKey_NamesTableAndLine_NotTheKey()
    {
        var read = Read("gameName = \"T\"\n[offline]\nholdMaps = true\nnosuch = 1\n");
        Assert.That(read.Problem, Is.Not.Null);
        var text = read.Problem!.Render();
        Assert.That(text, Is.EqualTo("settings.toml, line 4, offline: unknown key"));
        Assert.That(text, Does.Not.Contain("nosuch"));
    }

    [TestCase("owners", MapSpeedRule.Owners)]
    [TestCase("OWNERS", MapSpeedRule.Owners)]
    [TestCase("Everyone", MapSpeedRule.Everyone)]
    public void MapSpeed_AnyLetterCase(string text, MapSpeedRule expected)
    {
        var read = Read($"[offline]\nmapSpeed = \"{text}\"\n");
        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.Lag.MapSpeed, Is.EqualTo(expected));
    }

    [Test]
    public void MapSpeed_UnknownValue_IsNotAllowed()
    {
        var read = Read("[offline]\nmapSpeed = \"Some\"\n");
        Assert.That(read.Problem, Is.Not.Null);
        Assert.That((read.Problem!.Kind, read.Problem.Key),
            Is.EqualTo((SettingsProblemKind.ValueNotAllowed, "mapSpeed")));
    }

    [Test]
    public void HoldMaps_WrongType()
    {
        var read = Read("[offline]\nholdMaps = 1\n");
        Assert.That(read.Problem, Is.Not.Null);
        Assert.That(read.Problem!.Kind, Is.EqualTo(SettingsProblemKind.WrongType));
    }
}

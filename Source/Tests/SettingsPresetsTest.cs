using Multiplayer.Common;
using Multiplayer.Common.Util;

namespace Tests;

[TestFixture]
public class SettingsPresetsTest
{
    private static SettingsRead Ok(string toml)
    {
        var read = SettingsFile.Read(toml);
        Assert.That(read.Problem, Is.Null);
        return read;
    }

    private static string Problem(string toml)
    {
        var read = SettingsFile.Read(toml);
        Assert.That(read.Problem, Is.Not.Null);
        return read.Problem!.Render();
    }

    [Test]
    public void Names_AreCoopAndDropin_AndNothingElse()
    {
        Assert.That(SettingsPresets.Names, Is.EqualTo(new[] { "coop", "dropin" }));
    }

    [Test]
    public void NoPreset_ChangesNothing()
    {
        var read = Ok("gameName = \"Example Rim\"\n");

        Assert.That(read.Tables.Lag.WaitSeconds, Is.EqualTo(0));
        Assert.That(read.Tables.Lag.HoldMaps, Is.False);
        Assert.That(read.Flat.asyncTime, Is.EqualTo(new ServerSettings().asyncTime));
        Assert.That(read.Flat.preset, Is.EqualTo(""));
    }

    [Test]
    public void Dropin_SuppliesTheKeysTheFileLacks()
    {
        var read = Ok("preset = \"dropin\"\n");

        Assert.That(read.Flat.preset, Is.EqualTo("dropin"));
        Assert.That(read.Flat.asyncTime, Is.True);
        Assert.That(read.Flat.multifaction, Is.True);
        Assert.That(read.Flat.pauseOnJoin, Is.False);
        Assert.That(read.Flat.timeControl, Is.EqualTo(TimeControl.EveryoneControls));
        Assert.That(read.Tables.Lag.WaitSeconds, Is.EqualTo(20));
        Assert.That(read.Tables.Lag.HoldMaps, Is.True);
        Assert.That(read.Tables.Lag.MapSpeed, Is.EqualTo(MapSpeedRule.Owners));
    }

    [Test]
    public void Dropin_NeverOverridesAKeyTheFileSets()
    {
        var read = Ok("preset = \"dropin\"\nasyncTime = false\n[lag]\nwaitSeconds = 0\n[offline]\nholdMaps = false\n");

        Assert.That(read.Flat.asyncTime, Is.False);
        Assert.That(read.Tables.Lag.WaitSeconds, Is.EqualTo(0));
        Assert.That(read.Tables.Lag.HoldMaps, Is.False);
        Assert.That(read.Flat.multifaction, Is.True);
        Assert.That(read.Flat.pauseOnJoin, Is.False);
        Assert.That(read.Tables.Lag.MapSpeed, Is.EqualTo(MapSpeedRule.Owners));
    }

    [Test]
    public void AKeySetToTheTypesDefault_KeepsTheFilesValueOverThePreset()
    {
        var read = Ok("preset = \"dropin\"\npauseOnJoin = true\n[lag]\nwaitSeconds = 0\n[offline]\nmapSpeed = \"Everyone\"\n");

        Assert.That(read.Flat.pauseOnJoin, Is.True);
        Assert.That(read.Tables.Lag.WaitSeconds, Is.EqualTo(0));
        Assert.That(read.Tables.Lag.MapSpeed, Is.EqualTo(MapSpeedRule.Everyone));
        Assert.That(read.Tables.Lag.HoldMaps, Is.True);
    }

    [Test]
    public void Coop_WritesTheExplicitDefaults()
    {
        var read = Ok("preset = \"coop\"\n");

        Assert.That(read.Flat.asyncTime, Is.False);
        Assert.That(read.Flat.multifaction, Is.False);
        Assert.That(read.Flat.pauseOnJoin, Is.True);
        Assert.That(read.Tables.Lag.WaitSeconds, Is.EqualTo(0));
        Assert.That(read.Tables.Lag.HoldMaps, Is.False);
        Assert.That(read.Tables.Lag.MapSpeed, Is.EqualTo(MapSpeedRule.Everyone));
    }

    [Test]
    public void AnUnknownPreset_IsAValueNotAllowedProblem()
    {
        var text = Problem("preset = \"rivals\"\n");

        Assert.That(text, Is.EqualTo("settings.toml, preset: value not allowed"));
        Assert.That(text, Does.Not.Contain("rivals"));
    }

    [Test]
    public void ANonStringPreset_IsAWrongTypeProblem()
    {
        Assert.That(Problem("preset = 3\n"), Is.EqualTo("settings.toml, preset: wrong type"));
    }

    [Test]
    public void PresetNames_AreCaseSensitive_Lowercase()
    {
        Assert.That(Problem("preset = \"DropIn\"\n"), Does.Contain("preset").And.Contain("value not allowed"));
    }

    [Test]
    public void AFileWithATableThePresetNeeds_KeepsItsOtherKeys()
    {
        var read = Ok("preset = \"dropin\"\n[lag]\npauseBehindTicks = 60\n");

        Assert.That(read.Tables.Lag.PauseBehindTicks, Is.EqualTo(60));
        Assert.That(read.Tables.Lag.WaitSeconds, Is.EqualTo(20));
    }

    [Test]
    public void AFileWithAWrongTypedPresetTable_IsLeftAlone()
    {
        var text = Problem("preset = \"dropin\"\nlag = 5\n");

        Assert.That(text, Is.EqualTo("settings.toml, lag: wrong type"));
    }

    [Test]
    public void Preset_IsKnownToTheReader_AnEmptyOneReadsClean()
    {
        var read = Ok("preset = \"\"\n");

        Assert.That(read.Flat.preset, Is.EqualTo(""));
    }

    [Test]
    public void ApplyFlat_SetsTheFieldsOfTheSettingsObject()
    {
        var settings = new ServerSettings { timeControl = TimeControl.HostOnly };

        SettingsPresets.ApplyFlat(settings, "dropin");

        Assert.That(settings.preset, Is.EqualTo("dropin"));
        Assert.That(settings.asyncTime, Is.True);
        Assert.That(settings.multifaction, Is.True);
        Assert.That(settings.pauseOnJoin, Is.False);
        Assert.That(settings.timeControl, Is.EqualTo(TimeControl.EveryoneControls));

        SettingsPresets.ApplyFlat(settings, "");

        Assert.That(settings.preset, Is.EqualTo(""));
        Assert.That(settings.asyncTime, Is.True);
        Assert.That(settings.pauseOnJoin, Is.False);
    }

    [Test]
    public void ASerializedPreset_ReadsBack()
    {
        var text = TomlSettings.Serialize(new ServerSettings { preset = "dropin" });

        Assert.That(SettingsFile.Read(text).Flat.preset, Is.EqualTo("dropin"));
    }
}

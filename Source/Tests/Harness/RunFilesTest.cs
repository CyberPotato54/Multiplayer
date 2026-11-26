using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Common.Util;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class RunFilesTest
{
    private const string D = "/run/a";
    private const string P = "/run/a/harness/plan.txt";

    private const string ModsConfigLiteral =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
        "<ModsConfigData>\r\n" +
        "  <version>1.6.4871 rev590</version>\r\n" +
        "  <activeMods>\r\n" +
        "    <li>zetrith.prepatcher</li>\r\n" +
        "    <li>brrainz.harmony</li>\r\n" +
        "    <li>ludeon.rimworld</li>\r\n" +
        "    <li>ludeon.rimworld.royalty</li>\r\n" +
        "    <li>ludeon.rimworld.ideology</li>\r\n" +
        "    <li>ludeon.rimworld.biotech</li>\r\n" +
        "    <li>ludeon.rimworld.anomaly</li>\r\n" +
        "    <li>ludeon.rimworld.odyssey</li>\r\n" +
        "    <li>lordrevan.multiplayer</li>\r\n" +
        "  </activeMods>\r\n" +
        "  <knownExpansions>\r\n" +
        "    <li>ludeon.rimworld</li>\r\n" +
        "    <li>ludeon.rimworld.royalty</li>\r\n" +
        "    <li>ludeon.rimworld.ideology</li>\r\n" +
        "    <li>ludeon.rimworld.biotech</li>\r\n" +
        "    <li>ludeon.rimworld.anomaly</li>\r\n" +
        "    <li>ludeon.rimworld.odyssey</li>\r\n" +
        "  </knownExpansions>\r\n" +
        "</ModsConfigData>\r\n";

    private const string ModSettingsLiteral =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
        "<SettingsBlock>\r\n" +
        "  <ModSettings Class=\"Multiplayer.Client.MpSettings\">\r\n" +
        "    <autoReconnect>False</autoReconnect>\r\n" +
        "    <autoResync>False</autoResync>\r\n" +
        "    <saveOnQuit>Never</saveOnQuit>\r\n" +
        "  </ModSettings>\r\n" +
        "</SettingsBlock>\r\n";

    private static string PrefsTemplatePath => Path.Combine(AppContext.BaseDirectory, "Prefs.windowed.xml");

    [Test]
    public void Launch_Batch_IsTheG16Line()
    {
        var spec = new InstanceSpec("a", D, "HarnessA", "127.0.0.1:30512", P, LaunchMode.Batch);

        new LaunchProfile("1.6.4871 rev590", "x").Arguments(spec).Should().Equal(
            "-batchmode", "-nographics", $"-savedatafolder={D}", "-logFile", Path.Combine(D, "Player.log"),
            "-username=HarnessA", "-connect=127.0.0.1:30512", $"-mpharness={P}");
    }

    [Test]
    public void Launch_Windowed_DropsTheBatchArguments()
    {
        var spec = new InstanceSpec("a", D, "HarnessA", "127.0.0.1:30512", P, LaunchMode.Windowed);

        new LaunchProfile("v", "x").Arguments(spec).Should().Equal(
            $"-savedatafolder={D}", "-logFile", Path.Combine(D, "Player.log"),
            "-username=HarnessA", "-connect=127.0.0.1:30512", $"-mpharness={P}");
    }

    [Test]
    public void Launch_WithoutConnect_AndWithExtraArguments()
    {
        var spec = new InstanceSpec("b", D, "HarnessB", null, P, LaunchMode.Batch, new[] { "-x", "-y=1" });

        var args = new LaunchProfile("v", "x").Arguments(spec);

        args.Should().NotContain(a => a.StartsWith("-connect"));
        args.Should().EndWith(new[] { $"-mpharness={P}", "-x", "-y=1" });
    }

    [Test]
    public void Launch_For_PointsAtTheGameCopyExecutable()
    {
        var layout = new RunLayout("/r");

        var profile = LaunchProfile.For(layout, "1.6.4871", "1.6.4871 rev590\r\n");

        profile.GameVersion.Should().Be("1.6.4871 rev590");
        profile.Executable.Should().Be(Path.Combine("/r", "game", "1.6.4871", "RimWorldWin64.exe"));
    }

    [Test]
    public void ModsConfig_IsTheProbesFile()
    {
        InstanceTemplate.ModsConfigXml("1.6.4871 rev590").Should().Be(ModsConfigLiteral);
    }

    [Test]
    public void Write_Batch_WritesModsConfigAndModSettings()
    {
        WithTempDir(dir =>
        {
            InstanceTemplate.Write(dir, "1.6.4871 rev590\r\n", LaunchMode.Batch, PrefsTemplatePath);

            var config = Path.Combine(dir, "Config");
            Directory.GetFiles(config).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)
                .Should().Equal("Mod_Multiplayer_Multiplayer.xml", "ModsConfig.xml");
            var modsConfig = File.ReadAllBytes(Path.Combine(config, "ModsConfig.xml"));
            var settings = File.ReadAllBytes(Path.Combine(config, "Mod_Multiplayer_Multiplayer.xml"));
            Encoding.UTF8.GetString(modsConfig).Should().Be(ModsConfigLiteral);
            Encoding.UTF8.GetString(settings).Should().Be(ModSettingsLiteral);
            modsConfig.Take(3).Should().NotEqual(new byte[] { 0xEF, 0xBB, 0xBF });
            settings.Take(3).Should().NotEqual(new byte[] { 0xEF, 0xBB, 0xBF });
        });
    }

    [Test]
    public void Write_Windowed_CopiesThePrefsTemplate()
    {
        WithTempDir(dir =>
        {
            InstanceTemplate.Write(dir, "1.6.4871 rev590", LaunchMode.Windowed, PrefsTemplatePath);

            var config = Path.Combine(dir, "Config");
            File.ReadAllBytes(Path.Combine(config, "Prefs.xml")).Should().Equal(File.ReadAllBytes(PrefsTemplatePath));
            File.Exists(Path.Combine(config, "ModsConfig.xml")).Should().BeTrue();
            File.Exists(Path.Combine(config, "Mod_Multiplayer_Multiplayer.xml")).Should().BeTrue();
        });
    }

    [Test]
    public void ModSettings_PinAutoReconnectAndResyncOff()
    {
        var doc = XDocument.Parse(InstanceTemplate.ModSettingsXml());

        var block = doc.Descendants("ModSettings").Single();
        block.Attribute("Class")!.Value.Should().Be("Multiplayer.Client.MpSettings");
        block.Element("autoReconnect")!.Value.Should().Be("False");
        block.Element("autoResync")!.Value.Should().Be("False");
        block.Element("saveOnQuit")!.Value.Should().Be("Never");
        block.Element("username").Should().BeNull();
    }

    [Test]
    public void ModSettings_DefaultIsNever()
    {
        InstanceTemplate.ModSettingsXml().Should().Contain("<saveOnQuit>Never</saveOnQuit>");
    }

    [Test]
    public void ModSettings_WhenLast()
    {
        var xml = InstanceTemplate.ModSettingsXml("WhenLast");

        xml.Should().Contain("<saveOnQuit>WhenLast</saveOnQuit>");
        var block = XDocument.Parse(xml).Descendants("ModSettings").Single();
        block.Attribute("Class")!.Value.Should().Be("Multiplayer.Client.MpSettings");
        block.Element("autoReconnect")!.Value.Should().Be("False");
        block.Element("autoResync")!.Value.Should().Be("False");
        block.Element("username").Should().BeNull();
    }

    [Test]
    public void PrefsTemplate_IsWindowedQuietAndWithoutDevMode()
    {
        var prefs = XDocument.Load(PrefsTemplatePath).Root!;

        prefs.Element("screenWidth")!.Value.Should().Be("1024");
        prefs.Element("screenHeight")!.Value.Should().Be("768");
        prefs.Element("fullscreen")!.Value.Should().Be("False");
        prefs.Element("volumeMaster")!.Value.Should().Be("0");
        prefs.Element("devMode")!.Value.Should().Be("False");
        prefs.Element("runInBackground")!.Value.Should().Be("True");
    }

    [Test]
    public void ServerSettings_AreReadBackByTheServer()
    {
        var read = TomlSettings.Parse(ServerSettingsWriter.Toml(
            new ServerSettingsSpec(30512, false, false, StandaloneDesyncCheck.Report)));
        var defaults = new ServerSettings();

        read.gameName.Should().Be("Harness");
        read.direct.Should().BeTrue();
        read.directAddress.Should().Be("127.0.0.1:30512");
        read.lan.Should().BeFalse();
        read.hasPassword.Should().BeFalse();
        read.multifaction.Should().BeFalse();
        read.asyncTime.Should().BeFalse();
        read.debugMode.Should().BeFalse();
        read.pauseOnJoin.Should().BeFalse();
        read.autosaveInterval.Should().Be(0f);
        read.autosaveUnit.Should().Be(AutosaveUnit.Days);
        read.standaloneDesyncCheck.Should().Be(StandaloneDesyncCheck.Report);
        read.devModeScope.Should().Be(defaults.devModeScope);
        read.pauseOnLetter.Should().Be(defaults.pauseOnLetter);
        read.autoJoinPoint.Should().Be(defaults.autoJoinPoint);
        read.maxPlayers.Should().Be(defaults.maxPlayers);
        read.pauseOnDesync.Should().Be(defaults.pauseOnDesync);
    }

    [Test]
    public void ServerSettings_Autosave_AndPassword()
    {
        var read = TomlSettings.Parse(ServerSettingsWriter.Toml(new ServerSettingsSpec(30513, true, true,
            StandaloneDesyncCheck.Log, 1f, AutosaveUnit.Minutes, "harness")));

        read.autosaveInterval.Should().Be(1f);
        read.autosaveUnit.Should().Be(AutosaveUnit.Minutes);
        read.hasPassword.Should().BeTrue();
        read.password.Should().Be("harness");
        read.multifaction.Should().BeTrue();
        read.asyncTime.Should().BeTrue();
        read.standaloneDesyncCheck.Should().Be(StandaloneDesyncCheck.Log);
    }

    [Test]
    public void ServerSettings_AllowUnsafeActions_WrittenOnlyWhenAsked()
    {
        var on = ServerSettingsWriter.Toml(new ServerSettingsSpec(30514, true, true, StandaloneDesyncCheck.Log,
            AllowUnsafeActions: true));
        var off = ServerSettingsWriter.Toml(new ServerSettingsSpec(30514, true, true, StandaloneDesyncCheck.Log));

        on.Should().Contain("allowUnsafeActions = true\n");
        TomlSettings.Parse(on).allowUnsafeActions.Should().BeTrue();
        off.Should().NotContain("allowUnsafeActions");
        TomlSettings.Parse(off).allowUnsafeActions.Should().BeFalse();
    }

    private static void WithTempDir(Action<string> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "mp-harness-test-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            body(dir);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}

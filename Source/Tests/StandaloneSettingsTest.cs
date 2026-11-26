using Multiplayer.Common;
using Multiplayer.Common.Util;

namespace Tests;

[TestFixture]
public class StandaloneSettingsTest
{
    [TearDown]
    public void TearDown()
    {
        MultiplayerServer.instance = null;
    }

    [Test]
    public void FlatKeysOnly_GiveNoProblemAndDefaultTables()
    {
        var read = SettingsFile.Read("gameName = \"T\"\nmaxPlayers = 4\n");

        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Flat.gameName, Is.EqualTo("T"));
        Assert.That(read.Flat.maxPlayers, Is.EqualTo(4));
        Assert.That(read.Tables.Identity, Is.SameAs(IdentitySettings.Default));
        Assert.That(read.Tables.History, Is.SameAs(HistorySettings.Default));
        Assert.That(read.Tables.Ops, Is.SameAs(OpsSettings.Default));
        Assert.That(read.Tables.Lag, Is.SameAs(LagSettings.Default));
    }

    [Test]
    public void ExampleFile_HasNoProblem()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "deploy", "settings.example.toml")))
            dir = Path.GetDirectoryName(dir);
        Assert.That(dir, Is.Not.Null);

        var read = SettingsFile.Read(File.ReadAllText(Path.Combine(dir!, "deploy", "settings.example.toml")));

        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Flat.autosaveUnit, Is.EqualTo(AutosaveUnit.Days));
    }

    [Test]
    public void UnclaimedTable_IsAProblemWithItsLine()
    {
        var read = SettingsFile.Read("gameName = \"T\"\n\n[extras]\nx = 1\n");

        Assert.That(read.Problem, Is.Not.Null);
        Assert.That(read.Problem!.Kind, Is.EqualTo(SettingsProblemKind.UnknownTable));
        Assert.That(read.Problem.Line, Is.EqualTo(3));
        Assert.That(read.Problem.Render(), Is.EqualTo("settings.toml, line 3: unknown table"));
    }

    [Test]
    public void SyntaxError_GivesDefaultsAndTheProblem()
    {
        var read = SettingsFile.Read("a = = 1");

        Assert.That(read.Problem!.Kind, Is.EqualTo(SettingsProblemKind.SyntaxError));
        Assert.That(read.Problem.Line, Is.EqualTo(1));
        Assert.That(read.Tables, Is.SameAs(StandaloneSettings.Default));
    }

    [Test]
    public void BadFlatValue_IsTheProblem()
    {
        var read = SettingsFile.Read("maxPlayers = \"x\"\n");

        Assert.That(read.Problem!.Kind, Is.EqualTo(SettingsProblemKind.WrongType));
        Assert.That(read.Problem.Key, Is.EqualTo("maxPlayers"));
        Assert.That(read.Tables, Is.SameAs(StandaloneSettings.Default));
    }

    [Test]
    public void Read_LanTrue_GivesTheSameAddressAsLoad()
    {
        using var dir = new TempDataDir();
        var text = "lan = true\n";
        var path = TestToml.Write(dir.Path, text);

        var fromRead = SettingsFile.Read(text).Flat.lanAddress;
        var fromLoad = TomlSettings.Load(path).lanAddress;

        Assert.That(fromRead, Is.Not.Empty);
        Assert.That(fromRead, Is.EqualTo(fromLoad));
    }

    [Test]
    public void Read_MatchesTomlSettingsLoad()
    {
        using var dir = new TempDataDir();
        var text = "gameName = \"G\"\nmaxPlayers = 5\nhasPassword = true\npassword = \"pw\"\n" +
                   "autosaveUnit = \"Days\"\nstandaloneDesyncCheck = \"Report\"\n";
        var path = TestToml.Write(dir.Path, text);

        var load = TomlSettings.Load(path);
        var read = SettingsFile.Read(text);

        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Flat.gameName, Is.EqualTo(load.gameName));
        Assert.That(read.Flat.maxPlayers, Is.EqualTo(load.maxPlayers));
        Assert.That(read.Flat.hasPassword, Is.EqualTo(load.hasPassword));
        Assert.That(read.Flat.password, Is.EqualTo(load.password));
        Assert.That(read.Flat.autosaveUnit, Is.EqualTo(load.autosaveUnit));
        Assert.That(read.Flat.standaloneDesyncCheck, Is.EqualTo(load.standaloneDesyncCheck));
    }

    [Test]
    public void Read_HasNoSideEffect()
    {
        var server = TestServers.Standalone();
        var before = server.standaloneSettings;

        SettingsFile.Read("gameName = \"T\"\n");

        Assert.That(server.standaloneSettings, Is.SameAs(before));
    }

    [Test]
    public void Server_StartsWithDefaultSettings_AndTheFieldIsReplacedAsAWhole()
    {
        var standalone = TestServers.Standalone();
        Assert.That(standalone.standaloneSettings, Is.SameAs(StandaloneSettings.Default));

        var hosted = TestServers.Hosted("h");
        Assert.That(hosted.standaloneSettings, Is.SameAs(StandaloneSettings.Default));

        var replacement = new StandaloneSettings();
        hosted.standaloneSettings = replacement;
        Assert.That(hosted.standaloneSettings, Is.SameAs(replacement));
    }
}

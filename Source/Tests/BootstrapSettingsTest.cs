using Multiplayer.Common;
using Multiplayer.Common.Util;

namespace Tests;

public class BootstrapSettingsTest
{
    [Test]
    public void SharedTomlSerializerIncludesJoinCriticalFields()
    {
        var settings = new ServerSettings
        {
            gameName = "Bootstrap Test",
            lanAddress = "192.168.1.15",
            direct = true,
            lan = true,
        };

        var toml = TomlSettings.Serialize(settings);

        Assert.That(toml, Does.Contain("gameName = \"Bootstrap Test\""));
        Assert.That(toml, Does.Contain("lanAddress = \"192.168.1.15\""));
    }

    private string? tempDir;

    [TearDown]
    public void TearDown()
    {
        if (tempDir != null && Directory.Exists(tempDir))
            Directory.Delete(tempDir, true);
        tempDir = null;
    }

    [Test]
    public void TryWriteSettings_RefusesWhenSettingsExist()
    {
        var dir = tempDir = Directory.CreateTempSubdirectory("mp-bootstrap-").FullName;
        var path = Path.Combine(dir, "settings.toml");
        File.WriteAllText(path, "hasPassword = true\n");

        var written = ServerBootstrapState.TryWriteSettings(path, new ServerSettings { hasPassword = false });

        Assert.That(written, Is.False);
        Assert.That(File.ReadAllText(path), Is.EqualTo("hasPassword = true\n"));
        Assert.That(File.Exists(path + ".tmp"), Is.False);
    }

    [Test]
    public void TryWriteSettings_WritesWhenMissing()
    {
        var dir = tempDir = Directory.CreateTempSubdirectory("mp-bootstrap-").FullName;
        var path = Path.Combine(dir, "settings.toml");

        var written = ServerBootstrapState.TryWriteSettings(path, new ServerSettings { gameName = "Bootstrap Test" });

        Assert.That(written, Is.True);
        Assert.That(File.ReadAllText(path), Does.Contain("gameName = \"Bootstrap Test\""));
    }

    // Final sweep L-9: the uploaded settings.toml holds the server password and the webhook URL.
    [Test]
    public void TryWriteSettings_RestrictsTheFileToItsOwner()
    {
        var dir = tempDir = Directory.CreateTempSubdirectory("mp-bootstrap-").FullName;
        var path = Path.Combine(dir, "settings.toml");
        var restricted = new List<string>();
        var old = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = p =>
        {
            restricted.Add(p);
            Multiplayer.Server.Modules.ServerFileMode.RestrictToOwner(p);
        };
        try
        {
            Assert.That(ServerBootstrapState.TryWriteSettings(path, new ServerSettings { password = "pw" }), Is.True);
        }
        finally
        {
            AtomicFile.RestrictToOwner = old;
        }

        Assert.That(restricted, Has.Count.EqualTo(1));
        Assert.That(restricted[0], Does.StartWith(path));
        Assert.That(Directory.GetFiles(dir).Select(Path.GetFileName), Is.EqualTo(new[] { "settings.toml" }));
        if (!OperatingSystem.IsWindows())
            Assert.That(File.GetUnixFileMode(path), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void StandaloneDesyncCheck_ReadsFromTomlWithLogAsDefault()
    {
        var dir = tempDir = Directory.CreateTempSubdirectory("mp-settings-").FullName;
        var withKey = Path.Combine(dir, "a.toml");
        var withoutKey = Path.Combine(dir, "b.toml");
        File.WriteAllText(withKey, "standaloneDesyncCheck = \"Report\"\n");
        File.WriteAllText(withoutKey, "gameName = \"x\"\n");

        Assert.That(TomlSettings.Load(withKey).standaloneDesyncCheck, Is.EqualTo(StandaloneDesyncCheck.Report));
        Assert.That(TomlSettings.Load(withoutKey).standaloneDesyncCheck, Is.EqualTo(StandaloneDesyncCheck.Log));
        Assert.That(TomlSettings.Serialize(new ServerSettings()), Does.Contain("standaloneDesyncCheck = \"Log\""));
    }

    [Test]
    public void AllowUnsafeActions_ReadsFromTomlWithFalseAsDefault()
    {
        var dir = tempDir = Directory.CreateTempSubdirectory("mp-settings-").FullName;
        var withKey = Path.Combine(dir, "a.toml");
        var withoutKey = Path.Combine(dir, "b.toml");
        File.WriteAllText(withKey, "allowUnsafeActions = true\n");
        File.WriteAllText(withoutKey, "gameName = \"x\"\n");

        Assert.That(TomlSettings.Load(withKey).allowUnsafeActions, Is.True);
        Assert.That(TomlSettings.Load(withoutKey).allowUnsafeActions, Is.False);
        Assert.That(TomlSettings.Serialize(new ServerSettings()), Does.Contain("allowUnsafeActions = false"));
    }

    private ServerSettings LoadToml(string text)
    {
        var dir = tempDir = Directory.CreateTempSubdirectory("mp-settings-").FullName;
        var path = Path.Combine(dir, "s.toml");
        File.WriteAllText(path, text);
        return TomlSettings.Load(path);
    }

    [Test]
    public void EnumKeys_AreCaseInsensitive()
    {
        var settings = LoadToml("standaloneDesyncCheck = \"report\"\ndevModeScope = \"hostonly\"\n");

        Assert.That(settings.standaloneDesyncCheck, Is.EqualTo(StandaloneDesyncCheck.Report));
        Assert.That(settings.devModeScope, Is.EqualTo(DevModeScope.HostOnly));
    }

    [Test]
    public void EnumKeys_RefuseUnknownNamesAndNumbers()
    {
        var typo = Assert.Throws<FormatException>(() => LoadToml("standaloneDesyncCheck = \"Lgo\"\n"))!;
        Assert.That(typo.Message, Does.Contain("standaloneDesyncCheck").And.Contain("value not allowed")
            .And.Not.Contain("Lgo"));

        var number = Assert.Throws<FormatException>(() => LoadToml("standaloneDesyncCheck = \"1\"\n"))!;
        Assert.That(number.Message, Does.Contain("standaloneDesyncCheck"));
        Assert.Throws<FormatException>(() => LoadToml("standaloneDesyncCheck = \"5\"\n"));
        Assert.Throws<FormatException>(() => LoadToml("autosaveUnit = 1\n"));
    }

    [Test]
    public void FlagsEnumKey_StillLoadsItsOwnOutput()
    {
        var text = TomlSettings.Serialize(new ServerSettings { autoJoinPoint = AutoJoinPointFlags.Join | AutoJoinPointFlags.Desync });

        Assert.That(LoadToml(text).autoJoinPoint, Is.EqualTo(AutoJoinPointFlags.Join | AutoJoinPointFlags.Desync));
    }

    [Test]
    public void ExampleSettings_StillLoad()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "deploy", "settings.example.toml")))
            dir = Path.GetDirectoryName(dir);
        Assert.That(dir, Is.Not.Null);

        var settings = TomlSettings.Load(Path.Combine(dir!, "deploy", "settings.example.toml"));

        Assert.That(settings.standaloneDesyncCheck, Is.EqualTo(StandaloneDesyncCheck.Log));
        Assert.That(settings.autosaveUnit, Is.EqualTo(AutosaveUnit.Days));
    }

    [Test]
    public void FlagsEnumKey_EveryCombinationIncludingNoneRoundTripsThroughSaveAndLoad()
    {
        for (var value = 0; value < 8; value++)
        {
            var path = Path.Combine(tempDir = Directory.CreateTempSubdirectory("mp-settings-").FullName, "s.toml");
            var flags = (AutoJoinPointFlags)value;

            TomlSettings.Save(new ServerSettings { autoJoinPoint = flags }, path);

            Assert.That(TomlSettings.Load(path).autoJoinPoint, Is.EqualTo(flags), $"value {value}");
            Directory.Delete(tempDir, true);
        }
    }
}

using System.Text;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Util;
using Tests.Fuzz;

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

    private const string MadeUpPassword = "made-up phrase 1";

    private static string VerifierText() => TestLogin.Verifier(MadeUpPassword).Format();

    [Test]
    public void Binder_CarriesTheVerifierAndNeverThePassword()
    {
        var verifier = VerifierText();
        var settings = new ServerSettings
        {
            gameName = "Made-up game", hasPassword = true, password = MadeUpPassword, passwordVerifier = verifier
        };

        var bytes = new ClientBootstrapSettingsPacket(settings).Serialize().data;
        var read = new ClientBootstrapSettingsPacket();
        read.Bind(new PacketReader(new ByteReader(bytes)));

        var arrived = read.settings!;
        Assert.That(IndexOf(bytes, Encoding.UTF8.GetBytes(MadeUpPassword)), Is.EqualTo(-1));
        Assert.That(arrived.passwordVerifier, Is.EqualTo(verifier));
        Assert.That(arrived.password, Is.EqualTo(""));
        Assert.That(arrived.hasPassword, Is.True);
        Assert.That(arrived.gameName, Is.EqualTo("Made-up game"));
    }

    [Test]
    public void Binder_RefusesAVerifierLongerThanAVerifierCanBe()
    {
        var w = new ByteWriter();
        new ClientBootstrapSettingsPacket(new ServerSettings
        {
            hasPassword = true, passwordVerifier = new string('a', ScramVerifier.MaxTextLength + 1)
        }).Bind(new LenientPacketWriter(w));

        var read = new ClientBootstrapSettingsPacket();
        Assert.Throws<ReaderException>(() => read.Bind(new PacketReader(new ByteReader(w.ToArray()))));
    }

    private static int IndexOf(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i + needle.Length <= haystack.Length; i++)
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle))
                return i;
        return -1;
    }

    // hasPassword, password, verifier ("valid" makes one)
    [TestCase(true, MadeUpPassword, "")]
    [TestCase(true, "", "")]
    [TestCase(true, "", "scram-sha256$nonsense")]
    [TestCase(true, MadeUpPassword, "valid")]
    [TestCase(false, MadeUpPassword, "")]
    [TestCase(false, MadeUpPassword, "valid")]
    public void TryWriteSettings_RefusesAPasswordWithoutAVerifier(bool hasPassword, string password, string verifier)
    {
        var dir = tempDir = Directory.CreateTempSubdirectory("mp-bootstrap-").FullName;
        var path = Path.Combine(dir, "settings.toml");
        var settings = new ServerSettings
        {
            hasPassword = hasPassword, password = password,
            passwordVerifier = verifier == "valid" ? VerifierText() : verifier
        };

        var e = Assert.Throws<FormatException>(() => ServerBootstrapState.TryWriteSettings(path, settings))!;

        Assert.That(e.Message, Is.EqualTo("the server password must arrive as a verifier"));
        Assert.That(Directory.GetFiles(dir), Is.Empty);
    }

    [Test]
    public void TryWriteSettings_RefusesABrokenVerifier_WithThePasswordOff()
    {
        var dir = tempDir = Directory.CreateTempSubdirectory("mp-bootstrap-").FullName;
        var path = Path.Combine(dir, "settings.toml");

        var e = Assert.Throws<FormatException>(() => ServerBootstrapState.TryWriteSettings(path,
            new ServerSettings { hasPassword = false, passwordVerifier = "scram-sha256$nonsense" }))!;

        Assert.That(e.Message, Is.EqualTo("settings.toml, passwordVerifier: verifier does not parse"));
        Assert.That(Directory.GetFiles(dir), Is.Empty);
    }

    [Test]
    public void TryWriteSettings_WritesPasswordVerifier()
    {
        var dir = tempDir = Directory.CreateTempSubdirectory("mp-bootstrap-").FullName;
        var path = Path.Combine(dir, "settings.toml");
        var verifier = VerifierText();

        var written = ServerBootstrapState.TryWriteSettings(path,
            new ServerSettings { hasPassword = true, passwordVerifier = verifier });

        Assert.That(written, Is.True);
        var text = File.ReadAllText(path);
        Assert.That(text, Does.Contain("passwordVerifier = \"scram-sha256$"));
        var read = SettingsFile.Read(text);
        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Flat.hasPassword, Is.True);
        Assert.That(read.Flat.password, Is.Empty);
        Assert.That(read.Flat.passwordVerifier, Is.EqualTo(verifier));
        Assert.That(ServerPasswordSetting.Check(read.Flat), Is.Null);
    }

    // Final sweep L-9: the uploaded settings.toml holds the server password's verifier and the webhook URL.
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
            Assert.That(ServerBootstrapState.TryWriteSettings(path,
                new ServerSettings { hasPassword = true, passwordVerifier = VerifierText() }), Is.True);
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

    // The first-run window opens by applying "dropin" to the copy of the remembered settings.
    [Test]
    public void ApplyFlat_DropIn_OnDefaultSettings_GivesTheCombinationTheWindowOpensWith()
    {
        var settings = new ServerSettings { pauseOnJoin = true, asyncTime = false, multifaction = false };

        SettingsPresets.ApplyFlat(settings, "dropin");

        Assert.That(settings.preset, Is.EqualTo("dropin"));
        Assert.That(settings.asyncTime, Is.True);
        Assert.That(settings.multifaction, Is.True);
        Assert.That(settings.pauseOnJoin, Is.False);
        Assert.That(settings.timeControl, Is.EqualTo(TimeControl.EveryoneControls));
    }

    // What a click-through server reads: the preset supplies the three keys that the file does not name.
    [Test]
    public void AFileWrittenFromTheDropInWindow_ReadsHoldsOnOwnersAndTwentySeconds()
    {
        var settings = new ServerSettings();
        SettingsPresets.ApplyFlat(settings, "dropin");
        var read = SettingsFile.Read(TomlSettings.Serialize(settings));

        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.Lag.HoldMaps, Is.True);
        Assert.That(read.Tables.Lag.MapSpeed, Is.EqualTo(MapSpeedRule.Owners));
        Assert.That(read.Tables.Lag.WaitSeconds, Is.EqualTo(20));
    }

    [Test]
    public void Binder_RoundTripsThePresetName()
    {
        var bytes = new ClientBootstrapSettingsPacket(new ServerSettings { preset = "dropin" }).Serialize().data;
        var read = new ClientBootstrapSettingsPacket();
        read.Bind(new PacketReader(new ByteReader(bytes)));

        Assert.That(read.settings!.preset, Is.EqualTo("dropin"));

        var w = new ByteWriter();
        new ClientBootstrapSettingsPacket(new ServerSettings { preset = new string('x', 17) })
            .Bind(new LenientPacketWriter(w));
        Assert.Throws<ReaderException>(() =>
            new ClientBootstrapSettingsPacket().Bind(new PacketReader(new ByteReader(w.ToArray()))));
    }

    [Test]
    public void TryWriteSettings_WritesThePreset_AndRefusesAnUnknownOne()
    {
        var dir = tempDir = Directory.CreateTempSubdirectory("mp-bootstrap-").FullName;
        var path = Path.Combine(dir, "settings.toml");

        Assert.That(ServerBootstrapState.TryWriteSettings(path, new ServerSettings { preset = "dropin" }), Is.True);
        Assert.That(SettingsFile.Read(File.ReadAllText(path)).Flat.preset, Is.EqualTo("dropin"));

        var other = Path.Combine(dir, "other.toml");
        var e = Assert.Throws<FormatException>(() =>
            ServerBootstrapState.TryWriteSettings(other, new ServerSettings { preset = "x" }));
        Assert.That(e!.Message, Does.Not.Contain("\"x\""));
        Assert.That(File.Exists(other), Is.False);
        Assert.That(File.Exists(other + ".tmp"), Is.False);
    }
}

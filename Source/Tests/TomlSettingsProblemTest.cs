using Multiplayer.Common;
using Multiplayer.Common.Util;

namespace Tests;

[TestFixture]
public class TomlSettingsProblemTest
{
    [Test]
    public void TryParse_ValidText_HasNoProblem_AndTheSameSettingsAsParse()
    {
        var problem = TomlSettings.TryParse("gameName = \"T\"\nmaxPlayers = 3\n", out var settings);
        Assert.That(problem, Is.Null);
        Assert.That(settings.gameName, Is.EqualTo("T"));
        Assert.That(settings.maxPlayers, Is.EqualTo(3));
    }

    [Test]
    public void TryParse_BadEnum_NamesTheKeyAndNotTheValue()
    {
        var problem = TomlSettings.TryParse("standaloneDesyncCheck = \"Lgo\"\n", out _);
        Assert.That(problem, Is.Not.Null);
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.ValueNotAllowed));
        Assert.That(problem.Key, Is.EqualTo("standaloneDesyncCheck"));
        Assert.That(problem.Render(), Is.EqualTo("settings.toml, standaloneDesyncCheck: value not allowed"));
    }

    [Test]
    public void TryParse_EnumGivenANumber_IsValueNotAllowed()
    {
        var problem = TomlSettings.TryParse("autosaveUnit = 1\n", out _);
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.ValueNotAllowed));
    }

    [Test]
    public void TryParse_WrongType_NamesTheKey()
    {
        var problem = TomlSettings.TryParse("maxPlayers = \"abc\"\n", out _);
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.WrongType));
        Assert.That(problem.Key, Is.EqualTo("maxPlayers"));
    }

    [Test]
    public void TryParse_SyntaxError_HasItsLine()
    {
        var problem = TomlSettings.TryParse("gameName = \"T\"\nmaxPlayers = = 3\n", out _);
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.SyntaxError));
        Assert.That(problem.Line, Is.EqualTo(2));
    }

    [Test]
    public void TryParse_UnknownFlatKeyAndTable_AreIgnored()
    {
        Assert.That(TomlSettings.TryParse("colour = 1\n[extras]\nx = 1\n", out _), Is.Null);
    }

    [Test]
    public void TryParse_FileName_IsRendered()
    {
        Assert.That(TomlSettings.TryParse("maxPlayers = \"x\"", out _, "other.toml")!.Render(),
            Does.StartWith("other.toml"));
    }

    [Test]
    public void Parse_BadEnum_ThrowsAFormatExceptionWithoutTheValue()
    {
        var ex = Assert.Throws<FormatException>(() => TomlSettings.Parse("standaloneDesyncCheck = \"Lgo\"\n"),
            "exact type")!;
        Assert.That(ex.GetType(), Is.EqualTo(typeof(FormatException)));
        Assert.That(ex.Message, Is.EqualTo("settings.toml, standaloneDesyncCheck: value not allowed"));
        Assert.That(ex.Message, Does.Not.Contain("Lgo"));
    }

    [Test]
    public void Parse_SyntaxError_ThrowsAFormatException()
    {
        var ex = Assert.Throws<FormatException>(() => TomlSettings.Parse("a = 1\nb = = 2\n"))!;
        Assert.That(ex.GetType(), Is.EqualTo(typeof(FormatException)));
        Assert.That(ex.Message, Does.Contain("syntax error"));
    }

    [Test]
    public void TryParse_Lan_GivesTheSameAddressAsParse()
    {
        const string text = "lan = true\n";
        using var dir = new TempDataDir();
        var path = dir.File("settings.toml");
        File.WriteAllText(path, text);

        Assert.That(TomlSettings.TryParse(text, out var viaTry), Is.Null);
        var viaParse = TomlSettings.Parse(text);
        var viaLoad = TomlSettings.Load(path);

        Assert.That(viaTry.lanAddress, Is.Not.Empty);
        Assert.That(viaParse.lanAddress, Is.EqualTo(viaTry.lanAddress));
        Assert.That(viaLoad.lanAddress, Is.EqualTo(viaTry.lanAddress));

        // lan defaults to true, so the LAN step is skipped only when the text turns it off.
        var off = TomlSettings.Parse("lan = false" + Environment.NewLine + "lanAddress = \"10.9.9.9\"");
        Assert.That(off.lanAddress, Is.EqualTo("10.9.9.9"));
    }

    [Test]
    public void Parse_FlagsEnum_StillLoadsItsOwnOutput()
    {
        var flags = AutoJoinPointFlags.Join | AutoJoinPointFlags.Desync;
        var text = TomlSettings.Serialize(new ServerSettings { autoJoinPoint = flags });
        Assert.That(TomlSettings.Parse(text).autoJoinPoint, Is.EqualTo(flags));
    }
}

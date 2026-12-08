using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Util;

namespace Tests;

/// <summary>
/// The settings key <c>colonyDifficulty</c> (the mode a new world is created with) and its wire form: the toml reader, the
/// settings binder, the bootstrap rules block, the reloader's world keys, the first-run row and the copy into the game comp.
/// </summary>
[TestFixture]
public class ColonyDifficultySettingsTest
{
    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    // toml

    [Test]
    public void TheDefaultIsFreeAndTheKeyParses()
    {
        TomlSettings.Parse("").colonyDifficulty.Should().Be(ColonyDifficultyMode.Free);
        new ServerSettings().colonyDifficulty.Should().Be(ColonyDifficultyPolicy.DefaultMode);
        TomlSettings.Parse("colonyDifficulty = \"locked\"").colonyDifficulty.Should().Be(ColonyDifficultyMode.Locked);
        TomlSettings.Parse("colonyDifficulty = \"Free\"").colonyDifficulty.Should().Be(ColonyDifficultyMode.Free);
    }

    [Test]
    public void AnUnknownValueIsRefusedAsNotAllowed()
    {
        var problem = TomlSettings.TryParse("colonyDifficulty = \"strict\"", out var settings);
        problem.Should().NotBeNull();
        problem!.Key.Should().Be("colonyDifficulty");
        problem.Kind.Should().Be(SettingsProblemKind.ValueNotAllowed);
        settings.colonyDifficulty.Should().Be(ColonyDifficultyMode.Free);
        problem.Render().Should().NotContain("strict");
    }

    [Test]
    public void TheKeyRoundTripsThroughTheTomlSerializer()
    {
        var text = TomlSettings.Serialize(new ServerSettings { colonyDifficulty = ColonyDifficultyMode.Locked });
        text.Should().Contain("colonyDifficulty");
        TomlSettings.Parse(text).colonyDifficulty.Should().Be(ColonyDifficultyMode.Locked);
    }

    // settings binder

    [TestCase(ColonyDifficultyMode.Free)]
    [TestCase(ColonyDifficultyMode.Locked)]
    public void TheBinderCarriesTheMode(ColonyDifficultyMode mode)
    {
        var bytes = new ClientBootstrapSettingsPacket(new ServerSettings { colonyDifficulty = mode }).Serialize().data;
        var read = new ClientBootstrapSettingsPacket();
        var reader = new ByteReader(bytes);
        read.Bind(new PacketReader(reader));

        reader.Left.Should().Be(0);
        read.settings!.colonyDifficulty.Should().Be(mode);
    }

    [Test]
    public void TheBinderWritesTheModeAsTheLastByteAfterThePreset()
    {
        var free = new ClientBootstrapSettingsPacket(new ServerSettings { colonyDifficulty = ColonyDifficultyMode.Free }).Serialize().data;
        var locked = new ClientBootstrapSettingsPacket(new ServerSettings { colonyDifficulty = ColonyDifficultyMode.Locked }).Serialize().data;
        free.Length.Should().Be(locked.Length);
        locked[^1].Should().Be(1);
        free[^1].Should().Be(0);
        free.Take(free.Length - 1).Should().Equal(locked.Take(locked.Length - 1));
    }

    [Test]
    public void TheBinderIsCommentedAsProtocol5712()
    {
        var text = File.ReadAllText(ClientSource.CommonFile("ServerSettings.cs"));
        text.Should().Contain("// protocol 5712");
        Squash(text).Should().Contain("buf.Bind(refsettings.preset,maxLength:16);");
        Squash(text).IndexOf("buf.BindEnum(refsettings.colonyDifficulty);", StringComparison.Ordinal).Should()
            .BeGreaterThan(Squash(text).IndexOf("buf.Bind(refsettings.preset,maxLength:16);", StringComparison.Ordinal));
    }

    // bootstrap rules

    [Test]
    public void TheRulesTakeTheModeFromTheSettingsAndWriteItBack()
    {
        var rules = BootstrapWorldRules.From(new ServerSettings { colonyDifficulty = ColonyDifficultyMode.Locked });
        rules.ColonyDifficulty.Should().Be(ColonyDifficultyMode.Locked);
        BootstrapWorldRules.From(new ServerSettings()).ColonyDifficulty.Should().Be(ColonyDifficultyMode.Free);
        new BootstrapWorldRules(true, true, TimeControl.EveryoneControls).ColonyDifficulty.Should().Be(ColonyDifficultyMode.Free);

        var settings = new ServerSettings { gameName = "Mine" };
        rules.ApplyTo(settings);
        settings.colonyDifficulty.Should().Be(ColonyDifficultyMode.Locked);
        settings.gameName.Should().Be("Mine");
    }

    [Test]
    public void TheLinesNameTheModeInPlayerWords()
    {
        new BootstrapWorldRules(true, true, TimeControl.LowestWins, ColonyDifficultyMode.Free).Lines()[3]
            .Should().Be("Colony difficulty: Colonies choose");
        new BootstrapWorldRules(true, true, TimeControl.LowestWins, ColonyDifficultyMode.Locked).Lines()[3]
            .Should().Be("Colony difficulty: Admin only");
    }

    [Test]
    public void TwoRuleSetsThatDifferOnlyInTheModeHaveNoDifferences()
    {
        var server = new BootstrapWorldRules(true, true, TimeControl.EveryoneControls, ColonyDifficultyMode.Free);
        var world = server with { ColonyDifficulty = ColonyDifficultyMode.Locked };
        server.DifferencesOf(world).Should().BeEmpty();
        world.DifferencesOf(server).Should().BeEmpty();
    }

    private static ServerBootstrapPacket Read(byte[] data)
    {
        var packet = new ServerBootstrapPacket();
        var reader = new ByteReader(data);
        packet.Bind(new PacketReader(reader));
        reader.Left.Should().Be(0);
        return packet;
    }

    [TestCase(ColonyDifficultyMode.Free)]
    [TestCase(ColonyDifficultyMode.Locked)]
    public void ThePacketCarriesTheModeAfterTheTimeControl(ColonyDifficultyMode mode)
    {
        var rules = new BootstrapWorldRules(true, false, TimeControl.HostOnly, mode);
        var data = new ServerBootstrapPacket(true, false, true) { rules = rules, refusal = "x" }.Serialize().data;

        // flags 0 to 2, asyncTime 3, multifaction 4, timeControl 5, colonyDifficulty 6
        data[6].Should().Be((byte)mode);
        Read(data).rules.Should().Be(rules);
    }

    [Test]
    public void AModeOutsideTheEnumReadsAsTheDefaultModeAndKeepsTheOtherRules()
    {
        var data = new ServerBootstrapPacket(true, false, true) { rules = new BootstrapWorldRules(true, true, TimeControl.EveryoneControls), refusal = "x" }
            .Serialize().data;
        data[6] = 2;

        var read = Read(data);
        read.rules.Should().NotBeNull();
        read.rules!.Value.ColonyDifficulty.Should().Be(ColonyDifficultyPolicy.DefaultMode);
        read.rules.Value.AsyncTime.Should().BeTrue();
        read.rules.Value.Multifaction.Should().BeTrue();
        read.rules.Value.TimeControl.Should().Be(TimeControl.EveryoneControls);
        read.refusal.Should().Be("x");
    }

    // reloader

    [Test]
    public void TheKeyIsAWorldKeyOfTheReloader() =>
        Multiplayer.Common.SettingsReloader.WorldKeys.Should().Contain("colonyDifficulty");

    // client wiring

    [Test]
    public void TheGameCompTakesTheModeFromTheSettingsWhenTheWorldIsMade()
    {
        var body = Squash(ClientSource.Method("Networking/HostUtil.cs", "HostUtil", "SetGameState").ToString());
        body.Should().Contain("Multiplayer.GameComp.colonyDifficultyMode=");
        body.Should().Contain("settings.colonyDifficulty");
    }

    [Test]
    public void AWorldHostedFromAReplayKeepsItsSavedMode()
    {
        var method = ClientSource.Method("Networking/HostUtil.cs", "HostUtil", "SetGameState");
        Squash(method.ParameterList.ToString()).Should().Be("(ServerSettingssettings,boolfromReplay)");
        var body = Squash(method.ToString());
        // The assignment is inside a branch that a replay does not take.
        body.IndexOf("if(!fromReplay)", StringComparison.Ordinal).Should().BeGreaterThan(-1)
            .And.BeLessThan(body.IndexOf("Multiplayer.GameComp.colonyDifficultyMode=", StringComparison.Ordinal));
        Squash(ClientSource.Method("Networking/HostUtil.cs", "HostUtil", "HostServer").ToString()).Should().Contain("SetGameState(settings,fromReplay);");
    }

    [Test]
    public void TheFirstRunWindowHasARowThatChangesTheSetting()
    {
        var gameplay = Squash(ClientSource.Method("Windows/ServerSettingsUI.cs", "ServerSettingsUI", "DrawGameplaySettings").ToString());
        gameplay.Should().Contain("DoColonyDifficulty(entry.Right(LabelWidth+10),settings);");
        var timeControl = gameplay.IndexOf("DoTimeControl(", StringComparison.Ordinal);
        gameplay.IndexOf("DoColonyDifficulty(", StringComparison.Ordinal).Should().BeGreaterThan(timeControl);

        var row = Squash(ClientSource.Method("Windows/ServerSettingsUI.cs", "ServerSettingsUI", "DoColonyDifficulty").ToString());
        row.Should().Contain("source.colonyDifficulty=opt");
        row.Should().Contain("ColonyDifficultyTexts.ModeName(");
    }

    // the example file

    private static string Example()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "deploy", "settings.example.toml")))
            dir = Path.GetDirectoryName(dir);
        return File.ReadAllText(Path.Combine(dir!, "deploy", "settings.example.toml"));
    }

    [Test]
    public void TheExampleFileHasTheKeyCommentedWithTheGoingBackLine()
    {
        var lines = Example().Replace("\r\n", "\n").Split('\n').ToList();
        var key = lines.FindIndex(l => l.StartsWith("# colonyDifficulty = "));
        key.Should().BeGreaterThan(0);
        lines[key].Should().Contain("\"free\"");
        // A 0.1.2 server ignores an unknown flat key (TomlSettings.TryParse), so the line says ignores, not refuses.
        string.Join("\n", lines.Skip(key - 4).Take(6)).Should().Contain("A 0.1.2 server ignores");
    }

    [Test]
    public void TheModeTextsArePlainEnglish()
    {
        ColonyDifficultyTexts.ModeName(ColonyDifficultyMode.Free).Should().Be("Colonies choose");
        ColonyDifficultyTexts.ModeName(ColonyDifficultyMode.Locked).Should().Be("Admin only");
        ColonyDifficultyTexts.RuleLine(ColonyDifficultyMode.Locked).Should().Be("Colony difficulty: Admin only");
    }
}

using System.Text;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// The world rules of a server's settings, the packet that carries them and the check of an uploaded save against them.
[TestFixture]
public class BootstrapWorldRulesTest
{
    private static readonly BootstrapWorldRules Live = new(true, true, TimeControl.EveryoneControls);

    [Test]
    public void From_TakesTheThreeRulesOfTheSettings()
    {
        var rules = BootstrapWorldRules.From(new ServerSettings
        {
            asyncTime = true, multifaction = false, timeControl = TimeControl.LowestWins
        });

        Assert.That(rules, Is.EqualTo(new BootstrapWorldRules(true, false, TimeControl.LowestWins)));
        Assert.That(BootstrapWorldRules.From(new ServerSettings()),
            Is.EqualTo(new BootstrapWorldRules(false, false, TimeControl.EveryoneControls)));
    }

    [Test]
    public void ApplyTo_SetsTheThreeRulesAndNothingElse()
    {
        var settings = new ServerSettings
        {
            gameName = "Mine", asyncTime = false, multifaction = false, timeControl = TimeControl.HostOnly, debugMode = true
        };

        new BootstrapWorldRules(true, true, TimeControl.LowestWins).ApplyTo(settings);

        Assert.That((settings.asyncTime, settings.multifaction, settings.timeControl),
            Is.EqualTo((true, true, TimeControl.LowestWins)));
        Assert.That((settings.gameName, settings.debugMode), Is.EqualTo(("Mine", true)));
    }

    [Test]
    public void Lines_NameTheRulesInPlayerWords()
    {
        Assert.That(Live.Lines(), Is.EqualTo(new[]
        {
            "Async time: on", "Multifaction: on", "Time control: Everyone controls", "Colony difficulty: Colonies choose"
        }));
        Assert.That(new BootstrapWorldRules(false, false, TimeControl.LowestWins).Lines(), Is.EqualTo(new[]
        {
            "Async time: off", "Multifaction: off", "Time control: Lowest wins", "Colony difficulty: Colonies choose"
        }));
        Assert.That(new BootstrapWorldRules(false, false, TimeControl.HostOnly).Lines()[2],
            Is.EqualTo("Time control: Host only"));
        Assert.That(new BootstrapWorldRules(true, true, TimeControl.HostOnly, ColonyDifficultyMode.Locked).Lines()[3],
            Is.EqualTo("Colony difficulty: Admin only"));
    }

    [Test]
    public void Packet_CarriesTheRulesAndTheRefusal()
    {
        foreach (var rules in new[]
                 {
                     Live, new BootstrapWorldRules(false, true, TimeControl.LowestWins),
                     new BootstrapWorldRules(true, false, TimeControl.HostOnly)
                 })
        {
            var sent = new ServerBootstrapPacket(true, false, true) { rules = rules, refusal = "Not this one." };

            var read = Read(sent.Serialize().data);

            Assert.That((read.bootstrap, read.settingsMissing, read.saveMissing), Is.EqualTo((true, false, true)));
            Assert.That(read.rules, Is.EqualTo(rules));
            Assert.That(read.refusal, Is.EqualTo("Not this one."));
        }
    }

    [Test]
    public void Packet_FromAnOlderServer_HasNoRules()
    {
        // The three flags are the whole packet of a server before the rules.
        var read = Read([1, 0, 1]);

        Assert.That((read.bootstrap, read.settingsMissing, read.saveMissing), Is.EqualTo((true, false, true)));
        Assert.That(read.rules, Is.Null);
        Assert.That(read.refusal, Is.Empty);
    }

    [Test]
    public void Packet_WithoutRules_IsTheThreeFlags()
    {
        Assert.That(new ServerBootstrapPacket(true, true, false).Serialize().data, Is.EqualTo(new byte[] { 1, 1, 0 }));
    }

    [Test]
    public void Packet_WithATimeControlOutsideTheEnum_HasNoRules()
    {
        var data = new ServerBootstrapPacket(true, false, true) { rules = Live, refusal = "x" }.Serialize().data;
        data[5] = 3; // flags 0 to 2, asyncTime 3, multifaction 4, timeControl 5

        var read = Read(data);

        Assert.That(read.rules, Is.Null);
        Assert.That(read.refusal, Is.Empty);
    }

    [Test]
    public void Packet_CutsARefusalThatIsTooLong()
    {
        var sent = new ServerBootstrapPacket(true, false, true) { rules = Live, refusal = new string('a', 5000) };

        Assert.That(Read(sent.Serialize().data).refusal, Is.EqualTo(new string('a', ServerBootstrapPacket.MaxRefusalLength)));
    }

    // The reader limits the refusal by its UTF-8 bytes, so the writer must cut by bytes too.
    [Test]
    public void Packet_CutsARefusalOfWideCharactersByItsBytes()
    {
        var sent = new ServerBootstrapPacket(true, false, true) { rules = Live, refusal = new string('é', 5000) };

        var read = Read(sent.Serialize().data);

        Assert.That(read.rules, Is.EqualTo(Live));
        Assert.That(read.refusal, Is.EqualTo(new string('é', ServerBootstrapPacket.MaxRefusalLength / 2)));
    }

    private static ServerBootstrapPacket Read(byte[] data)
    {
        var packet = new ServerBootstrapPacket();
        var reader = new ByteReader(data);
        packet.Bind(new PacketReader(reader));
        Assert.That(reader.Left, Is.Zero, "bytes left after the packet");
        return packet;
    }

    [Test]
    public void Refusal_IsNullForASaveWithTheServersRules()
    {
        foreach (var rules in new[]
                 {
                     Live, new BootstrapWorldRules(false, false, TimeControl.EveryoneControls),
                     new BootstrapWorldRules(true, true, TimeControl.LowestWins),
                     new BootstrapWorldRules(false, true, TimeControl.HostOnly)
                 })
            Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.With(rules), rules), Is.Null, rules.ToString());
    }

    // The owner's first upload of 2026-11-20: the server's settings said async time and multifaction, and the world
    // came with both off.
    [Test]
    public void Refusal_NamesEveryRuleTheWorldDoesNotHave()
    {
        var refusal = BootstrapUploadCheck.Refusal(BootstrapSaves.With(false, false), Live);

        Assert.That(refusal, Is.EqualTo(
            "The world has async time off and this server's settings say on. " +
            "The world has multifaction off and this server's settings say on."));
    }

    [TestCase(false, true, TimeControl.EveryoneControls, "The world has async time off and this server's settings say on.")]
    [TestCase(true, false, TimeControl.EveryoneControls, "The world has multifaction off and this server's settings say on.")]
    [TestCase(true, true, TimeControl.LowestWins,
        "The world has time control \"Lowest wins\" and this server's settings say \"Everyone controls\".")]
    [TestCase(true, true, TimeControl.HostOnly,
        "The world has time control \"Host only\" and this server's settings say \"Everyone controls\".")]
    public void Refusal_ForOneRule(bool asyncTime, bool multifaction, TimeControl timeControl, string expected)
    {
        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.With(asyncTime, multifaction, timeControl), Live),
            Is.EqualTo(expected));
    }

    [Test]
    public void Refusal_WhenTheServerHasTheRulesOffAndTheWorldOn()
    {
        var server = new BootstrapWorldRules(false, false, TimeControl.LowestWins);

        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.With(true, true), server), Is.EqualTo(
            "The world has async time on and this server's settings say off. " +
            "The world has multifaction on and this server's settings say off. " +
            "The world has time control \"Everyone controls\" and this server's settings say \"Lowest wins\"."));
    }

    [Test]
    public void Refusal_ForBytesThatAreNoZip()
    {
        Assert.That(BootstrapUploadCheck.Refusal([9], Live), Is.EqualTo(BootstrapUploadCheck.NotASave));
        Assert.That(BootstrapUploadCheck.Refusal([], Live), Is.EqualTo(BootstrapUploadCheck.NotASave));
        Assert.That(BootstrapUploadCheck.Refusal(Encoding.ASCII.GetBytes("PK\u0003\u0004 not really"), Live),
            Is.EqualTo(BootstrapUploadCheck.NotASave));
    }

    [Test]
    public void Refusal_ForAZipWithoutTheInfoOrTheWorld()
    {
        var world = BootstrapSaves.World(BootstrapSaves.GameComp(true, true));

        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.Zip(null, world), Live),
            Is.EqualTo(BootstrapUploadCheck.NoInfo));
        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.Zip(BootstrapSaves.Info(true, true), null), Live),
            Is.EqualTo(BootstrapUploadCheck.NoWorld));
    }

    [Test]
    public void Refusal_ForAnInfoFileThatIsNoInfo()
    {
        var world = BootstrapSaves.World(BootstrapSaves.GameComp(true, true));

        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.Zip(Encoding.UTF8.GetBytes("<nope"), world), Live),
            Is.EqualTo(BootstrapUploadCheck.NotASave));
    }

    [Test]
    public void Refusal_ForAnInfoFileWithADocumentType()
    {
        var info = Encoding.UTF8.GetString(BootstrapSaves.Info(true, true));
        var withDtd = "<!DOCTYPE ReplayInfo [<!ENTITY a \"aaaa\">]>" + info;
        var world = BootstrapSaves.World(BootstrapSaves.GameComp(true, true));

        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.Zip(Encoding.UTF8.GetBytes(withDtd), world), Live),
            Is.EqualTo(BootstrapUploadCheck.NotASave));
    }

    [Test]
    public void Refusal_ForAWorldWithoutGameComp()
    {
        var info = BootstrapSaves.Info(true, true);

        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.Zip(info, BootstrapSaves.World("")), Live),
            Is.EqualTo(BootstrapUploadCheck.NoWorldRules));
        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.Zip(info, "<savegame><meta /></savegame>"), Live),
            Is.EqualTo(BootstrapUploadCheck.NoWorldRules));
        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.Zip(info, "<savegame />"), Live),
            Is.EqualTo(BootstrapUploadCheck.NoWorldRules));
        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.Zip(info, "not xml"), Live),
            Is.EqualTo(BootstrapUploadCheck.NotASave));
    }

    // An element named mpGameComp counts only as a child of savegame/game, where the game writes it.
    [Test]
    public void Refusal_IgnoresAGameCompElsewhereInTheSave()
    {
        var decoy = "<world><mpGameComp><asyncTime>True</asyncTime><multifaction>True</multifaction></mpGameComp></world>";
        var world = BootstrapSaves.World(BootstrapSaves.GameComp(false, false), beforeGameComp: decoy);

        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.Zip(BootstrapSaves.Info(false, false), world), Live),
            Does.StartWith("The world has async time off"));
    }

    [Test]
    public void Refusal_WhenTheInfoFileAndTheWorldDiffer()
    {
        var world = BootstrapSaves.World(BootstrapSaves.GameComp(true, true));

        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.Zip(BootstrapSaves.Info(false, true), world), Live),
            Is.EqualTo(BootstrapUploadCheck.InfoDiffers));
        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.Zip(BootstrapSaves.Info(true, false), world), Live),
            Is.EqualTo(BootstrapUploadCheck.InfoDiffers));
    }
}

using Multiplayer.Common;
using Multiplayer.Common.Social;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Social;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class DistressCommandsTest
{
    private const int Spectators = 99, BenColony = 11, CidColony = 12;

    private NotesRig rig = null!;
    private FactionMemory memory = null!;

    [SetUp]
    public void SetUp()
    {
        rig = new NotesRig();
        rig.Start();
        rig.Server.worldData.spectatorFactionId = Spectators;
        var saved = Path.Combine(rig.Dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        memory = new FactionMemory(rig.Server, saved, FactionMemoryMode.Owned);
        rig.Server.factionMemory = memory;
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));
    }

    [TearDown]
    public void TearDown() => rig.Dispose();

    private ServerPlayer Online(string name, int colony)
    {
        var player = rig.Join(name);
        player.FactionId = colony;
        if (colony != Spectators) memory.AddMember(name, name, colony, "test");
        rig.Second();
        return player;
    }

    private static List<string> Raw(ServerPlayer player) =>
        NotesRig.Lines(player).Where(l => l.Raw).Select(l => l.Msg).ToList();

    private static List<string> All(ServerPlayer player) => NotesRig.Lines(player).Select(l => l.Msg).ToList();

    private IEnumerable<ServerEvent> Distress => rig.Events.Events.Where(e => e.Kind == "distress.called");

    [Test]
    public void TheAutomaticLine_IsAnnouncedToTheOthers_NotTheSender_AndNeverReplies()
    {
        var ben = Online("ben", BenColony);
        var cid = Online("cid", CidColony);
        var before = All(ben).Count;

        rig.Say(ben, "distress raid 500");

        Assert.That(Raw(cid), Is.EqualTo(new[]
            { "[Distress] ben's colony is under attack: a raid. Ask in chat if you can help." }));
        Assert.That(All(ben).Count, Is.EqualTo(before), "the sender sees nothing");
    }

    [Test]
    public void TheSendersColonyMates_AreNotToldOfTheirOwnColonysCall()
    {
        var ben = Online("ben", BenColony);
        var dee = Online("dee", BenColony);
        var cid = Online("cid", CidColony);
        var dan = Online("dan", Spectators);

        rig.Say(ben, "distress raid 500");
        rig.Say(ben, "distress");

        Assert.That(Raw(dee), Is.Empty);
        Assert.That(Raw(cid), Has.Count.EqualTo(1));
        Assert.That(Raw(dan), Has.Count.EqualTo(1), "spectators still hear");
    }

    [Test]
    public void TheSameLineAgain_IsSilent()
    {
        var ben = Online("ben", BenColony);
        var cid = Online("cid", CidColony);

        rig.Say(ben, "distress raid 500");
        rig.Say(ben, "distress raid 500");

        Assert.That(Raw(cid), Has.Count.EqualTo(1));
        Assert.That(Distress.Count(), Is.EqualTo(1));
    }

    [Test]
    public void TheSameKeyFromASecondMemberOfTheColony_IsSilent()
    {
        var ben = Online("ben", BenColony);
        var dee = Online("dee", BenColony);
        var cid = Online("cid", CidColony);

        rig.Say(ben, "distress siege 700");
        rig.Say(dee, "distress siege 700");

        Assert.That(Raw(cid), Has.Count.EqualTo(1));
        Assert.That(Raw(cid)[0], Does.Contain("a siege"));
    }

    [Test]
    public void ADifferentTickInsideThreeHundredSeconds_IsCounted_ButNotAnnounced()
    {
        var ben = Online("ben", BenColony);
        var cid = Online("cid", CidColony);
        var gate = SocialModule.For(rig.Server)!.Gate;

        rig.Say(ben, "distress raid 500");
        rig.Say(ben, "distress raid 900");

        Assert.That(Raw(cid), Has.Count.EqualTo(1));
        Assert.That(gate.TakeWeek().Threats(BenColony), Is.EqualTo(2));
    }

    [Test]
    public void AfterThreeHundredSeconds_ANewKeyIsAnnouncedAgain()
    {
        var ben = Online("ben", BenColony);
        var cid = Online("cid", CidColony);

        rig.Say(ben, "distress raid 500");
        rig.Second(300);
        rig.Say(ben, "distress raid 900");

        Assert.That(Raw(cid), Has.Count.EqualTo(2));
    }

    [Test]
    public void TheColonyIsTheSendersOwnFaction_NotAnythingTheLineSays()
    {
        var ben = Online("ben", BenColony);
        var cid = Online("cid", CidColony);

        rig.Say(ben, "distress raid 500 12");
        rig.Say(ben, "distress 12 500");

        Assert.That(Raw(cid).Single(), Does.StartWith("[Distress] ben's colony is under"));
        Assert.That(Raw(cid).Any(l => l.Contains("cid")), Is.False);
    }

    [Test]
    public void AnUnknownKindWord_BecomesOther()
    {
        var ben = Online("ben", BenColony);
        var cid = Online("cid", CidColony);

        rig.Say(ben, "distress foo 5");

        Assert.That(Raw(cid).Single(), Does.Contain("a major threat"));
    }

    [Test]
    public void ASpectator_GetsTheNoColonyReplyForTheTypedForm_AndNothingForTheAutomaticForm()
    {
        var dan = Online("dan", Spectators);
        var cid = Online("cid", CidColony);

        rig.Say(dan, "distress raid 5");
        Assert.That(All(dan).Where(m => m.Contains("Distress")), Is.Empty);

        rig.Say(dan, "distress");
        Assert.That(NotesRig.LastText(dan), Is.EqualTo("Distress calls are for colony players."));
        Assert.That(Raw(cid), Is.Empty);
        Assert.That(Distress, Is.Empty);
    }

    [Test]
    public void TheTypedForm_AnnouncesAndRepliesSent_ThenLimited()
    {
        var ben = Online("ben", BenColony);
        var cid = Online("cid", CidColony);

        rig.Say(ben, "distress");
        Assert.That(NotesRig.LastText(ben), Is.EqualTo("Your call went out."));
        Assert.That(Raw(cid), Is.EqualTo(new[] { "[Distress] ben's colony asks for help." }));

        rig.Say(ben, "distress");
        Assert.That(NotesRig.LastText(ben), Is.EqualTo("Your colony called a moment ago. The others have it."));
        Assert.That(Raw(cid), Has.Count.EqualTo(1));
    }

    [Test]
    public void ATypedCall_IsNotCountedForTheChronicle()
    {
        var ben = Online("ben", BenColony);
        Online("cid", CidColony);

        rig.Say(ben, "distress");

        Assert.That(SocialModule.For(rig.Server)!.Gate.TakeWeek().Threats(BenColony), Is.EqualTo(0));
    }

    [Test]
    public void ADeathReport_CountsForTheChronicle_AndAnnouncesNothing()
    {
        var ben = Online("ben", BenColony);
        var cid = Online("cid", CidColony);

        rig.Say(ben, "report death 500");
        rig.Say(ben, "report death 500");

        Assert.That(SocialModule.For(rig.Server)!.Gate.TakeWeek().Fallen(BenColony), Is.EqualTo(1));
        Assert.That(Raw(cid), Is.Empty);
        Assert.That(All(ben).Any(m => m.Contains("Distress")), Is.False);
        Assert.That(Distress, Is.Empty);
    }

    [TestCase("report foo 1")]
    [TestCase("report death")]
    [TestCase("report death x")]
    [TestCase("report death -5")]
    [TestCase("report")]
    public void ABadReport_IsRefusedSilently(string line)
    {
        var ben = Online("ben", BenColony);
        var cid = Online("cid", CidColony);
        var before = All(ben).Count;

        rig.Say(ben, line);

        Assert.That(SocialModule.For(rig.Server)!.Gate.TakeWeek().Colonies, Is.Empty);
        Assert.That(All(ben).Count, Is.EqualTo(before));
        Assert.That(Raw(cid), Is.Empty);
    }

    [Test]
    public void TheEvent_HoldsTheColonyAndKindOnly_AndTheJournalGetsAnEntry()
    {
        var ben = Online("ben", BenColony);
        Online("cid", CidColony);

        rig.Say(ben, "distress mechs 500");

        var e = Distress.Single();
        Assert.That(e.Text, Is.EqualTo("ben's colony is under attack: a mechanoid cluster."));
        Assert.That(e.Data, Is.EqualTo(new Dictionary<string, string>
            { ["colony"] = "ben's colony", ["kind"] = "mechs" }));
        Assert.That(e.Player, Is.Null);

        var entry = SocialModule.For(rig.Server)!.Journal.Entries.Single(x => x.Kind == "distress");
        Assert.That((entry.Name, entry.Text), Is.EqualTo(("ben's colony", "mechs")));
    }

    [Test]
    public void ABurstOfDistressLines_RaisesNoCommandRunEvent()
    {
        var ben = rig.Join("ben", admin: true);
        ben.FactionId = BenColony;
        memory.AddMember("ben", "ben", BenColony, "test");
        rig.Second();

        rig.Say(ben, "distress raid 5");
        rig.Say(ben, "distress");
        rig.Say(ben, "report death 5");

        Assert.That(rig.Events.Kinds, Does.Not.Contain("command.run"));
    }

    [Test]
    public void TheJournalKindDistress_SurvivesARestart()
    {
        var ben = Online("ben", BenColony);
        Online("cid", CidColony);
        rig.Say(ben, "distress raid 5");

        rig.Restart();
        SocialModule.AfterLoad(new ServerHost(rig.Server, rig.Dir.Path, []));

        Assert.That(SocialModule.For(rig.Server)!.Journal.Entries.Count(x => x.Kind == "distress"), Is.EqualTo(1));
    }

    [Test]
    public void ABrokenLinkToOnePlayer_DoesNotStopTheOthers()
    {
        var ben = Online("ben", BenColony);
        var cid = Online("cid", CidColony);
        var broken = rig.Server.playerManager.OnConnected(new BreakableConnection("eve"));
        broken.hasJoined = true;
        broken.status = PlayerStatus.Playing;
        broken.conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        ((BreakableConnection)broken.conn).Break = true;

        rig.Say(ben, "distress raid 5");

        Assert.That(Raw(cid), Has.Count.EqualTo(1));
        Assert.That(rig.Errors.Any(e => e.Contains("eve") && e.Contains("InvalidOperationException")), Is.True);
    }

    [Test]
    public void AHostedGame_RegistersNoCommand()
    {
        var hosted = TestServers.Hosted("host");
        SocialModule.AfterLoad(new ServerHost(hosted, rig.Dir.Path, []));

        Assert.That(SocialModule.For(hosted), Is.Null);
        Assert.That(hosted.chatCmdManager.TryGetCommandInfo("distress", out _), Is.False);
    }

    [Test]
    public void TheConsole_GetsTheNoColonyReply_ForATypedCall()
    {
        rig.Say(rig.Console, "distress");

        Assert.That(rig.Console.Messages, Is.EqualTo(new[] { "Distress calls are for colony players." }));
    }
}

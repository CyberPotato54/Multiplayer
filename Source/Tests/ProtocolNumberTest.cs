using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ProtocolNumberTest
{
    // 5702: colony creation computes the same on every client, the map size travels in the command and the two
    // once-per-process statics are fixed (design-sync 2a, 2c and 14b). A client of 5701 would compute another colony.
    // 5703: the quit save adds the join point reason Quit and the packet Server_QuitSave, which shifts the ids of the
    // packets after it. A client of 5702 would read those packets as others.
    // 5704: the visit link adds synced methods (the admin switch SetVisitLink and the intents EndLink, KeepLink and
    // LinkAgain), a sync target for VisitLinkComp and the visit link record in the world save. A client of 5703 would
    // map those sync ids to other handlers.
    // 5705: every stored command carries its place in the server's send order, in Server_WorldData and in the stored
    // command files, and a loading client runs the log in that order. A client of 5704 would run a loaded log in
    // another order than the live clients.
    // 5706: a sync window that begins on a 30-tick boundary stays open to the next boundary, and a join point finishes
    // the window in building before the reload. A client of 5705 would build other windows with the same start ticks,
    // and the desync checks would report a desync that is none. Server_Bootstrap also carries the server's world rules
    // and a refusal text after its three flags. A client of 5705 would not read them and would create the world with
    // its own Host window settings.
    // 5707: the archive an item lands in follows its colony, a faction add in a tick keeps Faction.OfPlayer, and the
    // world save gains questOwners, spectatorOnlyNews and answeredLetters. A client of 5706 would file the same news
    // in other archives and fail a later letter choice. The fork's package id also moves to LordRevan.Multiplayer, so a
    // 5706 zip client is refused by protocol and reads the server's buildHint about the Workshop item.
    // 5708: the DLC pack. Growth moment sessions keep their map and tick on every PC, the Anomaly fixes change tick
    // results and add a saved map field, the Forage/Dig columns and the monolith investigate option add sync handlers
    // (handler ids shift), the join point request gains the reason Created, Server_ProtocolOk carries the unsafe
    // actions flag after the login mode byte, quests key their map on colony ownership, and the fishing zone saves its
    // pause check tick. A client of 5707 would map sync ids to other handlers and compute other ticks.
    // 5709: the server sends allowUnsafeActions as the global command UnsafeActions, the world save gains
    // unsafeActionsAllowed and incidentQueueClocks, a queued map incident fires only in its map's own tick, the
    // debug-only synced method QueuedIncidentDebug.QueueIncident adds a sync handler, the packets
    // Server_PlannedModList (53) and Client_PlannedModIds (54) are added, and Server_JoinData gains listVerified, the
    // pinned list's verified flag. A client of 5708 would ignore the command, enforce nothing, fire queued incidents in
    // other ticks, and misread the join data.
    // 5710: the login proves the password with a challenge and proof instead of sending it: Client_LoginStart (55),
    // Server_LoginChallenge (56), Client_LoginProof (57) and Server_LoginResult (58) are added, Client_Username carries
    // the name only, and Client_BootstrapSettings carries passwordVerifier instead of password. A client of 5709 would
    // send its password in Client_Username. The DLC work of v0.1.1 routes the world's queued map incidents to their
    // colony, spreads the world's queued Anomaly incidents over the colonies, drops piled-up and orphaned entries,
    // saves incidentQueueClocks as 2, adds the debug-only sync method HarbingerCheckDebug.CheckNow, sends wastepack
    // goodwill to the dumping colony, forbids ejected books and apparel and keeps the custom xenotype list equal on
    // every PC.
    // 5711: the sync handler list changed (the registration that adds a growth moment session moved, so handler ids
    // shift) and Client_BootstrapSettings gained the preset field of the first-run settings. A client of 5710 would map
    // sync ids to other handlers and misread the settings upload.
    // 5712: the join point upload carries the world's faction list after the world, and the first-run settings and the
    // settings packet gain the colony difficulty rule. A client of 5711 would stop reading at the end of the world and
    // misread the settings.
    [Test]
    public void Protocol_IsTheForkNumber()
    {
        Assert.That(MpVersion.Protocol - GameLine.ProtocolOffset, Is.EqualTo(5712));
    }

    [Test]
    public void Protocol_IsUpstreamTimes100PlusARevision()
    {
        Assert.That((MpVersion.Protocol - GameLine.ProtocolOffset) / 100, Is.EqualTo(57));
        Assert.That((MpVersion.Protocol - GameLine.ProtocolOffset) % 100, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void Protocol_OnThe16Line_IsTheForkNumberItself()
    {
        Assert.That(GameLine.Name, Is.EqualTo("1.6"));
        Assert.That(GameLine.ProtocolOffset, Is.EqualTo(0));
        Assert.That(MpVersion.Protocol, Is.LessThan(10000));
        Assert.That(GameLines.LineOf(MpVersion.Protocol), Is.EqualTo("1.6"));
    }
}

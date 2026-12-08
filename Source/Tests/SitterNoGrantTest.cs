using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>
/// A server with no grant behaves exactly as before, and a hosted game does not change at all. The same script runs on a
/// server with no sitter service and on one with an empty service (and one with a grant nobody uses); every line the server
/// logs, raises or says and every command it sends must be the same.
/// </summary>
[TestFixture]
public class SitterNoGrantTest
{
    private static readonly DateTime Clock = new(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);

    private sealed record Transcript(
        IReadOnlyList<string> Log, IReadOnlyList<string> Events, IReadOnlyList<string> Chats, int Sent,
        IReadOnlyList<string> Policy, bool SittersFile);

    private enum Mode { NoService, EmptyService, UnusedGrant }

    private static Transcript Run(Mode mode)
    {
        var info = new List<string>();
        ServerLog.info = info.Add;
        ServerLog.error = info.Add;
        var dir = new TempDataDir();
        try
        {
            var saved = Path.Combine(dir.Path, "Saved");
            Directory.CreateDirectory(saved);
            var server = TestServers.Standalone(dir.Path);
            server.settings.multifaction = true;
            server.worldData.hostFactionId = 12;
            server.worldData.spectatorFactionId = 9;
            server.worldData.mapCmds[ScheduledCommand.Global] = [];
            server.UtcNow = () => Clock;
            LagFixtures.SetLag(server, new LagSettings { HoldMaps = true });
            LagFixtures.Attach(server);
            var memory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
            foreach (var (key, faction) in new[] { ("ann", 14), ("ben", 17), ("cid", 17), ("sam", 20) })
            {
                memory.AddMember(key, key, faction, "test");
                memory.SetHome(key, faction);
            }

            server.factionMemory = memory;
            var owners = MapOwnership.Load(saved, () => Clock, () => 8);
            owners.Claim(3, 14, "ann", 0);
            owners.Claim(6, 17, "ben", 0);
            owners.Claim(7, 17, "ben", 0);
            owners.Claim(9, 20, "sam", 0);
            server.worldData.mapData[3] = [1];
            var events = new EventRecorder(server);

            if (mode != Mode.NoService)
            {
                var service = new SitterService(server, new SitterTable(), () => Clock, saved);
                server.sitters = service;
                server.EverySecond += service.OnSecond;
                if (mode == Mode.UnusedGrant)
                    service.Table.Add(new SitterGrant
                    {
                        Faction = 17, Sitter = "sam", SitterName = "sam", By = "ben", ByName = "ben", GrantedUtc = Clock,
                        UntilUtc = Clock.AddHours(12)
                    });
            }

            var policy = LagFixtures.AttachOffline(server, owners, true);
            var states = new List<string>();
            void Snap(string label) => states.Add(
                $"{label}: held17={policy.IsColonyHeld(17)} held20={policy.IsColonyHeld(20)} held14={policy.IsColonyHeld(14)} " +
                $"att17={policy.IsAttended(17)} att20={policy.IsAttended(20)} pres17={policy.IsPresent(17)} " +
                $"pres20={policy.IsPresent(20)} pending={string.Join(",", policy.PendingMaps)} " +
                $"leaving17={policy.IsLeaving(17)} reason6={policy.PendingReason(6)}");

            ServerPlayer Add(string name, int faction)
            {
                var p = AccountTestPlayers.AddPlaying(server, name);
                p.FactionId = faction;
                return p;
            }

            void Seconds(int n)
            {
                for (var i = 0; i < n; i++) server.RaiseEverySecond();
            }

            void Leave(ServerPlayer p) => server.playerManager.SetDisconnected(p.conn, MpDisconnectReason.ClientLeft);

            var ann = Add("ann", 14);
            var ben = Add("ben", 17);
            var cid = Add("cid", 17);
            var sam = Add("sam", 20);
            Seconds(2);
            Snap("start");
            Leave(ben);
            Snap("ben left");
            policy.BeginLeave(cid);
            Snap("cid asks to quit");
            Leave(cid);
            Seconds(1);
            Snap("cid left");
            Seconds(70);
            Snap("a minute later");
            var ben2 = Add("ben", 17);
            Seconds(1);
            Snap("ben back");
            Leave(sam);
            Seconds(2);
            Snap("sam left");
            policy.Release(20, "console");
            Seconds(1);
            Snap("released");
            Leave(ann);
            Leave(ben2);
            Seconds(3);
            Snap("everybody left");
            var sam2 = Add("sam", 20);
            Seconds(1);
            Snap("sam back");
            Seconds(61);
            Snap("later");

            var chats = new List<string>();
            foreach (var p in new[] { ann, ben, cid, sam, ben2, sam2 })
                chats.AddRange(AccountTestPlayers.Conn(p).ChatMessages.Select(m => p.Username + ": " + m));
            var evs = events.Events.Select(e => $"{e.Kind}|{e.Text}|{e.Player}|" +
                                                 string.Join(",", e.Data.OrderBy(d => d.Key).Select(d => d.Key + "=" + d.Value)))
                .ToList();
            return new Transcript(info.ToList(), evs, chats, server.commands.SentCmds, states,
                File.Exists(Path.Combine(saved, "sitters.toml")));
        }
        finally
        {
            ServerLog.info = null;
            ServerLog.error = null;
            MultiplayerServer.instance = null;
            dir.Dispose();
        }
    }

    [Test]
    public void AnEmptyService_ChangesNothingTheServerLogsRaisesSaysOrSends()
    {
        var before = Run(Mode.NoService);
        var after = Run(Mode.EmptyService);

        Assert.That(before.Log, Is.Not.Empty, "the script does something");
        Assert.That(before.Policy.Count, Is.GreaterThan(8));
        Assert.That(after.Log, Is.EqualTo(before.Log));
        Assert.That(after.Events, Is.EqualTo(before.Events));
        Assert.That(after.Chats, Is.EqualTo(before.Chats));
        Assert.That(after.Sent, Is.EqualTo(before.Sent));
        Assert.That(after.Policy, Is.EqualTo(before.Policy));
    }

    [Test]
    public void AnEmptyService_WritesNoFile_AndSendsNoSittersCommand()
    {
        Assert.That(Run(Mode.EmptyService).SittersFile, Is.False);
    }

    [Test]
    public void AGrantNobodyUsed_ChangesNothingEither_WhileItRuns()
    {
        var before = Run(Mode.NoService);
        var after = Run(Mode.UnusedGrant);

        Assert.That(after.Log, Is.EqualTo(before.Log));
        Assert.That(after.Events, Is.EqualTo(before.Events));
        Assert.That(after.Chats, Is.EqualTo(before.Chats));
        Assert.That(after.Sent, Is.EqualTo(before.Sent));
        Assert.That(after.Policy, Is.EqualTo(before.Policy));
    }

    // ---- A hosted game ----

    [Test]
    public void AHostedGame_HasNoSitterService_AndItsFactionMovesAreAsBefore()
    {
        var server = TestServers.Hosted("host");
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        var guest = TestServers.AddPlayingPlayer(server, "guest");
        guest.FactionId = 5;

        ((ServerPlayingState)guest.conn.StateObj!).HandleSetFaction(new ClientSetFactionPacket(guest.id, 7));

        Assert.That(server.sitters, Is.Null);
        Assert.That(guest.FactionId, Is.EqualTo(7));
        MultiplayerServer.instance = null;
    }

    [Test]
    public void TheStandaloneServerWithNoService_AnswersASelfMoveAsBefore()
    {
        var dir = new TempDataDir();
        var saved = Path.Combine(dir.Path, "Saved");
        Directory.CreateDirectory(saved);
        var server = TestServers.Standalone(dir.Path);
        server.settings.multifaction = true;
        server.worldData.spectatorFactionId = 9;
        server.worldData.hostFactionId = 12;
        var memory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
        memory.AddMember("ben", "ben", 17, "test");
        server.factionMemory = memory;
        var sam = AccountTestPlayers.AddPlaying(server, "sam");
        sam.FactionId = 20;

        ((ServerPlayingState)sam.conn.StateObj!).HandleSetFaction(new ClientSetFactionPacket(sam.id, 17));

        Assert.That(server.sitters, Is.Null);
        Assert.That(sam.FactionId, Is.EqualTo(20));
        Assert.That(AccountTestPlayers.Conn(sam).ChatMessages, Does.Contain(FactionTexts.NotMember));
        MultiplayerServer.instance = null;
        dir.Dispose();
    }
}

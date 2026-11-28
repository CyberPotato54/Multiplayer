using System.Reflection;

namespace Tests;

/// <summary>
/// A C5 cancel skips the takeoff, so the GravshipTravelSession that the pre-launch confirmation or the picker opened
/// (GravshipTravelSessionPatches.cs) would keep its map paused for everyone. When the server's UnsafeActions command turns
/// the flag from on to off, every client closes the sessions that wait before takeoff at that tick. A takeoff under way
/// and the landing placement at the destination go on: TakeoffEnded, LandingEnded or AbortLanding closes them as before
/// (final review F2). Persistent/GravshipTravelSession.cs is compiled with stand-ins for the game and client types it
/// reads.
/// </summary>
[TestFixture]
public class UnsafeActionsFlagOffSessionTest
{
    private Assembly asm = null!;

    [OneTimeSetUp]
    public void CompileTheSessionFile() =>
        asm = ClientCompile.Compile("GravshipSessionUnderTest", ["Persistent/GravshipTravelSession.cs"], StandIns);

    // map1: a launch waiting before takeoff (the pre-launch confirmation or the tile picker). map2: a takeoff under way.
    // map3: the landing placement at a destination. Each of them also has another session. map4 has none.
    [SetUp]
    public void FourMaps() => Probe("Reset");

    [Test]
    public void FlagOnToOff_ClosesTheSessionBeforeTakeoff()
    {
        Set(wasAllowed: true, allowed: false);

        Assert.That(Probe("Describe"),
            Is.EqualTo("map1:Other;map2:Gravship@2,Other;map3:Gravship@3,Other;map4:"));
        Assert.That(Probe("Removed"), Is.EqualTo("Gravship@1|paused=False"));
    }

    [Test]
    public void FlagOnToOff_LeavesTheTakeoffUnderWay_AndTheLandingPlacement()
    {
        Set(wasAllowed: true, allowed: false);

        Assert.That(Probe("Pausing"), Is.EqualTo("map1=False;map2=True;map3=True;map4=False"));
    }

    // Two launches wait before takeoff on two maps: both close.
    [Test]
    public void FlagOnToOff_ClosesEverySessionBeforeTakeoff_OnEveryMap()
    {
        Probe("OpenBeforeTakeoff", 4);

        Set(wasAllowed: true, allowed: false);

        Assert.That(Probe("Describe"),
            Is.EqualTo("map1:Other;map2:Gravship@2,Other;map3:Gravship@3,Other;map4:"));
        Assert.That(Probe("Removed"), Is.EqualTo("Gravship@1|paused=False;Gravship@4|paused=False"));
    }

    [Test]
    public void UnchangedFalse_DoesNotTouchSessions()
    {
        Set(wasAllowed: false, allowed: false);

        AssertUntouched();
    }

    [Test]
    public void UnchangedTrue_DoesNotTouchSessions()
    {
        Set(wasAllowed: true, allowed: true);

        AssertUntouched();
    }

    [Test]
    public void OffToOn_DoesNotTouchSessions()
    {
        Set(wasAllowed: false, allowed: true);

        AssertUntouched();
    }

    [Test]
    public void FlagOnToOff_WithoutAGravshipSession_ChangesNothing()
    {
        Probe("RemoveGravshipSessions");

        Set(wasAllowed: true, allowed: false);

        Assert.That(Probe("Describe"), Is.EqualTo("map1:Other;map2:Other;map3:Other;map4:"));
        Assert.That(Probe("Removed"), Is.EqualTo(""));
    }

    [Test]
    public void TheSessions_KnowWhetherTheyWaitBeforeTakeoff()
    {
        Assert.That(Probe("BeforeTakeoff"), Is.EqualTo("1=True;2=False;3=False"));
    }

    [Test]
    public void TakeoffBeganAt_ATileWithoutASession_ChangesNothing()
    {
        Probe("TakeoffBeganAt", 4);

        Assert.That(Probe("BeforeTakeoff"), Is.EqualTo("1=True;2=False;3=False"));
    }

    // An arrival at a tile whose session waits before takeoff does not open a second session there.
    [Test]
    public void OpeningAtATileWithASession_KeepsThatSession()
    {
        Probe("OpenOnArrival", 1);

        Assert.That(Probe("BeforeTakeoff"), Is.EqualTo("1=True;2=False;3=False"));
    }

    // The flag-off close removes each session as the picker cancel's CloseSessionAt does (RemoveSession, then
    // StopPausing).
    [Test]
    public void TheFlagOffClose_ClosesThroughTheSameCloseAsCloseSessionAt()
    {
        var closeAt = ClientSource.Calls(ClientSource.Method("Persistent/GravshipTravelSession.cs",
            "GravshipTravelUtils", "CloseSessionAt"));
        var flagOff = ClientSource.Calls(ClientSource.Method("Persistent/GravshipTravelSession.cs",
            "GravshipTravelUtils", "CloseEverySessionBeforeTakeoff"));

        Assert.That(closeAt, Does.Contain("Close"));
        Assert.That(flagOff, Does.Contain("Close"));
    }

    // Only OpenSessionAt creates a session, so every session says whether it waits before takeoff. A second factory
    // (MultiplayerMapComp.CreateGravshipTravelSession, unused) made sessions that never did (v0.1.1 backlog, plan U final
    // concern 4).
    [Test]
    public void OnlyOpenSessionAt_CreatesASession()
    {
        var clientDir = Path.GetDirectoryName(ClientSource.File("Persistent/GravshipTravelSession.cs"))!;
        var root = Path.GetDirectoryName(clientDir)!;
        var creators = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("new GravshipTravelSession("))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .ToList();

        Assert.That(creators, Is.EqualTo(new[] { "Persistent/GravshipTravelSession.cs" }));
        var open = ClientSource.Method("Persistent/GravshipTravelSession.cs", "GravshipTravelUtils", "OpenSessionAt");
        Assert.That(open.ToString(), Does.Contain("new GravshipTravelSession(map)"));
    }

    [Test]
    public void TheWorldCommand_HandsTheTransitionToTheSessions()
    {
        var execute = ClientSource.Method("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp", "ExecuteCmd")
            .ToString();

        var before = execute.IndexOf("var wasAllowed = Multiplayer.GameComp.unsafeActionsAllowed;", StringComparison.Ordinal);
        var set = execute.IndexOf("Multiplayer.GameComp.unsafeActionsAllowed = data.ReadBool();", StringComparison.Ordinal);
        var hand = execute.IndexOf(
            "Persistent.GravshipTravelUtils.OnUnsafeActionsSet(wasAllowed, Multiplayer.GameComp.unsafeActionsAllowed);",
            StringComparison.Ordinal);
        Assert.That(before, Is.GreaterThanOrEqualTo(0), "the value before the command is kept");
        Assert.That(set, Is.GreaterThan(before), "then the command sets the flag");
        Assert.That(hand, Is.GreaterThan(set), "then the sessions get both values");
    }

    private void AssertUntouched()
    {
        Assert.That(Probe("Describe"),
            Is.EqualTo("map1:Gravship@1,Other;map2:Gravship@2,Other;map3:Gravship@3,Other;map4:"));
        Assert.That(Probe("Removed"), Is.EqualTo(""));
        Assert.That(Probe("Pausing"), Is.EqualTo("map1=True;map2=True;map3=True;map4=False"));
    }

    private void Set(bool wasAllowed, bool allowed) =>
        asm.GetType("Multiplayer.Client.Persistent.GravshipTravelUtils")!
            .GetMethod("OnUnsafeActionsSet", BindingFlags.Static | BindingFlags.Public)!
            .Invoke(null, [wasAllowed, allowed]);

    private object? Probe(string method, params object?[] args) =>
        asm.GetType("Probe.Game")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

    // Stand-ins for what GravshipTravelSession.cs reads. The session manager keeps its sessions in a list as the client's
    // SessionManager does (AllSessions, AddSession, RemoveSession with PostRemoveSession). MpComp finds the comp by map
    // as Util/Extensions.cs:49-50 does. MapParentAt finds the map at a tile.
    private const string StandIns =
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace Verse
        {
            public class Map
            {
                public string name;
                public RimWorld.Planet.PlanetTile Tile;
            }

            public class FloatMenuOption { }

            public class TaggedString
            {
                public string RawText;
            }

            public static class TranslatorStandIns
            {
                public static TaggedString Translate(this string key) => new TaggedString { RawText = key };
            }

            public class Window { public void Close() { } }

            public class WindowStack { public List<Window> Windows = new List<Window>(); }

            public static class Find
            {
                public static WindowStack WindowStack = new WindowStack();
                public static RimWorld.Planet.WorldObjectsHolder WorldObjects = new RimWorld.Planet.WorldObjectsHolder();
                // No picker is open in these tests (LaunchPickerSessionTest covers the picker).
                public static RimWorld.Planet.TilePicker TilePicker;
                public static RimWorld.Planet.World World = new RimWorld.Planet.World();
            }
        }

        namespace RimWorld
        {
            public class ColonistBar { public class Entry { } }

            public class Dialog_MessageBox : Verse.Window
            {
                public Verse.TaggedString text;
                public Action buttonAAction;
            }

            public class Building_GravEngine { public Verse.Map Map; }

            public class CompPilotConsole { public Building_GravEngine engine; }
        }

        namespace RimWorld.Planet
        {
            public struct PlanetTile
            {
                public int id;
                public PlanetTile(int id) { this.id = id; }
                public static bool operator ==(PlanetTile a, PlanetTile b) => a.id == b.id;
                public static bool operator !=(PlanetTile a, PlanetTile b) => a.id != b.id;
                public override bool Equals(object o) => o is PlanetTile t && t.id == id;
                public override int GetHashCode() => id;
            }

            public class MapParent { public Verse.Map Map; }

            public enum WorldRenderMode { None, Planet }

            public class WorldRenderer { public WorldRenderMode wantedMode; }

            public class World { public WorldRenderer renderer = new WorldRenderer(); }

            public class TilePicker
            {
                public Func<PlanetTile, bool> validator;
                public Action<PlanetTile> tileChosen;
                public Action noTileChosen;
                public Action onGuiAction;
                public Action onUpdateAction;
                public bool Active;
                public bool ForGravship;
                public void StopTargetingInt() => Active = false;
            }

            public class WorldObjectsHolder
            {
                public List<Verse.Map> maps = new List<Verse.Map>();
                public MapParent MapParentAt(PlanetTile tile) =>
                    new MapParent { Map = maps.FirstOrDefault(m => m.Tile == tile) };
            }
        }

        namespace Multiplayer.API
        {
            public abstract class Session
            {
                protected Session(Verse.Map map) { }
                public virtual Verse.Map Map => null;
                public virtual bool IsCurrentlyPausing(Verse.Map map) => false;
                public virtual Verse.FloatMenuOption GetBlockingWindowOptions(RimWorld.ColonistBar.Entry entry) => null;
                public virtual void PostRemoveSession() { }
            }
        }

        namespace Multiplayer.Common.Networking.Packet
        {
            public record struct ClientFreezePacket(bool freeze);
        }

        namespace Multiplayer.Client.Patches
        {
            public static class PatchTickmanagerPlayerCanControlGetter
            {
                public static void ResetLandingMessageFlag() { }
            }
        }

        namespace Multiplayer.Client.Persistent
        {
            public class SessionManager
            {
                private readonly List<global::Multiplayer.API.Session> sessions = new List<global::Multiplayer.API.Session>();
                public IReadOnlyList<global::Multiplayer.API.Session> AllSessions => sessions.AsReadOnly();
                public bool AddSession(global::Multiplayer.API.Session session) { sessions.Add(session); return true; }

                public bool RemoveSession(global::Multiplayer.API.Session session)
                {
                    if (!sessions.Remove(session)) return false;
                    session.PostRemoveSession();
                    Probe.Game.removed.Add(session);
                    return true;
                }
            }

            public class OtherSession : global::Multiplayer.API.Session
            {
                public OtherSession(Verse.Map map) : base(map) { }
            }
        }

        namespace Multiplayer.Client
        {
            public class Connection { public void Send(object packet) { } }

            public class MultiplayerMapComp
            {
                public Verse.Map map;
                public Persistent.SessionManager sessionManager = new Persistent.SessionManager();
            }

            public class MultiplayerGame { public List<MultiplayerMapComp> mapComps = new List<MultiplayerMapComp>(); }

            public static class Multiplayer
            {
                public static MultiplayerGame game;
                public static Connection Client = new Connection();
            }

            public static class Extensions
            {
                public static MultiplayerMapComp MpComp(this Verse.Map map) =>
                    Multiplayer.game?.mapComps?.FirstOrDefault(t => t.map == map);
            }
        }

        namespace Probe
        {
            using Verse;
            using RimWorld.Planet;
            using Multiplayer.Client;
            using Multiplayer.Client.Persistent;
            using MP = global::Multiplayer.Client.Multiplayer;

            public static class Game
            {
                public static List<global::Multiplayer.API.Session> removed = new List<global::Multiplayer.API.Session>();
                private static List<Map> maps;

                // The sessions open the way the client's patches open them (GravshipTravelSessionPatches.cs): the
                // pre-launch confirmation and the picker before takeoff, InitiateTakeoff marks the takeoff, an arrival at
                // the destination opens the landing session.
                public static void Reset()
                {
                    removed.Clear();
                    MP.game = new MultiplayerGame();
                    Find.WorldObjects = new WorldObjectsHolder();
                    maps = new List<Map>();
                    for (var i = 1; i <= 4; i++)
                    {
                        var map = new Map { name = "map" + i, Tile = new PlanetTile(i) };
                        maps.Add(map);
                        Find.WorldObjects.maps.Add(map);
                        MP.game.mapComps.Add(new MultiplayerMapComp { map = map });
                    }

                    OpenBeforeTakeoff(1);
                    OpenBeforeTakeoff(2);
                    TakeoffBeganAt(2);
                    OpenOnArrival(3);
                    for (var i = 1; i <= 3; i++)
                        MP.game.mapComps[i - 1].sessionManager.AddSession(new OtherSession(maps[i - 1]));
                }

                public static void OpenBeforeTakeoff(int tile) =>
                    GravshipTravelUtils.OpenSessionAt(new PlanetTile(tile), beforeTakeoff: true);

                public static void OpenOnArrival(int tile) =>
                    GravshipTravelUtils.OpenSessionAt(new PlanetTile(tile), beforeTakeoff: false);

                public static void TakeoffBeganAt(int tile) => GravshipTravelUtils.TakeoffBeganAt(new PlanetTile(tile));

                public static void RemoveGravshipSessions()
                {
                    foreach (var comp in MP.game.mapComps)
                    foreach (var session in comp.sessionManager.AllSessions.OfType<GravshipTravelSession>().ToList())
                        comp.sessionManager.RemoveSession(session);
                    removed.Clear();
                }

                private static string Name(global::Multiplayer.API.Session s) =>
                    s is GravshipTravelSession g ? "Gravship@" + g.InitialTile.id : "Other";

                public static string Describe() =>
                    string.Join(";", MP.game.mapComps.Select(c =>
                        c.map.name + ":" + string.Join(",", c.sessionManager.AllSessions.Select(Name))));

                public static string BeforeTakeoff() =>
                    string.Join(";", MP.game.mapComps.SelectMany(c => c.sessionManager.AllSessions)
                        .OfType<GravshipTravelSession>().Select(s => s.InitialTile.id + "=" + s.BeforeTakeoff));

                // A removed gravship session must also stop pausing its map.
                public static string Removed() =>
                    string.Join(";", removed.Select(s =>
                        Name(s) + "|paused=" + maps.Any(m => s.IsCurrentlyPausing(m))));

                public static string Pausing() =>
                    string.Join(";", maps.Select(m =>
                        m.name + "=" + MP.game.mapComps.SelectMany(c => c.sessionManager.AllSessions)
                            .Any(s => s.IsCurrentlyPausing(m))));
            }
        }
        """;
}

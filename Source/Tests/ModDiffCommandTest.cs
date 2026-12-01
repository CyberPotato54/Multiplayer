using System.IO.Compression;
using System.Text;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// mods diff: the command around the pure report.
[TestFixture]
public class ModDiffCommandTest
{
    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private PlannedModList planned = null!;
    private PrivateRecordingChatSource console = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        server = Worlds.WithHistory(dir.Path);
        server.modPin = new ModPin(server, dir.Path);
        planned = server.plannedMods = new PlannedModList(server, dir.Path);
        server.auditor = new Multiplayer.Server.Ops.WorldAuditor();
        console = new PrivateRecordingChatSource();
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private void Run(IChatSource source, string line) => server.HandleChatCommand(source, line);

    private void WritePlanned(params string[] ids)
    {
        File.WriteAllText(planned.FilePath, "<ModsConfigData><activeMods>" + string.Concat(ids.Select(i => $"<li>{i}</li>")) +
                                            "</activeMods></ModsConfigData>");
        planned.Load();
    }

    private static ClientInitDataPacket.ModData Mod(string name, string id, params string[] files) =>
        new()
        {
            name = name, packageIdNonUnique = id,
            files = files.Select(f => new ClientInitDataPacket.ModFile { path = f, assemblyVersion = "", fileVersion = "", productVersion = "" }).ToList(),
        };

    private void SetMods(params ClientInitDataPacket.ModData[] mods) =>
        server.SetInitData(new ServerInitData(ClientInitDataPacket.ModData.ListBinder.Serialize(mods.ToList()), false, "1.6.4633",
            [], [], default, new Dictionary<string, DefInfo> { ["ThingDef"] = new() { count = 3, hash = 7 } }));

    private static byte[] Gz(string xml)
    {
        using var raw = new MemoryStream();
        using (var gz = new GZipStream(raw, CompressionLevel.Optimal, true))
        {
            var bytes = new UTF8Encoding(false).GetBytes(xml);
            gz.Write(bytes, 0, bytes.Length);
        }
        return raw.ToArray();
    }

    private void WaitForLines()
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (console.Messages.Count < 2 && DateTime.UtcNow < until)
        {
            Thread.Sleep(20);
            server.queue.RunQueue(ServerLog.Error);
        }
        server.queue.RunQueue(ServerLog.Error);
    }

    [Test]
    public void WithoutAPlannedList_OrAReference_ItSaysSo()
    {
        Run(console, "mods diff");
        Assert.That(console.Failures, Is.EqualTo(new[]
            { "Planned list: none. Copy the exported mod list to /data/modlist-planned.xml, then run mods plan reload." }));

        WritePlanned("ludeon.rimworld");
        console.Failures.Clear();
        Run(console, "mods diff");
        Assert.That(console.Failures, Is.EqualTo(new[] { "Mod reference: none yet." }));
    }

    [Test]
    public void ANonAdminPlayer_IsRefused_AndUsageIsChecked()
    {
        var guest = AccountTestPlayers.AddPlaying(server, "gwen", true, false);
        Run(guest, "mods diff");
        Assert.That(AccountTestPlayers.Conn(guest).ChatMessages, Is.EqualTo(new[] { "No permission" }));

        Run(console, "mods diff now");
        Assert.That(console.Failures, Is.EqualTo(new[] { "Usage: mods diff" }));
    }

    [Test]
    public void TheUsageOfMods_ListsDiff()
    {
        Assert.That(server.chatCmdManager.TryGetCommandInfo("mods", out var info), Is.True);
        Assert.That(info!.Usage, Does.Contain("mods diff"));
    }

    [Test]
    public void ABothListsServer_PrintsTheReport_WritesTheFile_AndFindsTheOldNamespaceInTheWorld()
    {
        SetMods(Mod("Core", "ludeon.rimworld"), Mod("Old Mod", "old.mod", "Assemblies/Old.Mod.dll"), Mod("Other Mod", "other.mod"));
        WritePlanned("ludeon.rimworld", "new.mod");
        server.worldData.savedGame = Gz("<savegame><game/></savegame>");
        server.worldData.sessionData = Gz("<s/>");
        server.worldData.mapData[0] = Gz("<li><things><thing Class=\"Old.Mod.Foo\"/><thing Class=\"Old.Mod.Bar\"/></things></li>");
        server.worldData.mapData[3] = Gz("<li><things/></li>");
        var pinBefore = File.Exists(server.modPin!.FilePath) ? File.ReadAllBytes(server.modPin.FilePath) : null;

        Run(console, "mods diff");
        Assert.That(console.Messages[0], Does.StartWith("Mods diff: working."));
        WaitForLines();

        var text = string.Join("\n", console.Messages);
        Assert.That(text, Does.Contain("Mods diff: pinned list (3 mods) against the planned list (2 mods)."));
        Assert.That(text, Does.Contain("Added (1): "));
        Assert.That(text, Does.Contain("Removed (2): Old Mod (old.mod), Other Mod (other.mod)"));
        Assert.That(text, Does.Contain("The newest stored world uses it in at least 2 places, in map 0."));
        Assert.That(text, Does.Contain("Def types of the pinned reference: 1,"));
        Assert.That(text, Does.Contain("Verdict: DO NOT SHIP"));
        Assert.That(File.ReadAllText(Path.Combine(dir.Path, "audit", "modsdiff.txt")), Does.Contain("Verdict: DO NOT SHIP"));
        var pinAfter = File.Exists(server.modPin.FilePath) ? File.ReadAllBytes(server.modPin.FilePath) : null;
        Assert.That(pinAfter, Is.EqualTo(pinBefore), "mods diff writes nothing to modpin.bin");
    }

    [Test]
    public void WithNoWorldInMemory_TheReportSaysSo()
    {
        SetMods(Mod("Core", "ludeon.rimworld"), Mod("Old Mod", "old.mod", "Assemblies/Old.Mod.dll"));
        WritePlanned("ludeon.rimworld");
        server.worldData.savedGame = null;
        server.worldData.sessionData = null;
        server.worldData.mapData.Clear();

        Run(console, "mods diff");
        WaitForLines();

        Assert.That(string.Join("\n", console.Messages), Does.Contain("the stored world could not be scanned (there is no world in memory)"));
    }

    [Test]
    public void TheCopyInTheAuditFolder_IsOwnerOnly_OnLinux()
    {
        SetMods(Mod("Core", "ludeon.rimworld"));
        WritePlanned("ludeon.rimworld");
        Run(console, "mods diff");
        WaitForLines();
        var file = Path.Combine(dir.Path, "audit", "modsdiff.txt");
        Assert.That(File.Exists(file), Is.True);
        if (!OperatingSystem.IsWindows())
            Assert.That(File.GetUnixFileMode(file), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void AnUnreadableWorld_SaysItCouldNotBeScanned_AndTheVerdictStaysCheckFirst()
    {
        SetMods(Mod("Core", "ludeon.rimworld"), Mod("Old Mod", "old.mod", "Assemblies/Old.Mod.dll"));
        WritePlanned("ludeon.rimworld");

        Run(console, "mods diff");
        WaitForLines();

        var text = string.Join("\n", console.Messages);
        Assert.That(text, Does.Contain("Old Mod: the stored world could not be scanned"));
        Assert.That(text, Does.Contain("Verdict: CHECK FIRST"));
    }
}

using Multiplayer.Common;

namespace Tests;

// Plan M task 7: mods status shows the planned list, mods plan reload and mods plan clear.
[TestFixture]
public class PlannedModsCommandTest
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
        server = TestServers.Standalone(dir.Path);
        server.modPin = new ModPin(server, dir.Path);
        planned = server.plannedMods = new PlannedModList(server, dir.Path);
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

    private void WritePlanned(params string[] ids) =>
        File.WriteAllText(planned.FilePath, "<ModsConfigData><activeMods>" +
                                            string.Concat(ids.Select(i => $"<li>{i}</li>")) +
                                            "</activeMods></ModsConfigData>");

    [Test]
    public void Status_AddsThePlannedLines_OnlyWhenThereIsAPlannedList()
    {
        Run(console, "mods status");
        Assert.That(console.Messages, Is.EqualTo(new[] { "Mod reference: none yet." }));

        WritePlanned("ludeon.rimworld", "example.alpha");
        planned.Load();
        console.Messages.Clear();
        Run(console, "mods status");

        var expected = new[] { "Mod reference: none yet." }.Concat(planned.StatusLines()).ToArray();
        Assert.That(planned.StatusLines(), Is.Not.Empty);
        Assert.That(console.Messages, Is.EqualTo(expected));
    }

    [Test]
    public void Status_ShowsTheRefusal_WhenTheFileWasRefused()
    {
        File.WriteAllText(planned.FilePath, "this is not xml");
        planned.Load();
        Assert.That(planned.Refusal, Is.Not.Null);

        Run(console, "mods status");

        Assert.That(console.Messages, Is.EqualTo(new[] { "Mod reference: none yet." }.Concat(planned.StatusLines())));
        Assert.That(console.Messages[1], Does.StartWith("Planned list: modlist-planned.xml was refused:"));
    }

    [Test]
    public void PlanReload_ByTheConsole_ReadsTheFile()
    {
        Run(console, "mods plan reload");
        Assert.That(console.Messages, Is.EqualTo(new[]
            { "Planned list: none. Copy the exported mod list to /data/modlist-planned.xml." }));
        Assert.That(planned.Present, Is.False);

        console.Messages.Clear();
        WritePlanned("ludeon.rimworld", "example.alpha");
        Run(console, "mods plan reload");

        Assert.That(planned.Present, Is.True);
        Assert.That(console.Messages, Is.EqualTo(planned.StatusLines()));
        Assert.That(console.Failures, Is.Empty);
    }

    [Test]
    public void PlanClear_ByAnAdmin_RemovesIt()
    {
        WritePlanned("ludeon.rimworld", "example.alpha");
        planned.Load();
        Assert.That(planned.Present, Is.True);
        var dylan = AccountTestPlayers.AddPlaying(server, "dylan", true, true);

        Run(dylan, "mods plan clear");

        Assert.That(AccountTestPlayers.Conn(dylan).ChatMessages, Is.EqualTo(new[] { "Removed the planned list." }));
        Assert.That(planned.Present, Is.False);
        Assert.That(File.Exists(planned.FilePath), Is.False);
    }

    [Test]
    public void PlanClear_WhenTheFileStays_Fails()
    {
        // A directory at the file's path makes File.Delete throw.
        Directory.CreateDirectory(planned.FilePath);
        File.WriteAllText(Path.Combine(planned.FilePath, "keep"), "x");

        Run(console, "mods plan clear");

        Assert.That(console.Messages, Is.EqualTo(new[]
            { "Could not remove the planned list. The server log says why." }));
        Assert.That(console.Failures.Count, Is.EqualTo(1));
    }

    [Test]
    public void Plan_ByAPlayer_IsRefused()
    {
        WritePlanned("ludeon.rimworld", "example.alpha");
        planned.Load();
        var anna = AccountTestPlayers.AddPlaying(server, "anna", true, false);

        Run(anna, "mods plan clear");
        Run(anna, "mods plan reload");

        Assert.That(AccountTestPlayers.Conn(anna).ChatMessages, Is.EqualTo(new[] { "No permission", "No permission" }));
        Assert.That(planned.Present, Is.True);
        Assert.That(File.Exists(planned.FilePath), Is.True);
    }

    [TestCase("mods plan")]
    [TestCase("mods plan go")]
    [TestCase("mods plan reload x")]
    public void Plan_WithABadWord_IsUsage(string line)
    {
        Run(console, line);
        Assert.That(console.Messages, Is.EqualTo(new[] { "Usage: mods plan reload | mods plan clear" }));
        Assert.That(console.Failures.Count, Is.EqualTo(1));
    }

    [Test]
    public void Plan_OnAHostedServer_IsRefused()
    {
        server = TestServers.Hosted("host");
        var source = new PrivateRecordingChatSource();
        Run(source, "mods plan reload");
        Assert.That(source.Messages, Is.EqualTo(new[] { "Only available on a standalone server." }));
        Assert.That(source.Failures.Count, Is.EqualTo(1));
    }
}

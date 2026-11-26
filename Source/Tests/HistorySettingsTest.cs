using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class HistorySettingsTest
{
    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private const string SpecBlock =
        "[history]\nkeepRecent = 10\nkeepHourly = 6\nkeepDaily = 14\nmaxTotalMiB = 2048\nminFreeMiB = 512\n\n" +
        "[mods]\npin = \"On\"\n\n[evidence]\nmaxIncidents = 20\nmaxTotalMiB = 128\n";

    private static SettingsRead Read(string toml) => SettingsFile.Read(toml);

    private static HistorySettings History(string toml)
    {
        var r = Read(toml);
        Assert.That(r.Problem, Is.Null);
        return r.Tables.History;
    }

    private static void AssertProblem(string toml, string? table, string? key, SettingsProblemKind kind)
    {
        var p = Read(toml).Problem;
        Assert.That(p, Is.Not.Null);
        Assert.That((p!.Table, p.Key, p.Kind), Is.EqualTo((table, key, kind)));
    }

    private static string FindExample()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "deploy", "settings.example.toml")))
            dir = Path.GetDirectoryName(dir);
        Assert.That(dir, Is.Not.Null);
        return File.ReadAllText(Path.Combine(dir!, "deploy", "settings.example.toml"));
    }

    [Test]
    public void NoTables_GiveTheDefaults()
    {
        var s = History("");
        Assert.That(s, Is.EqualTo(HistorySettings.Default));
        Assert.That(s, Is.SameAs(HistorySettings.Default));
        Assert.That(s.History.KeepRecent, Is.EqualTo(10));
        Assert.That(s.History.SaveRequestMinSeconds, Is.EqualTo(120));
        Assert.That(s.History.TravelSaveMinSeconds, Is.EqualTo(300));
        Assert.That(s.History.AutosaveMinutes, Is.EqualTo(0));
        Assert.That(s.Mods.Pin, Is.EqualTo(PinMode.Off));
        Assert.That(s.Evidence.MaxPerHour, Is.EqualTo(6));
        Assert.That(s.History.Enabled && s.Evidence.Enabled && s.History.RollbackFromChat, Is.True);
    }

    [Test]
    public void EveryKey_IsRead()
    {
        var s = History(
            "[history]\nenabled = false\nkeepRecent = 3\nkeepHourly = 4\nkeepDaily = 5\nmaxTotalMiB = 4096\n" +
            "minFreeMiB = 100\nsaveRequestMinSeconds = 7\ntravelSaveMinSeconds = 8\nrollbackFromChat = false\njoinPointTimeoutSeconds = 120\n" +
            "autosaveMinutes = 9\n" +
            "[mods]\npin = \"On\"\narmMinutes = 3\n" +
            "[evidence]\nenabled = false\nmaxIncidents = 4\nmaxTotalMiB = 9\nmaxPerHour = 2\n");
        Assert.That(s.History, Is.EqualTo(new HistoryOptions
        {
            Enabled = false, KeepRecent = 3, KeepHourly = 4, KeepDaily = 5, MaxTotalMiB = 4096, MinFreeMiB = 100,
            SaveRequestMinSeconds = 7, TravelSaveMinSeconds = 8, RollbackFromChat = false, JoinPointTimeoutSeconds = 120,
            AutosaveMinutes = 9
        }));
        Assert.That(s.Mods, Is.EqualTo(new ModsOptions { Pin = PinMode.On, ArmMinutes = 3 }));
        Assert.That(s.Evidence, Is.EqualTo(new EvidenceOptions
            { Enabled = false, MaxIncidents = 4, MaxTotalMiB = 9, MaxPerHour = 2 }));
    }

    [Test]
    public void ExampleBlock_LoadsThroughTheWholeFileReader()
    {
        var s = History("gameName = \"T\"\ndirect = true\n\n" + SpecBlock);
        Assert.That((s.History.KeepRecent, s.History.KeepHourly, s.History.KeepDaily, s.History.MaxTotalMiB,
            s.History.MinFreeMiB), Is.EqualTo((10, 6, 14, 2048, 512)));
        Assert.That(s.Mods.Pin, Is.EqualTo(PinMode.On));
        Assert.That((s.Evidence.MaxIncidents, s.Evidence.MaxTotalMiB), Is.EqualTo((20, 128)));
    }

    [Test]
    public void ExampleFile_LoadsThroughTheWholeFileReader()
    {
        var s = History(FindExample());
        // The example holds the safe setup since v0.1.0 (final sweep M-2): the pin is on.
        Assert.That(s.Mods.Pin, Is.EqualTo(PinMode.On));
        Assert.That(s.History.KeepRecent, Is.EqualTo(10));
    }

    // Item 8a: the template keeps today's cadence (the clients' own autosave, one in-game day) and lists the server's
    // autosave as off. The live switch sets both keys in one edit and restarts the server.
    [Test]
    public void ExampleFile_KeepsTheServerAutosaveOff()
    {
        var text = FindExample();
        var read = Read(text);
        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.History.History.AutosaveMinutes, Is.EqualTo(0));
        Assert.That(read.Flat.autosaveInterval, Is.EqualTo(1f));
        Assert.That(text.Replace("\r\n", "\n"), Does.Contain("\nautosaveMinutes = 0\n"));
    }

    [TestCase("history", "keepRecent", 1)] [TestCase("history", "keepRecent", 101)]
    [TestCase("history", "keepHourly", -1)] [TestCase("history", "keepHourly", 169)]
    [TestCase("history", "keepDaily", -1)] [TestCase("history", "keepDaily", 366)]
    [TestCase("history", "maxTotalMiB", 127)] [TestCase("history", "maxTotalMiB", 1048577)]
    [TestCase("history", "minFreeMiB", -1)] [TestCase("history", "minFreeMiB", 1048577)]
    [TestCase("history", "saveRequestMinSeconds", -1)] [TestCase("history", "saveRequestMinSeconds", 3601)]
    [TestCase("history", "travelSaveMinSeconds", -1)] [TestCase("history", "travelSaveMinSeconds", 3601)]
    [TestCase("history", "joinPointTimeoutSeconds", 59)] [TestCase("history", "joinPointTimeoutSeconds", 3601)]
    [TestCase("history", "autosaveMinutes", -1)] [TestCase("history", "autosaveMinutes", 121)]
    [TestCase("mods", "armMinutes", 0)] [TestCase("mods", "armMinutes", 61)]
    [TestCase("evidence", "maxIncidents", 0)] [TestCase("evidence", "maxIncidents", 201)]
    [TestCase("evidence", "maxTotalMiB", 0)] [TestCase("evidence", "maxTotalMiB", 4097)]
    [TestCase("evidence", "maxPerHour", 0)] [TestCase("evidence", "maxPerHour", 61)]
    public void OutOfRange_IsRefused_NamingTableAndKey(string table, string key, int value) =>
        AssertProblem($"[{table}]\n{key} = {value}\n", table, key, SettingsProblemKind.OutOfRange);

    [Test]
    public void JoinPointTimeoutSeconds_DefaultIs900() =>
        Assert.That(HistorySettings.Default.History.JoinPointTimeoutSeconds, Is.EqualTo(900));

    [Test]
    public void UnknownKey_IsAnError() =>
        AssertProblem("[history]\nkeepWeekly = 3\n", "history", null, SettingsProblemKind.UnknownKey);

    [Test]
    public void UnknownTable_IsAnError() =>
        AssertProblem("[histroy]\nkeepRecent = 3\n", null, null, SettingsProblemKind.UnknownTable);

    [Test]
    public void Pin_OtherWord_IsNotAllowed() =>
        AssertProblem("[mods]\npin = \"Maybe\"\n", "mods", "pin", SettingsProblemKind.ValueNotAllowed);

    [TestCase("on", PinMode.On)] [TestCase("ON", PinMode.On)] [TestCase("Off", PinMode.Off)]
    public void Pin_InAnyLetterCase(string text, PinMode expected) =>
        Assert.That(History($"[mods]\npin = \"{text}\"\n").Mods.Pin, Is.EqualTo(expected));

    [Test]
    public void BudgetWarning_UnderTheDailyTierAtTheLargestSize()
    {
        var s = HistorySettings.Default with { History = new HistoryOptions { KeepDaily = 14, MaxTotalMiB = 1151 } };
        Assert.That(s.BudgetWarning(), Is.EqualTo("History: maxTotalMiB = 1151 is under (keepDaily + 4) x 64 = 1152 MiB. " +
            "At the largest generation size the daily generations and restore points alone could fill it, and new " +
            "generations would not be kept."));
        Assert.That((s with { History = s.History with { MaxTotalMiB = 1152 } }).BudgetWarning(), Is.Null);
    }

    [TestCase(0)] [TestCase(1)] [TestCase(10)] [TestCase(120)]
    public void AutosaveMinutes_FromZeroTo120_IsRead(int minutes) =>
        Assert.That(History($"[history]\nautosaveMinutes = {minutes}\n").History.AutosaveMinutes, Is.EqualTo(minutes));

    private static HistorySettings WithAutosave(int minutes) =>
        HistorySettings.Default with { History = new HistoryOptions { AutosaveMinutes = minutes } };

    [Test]
    public void AutosaveWarning_WhenTheServerAndTheClientsBothAutosave()
    {
        Assert.That(WithAutosave(10).AutosaveWarning(1f), Is.EqualTo(
            "Two autosaves are on: [history] autosaveMinutes = 10 makes the server's autosave, and autosaveInterval = " +
            "1.0 keeps every client's own autosave. Set autosaveInterval = 0 in settings.toml and restart the server."));
        Assert.That(WithAutosave(2).AutosaveWarning(0.5f), Does.Contain("autosaveMinutes = 2 ").And
            .Contain("autosaveInterval = 0.5 "));
    }

    [Test]
    public void AutosaveWarning_NoneWhenEitherIsOff()
    {
        Assert.That(WithAutosave(0).AutosaveWarning(1f), Is.Null);
        Assert.That(WithAutosave(10).AutosaveWarning(0f), Is.Null);
        Assert.That(WithAutosave(0).AutosaveWarning(0f), Is.Null);
    }

    [Test]
    public void Of_ReadsTheServersCurrentSettings()
    {
        var server = TestServers.Hosted("host");
        var x = HistorySettings.Default with { History = new HistoryOptions { KeepRecent = 5 } };
        HistoryTestSettings.Set(server, x);
        Assert.That(HistorySettings.Of(server), Is.SameAs(x));
    }
}

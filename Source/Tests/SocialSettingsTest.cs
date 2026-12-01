using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class SocialSettingsTest
{
    private static SettingsRead Read(string toml) => SettingsFile.Read(toml);

    [TearDown]
    public void TearDown() => MultiplayerServer.instance = null;

    [Test]
    public void MissingTable_GivesTheSharedDefault()
    {
        var read = Read("gameName = \"T\"\n");
        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.Social, Is.SameAs(SocialSettings.Default));
        AssertDefaults(SocialSettings.Default);
    }

    private static void AssertDefaults(SocialSettings s)
    {
        Assert.That(s.Reveal, Is.EqualTo(StatusReveal.Counts));
        Assert.That(s.StatusMessage, Is.False);
        Assert.That(s.ChronicleDay, Is.EqualTo(DayOfWeek.Sunday));
        Assert.That(s.ChronicleHourUtc, Is.EqualTo(18));
    }

    [Test]
    public void EmptyTable_GivesTheDefaultValues()
    {
        var read = Read("[social]\n");
        Assert.That(read.Problem, Is.Null);
        AssertDefaults(read.Tables.Social);
    }

    [Test]
    public void EveryKey_IsRead()
    {
        var read = Read("[social]\nstatusReveal = \"state\"\nstatusMessage = true\nchronicleDay = \"fri\"\nchronicleHourUtc = 7\n");
        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.Social.Reveal, Is.EqualTo(StatusReveal.State));
        Assert.That(read.Tables.Social.StatusMessage, Is.True);
        Assert.That(read.Tables.Social.ChronicleDay, Is.EqualTo(DayOfWeek.Friday));
        Assert.That(read.Tables.Social.ChronicleHourUtc, Is.EqualTo(7));
    }

    [TestCase("counts", StatusReveal.Counts)]
    [TestCase("state", StatusReveal.State)]
    [TestCase("off", StatusReveal.Off)]
    public void StatusReveal_AcceptsTheThreeLevels(string text, StatusReveal expected)
    {
        var read = Read($"[social]\nstatusReveal = \"{text}\"\n");
        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.Social.Reveal, Is.EqualTo(expected));
    }

    [TestCase("Sun", DayOfWeek.Sunday)]
    [TestCase("FRI", DayOfWeek.Friday)]
    [TestCase("mon", DayOfWeek.Monday)]
    [TestCase("tue", DayOfWeek.Tuesday)]
    [TestCase("wed", DayOfWeek.Wednesday)]
    [TestCase("thu", DayOfWeek.Thursday)]
    [TestCase("fri", DayOfWeek.Friday)]
    [TestCase("sat", DayOfWeek.Saturday)]
    [TestCase("sun", DayOfWeek.Sunday)]
    public void ChronicleDay_AcceptsMonToSun(string text, DayOfWeek expected)
    {
        var read = Read($"[social]\nchronicleDay = \"{text}\"\n");
        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.Social.ChronicleDay, Is.EqualTo(expected));
    }

    [TestCase("statusReveal = \"names\"", "statusReveal", SettingsProblemKind.ValueNotAllowed)]
    [TestCase("statusReveal = 3", "statusReveal", SettingsProblemKind.WrongType)]
    [TestCase("chronicleDay = \"monday\"", "chronicleDay", SettingsProblemKind.ValueNotAllowed)]
    [TestCase("chronicleDay = 1", "chronicleDay", SettingsProblemKind.WrongType)]
    [TestCase("chronicleHourUtc = 24", "chronicleHourUtc", SettingsProblemKind.OutOfRange)]
    [TestCase("chronicleHourUtc = -1", "chronicleHourUtc", SettingsProblemKind.OutOfRange)]
    [TestCase("statusMessage = \"yes\"", "statusMessage", SettingsProblemKind.WrongType)]
    public void InvalidValue_IsAProblemThatNamesTheKey(string line, string key, SettingsProblemKind kind)
    {
        var read = Read("[social]\n" + line + "\n");
        Assert.That(read.Problem, Is.Not.Null);
        Assert.That((read.Problem!.Kind, read.Problem.Table, read.Problem.Key), Is.EqualTo((kind, "social", key)));
    }

    [Test]
    public void ChronicleHour_AcceptsTheEdges()
    {
        Assert.That(Read("[social]\nchronicleHourUtc = 0\n").Tables.Social.ChronicleHourUtc, Is.EqualTo(0));
        Assert.That(Read("[social]\nchronicleHourUtc = 23\n").Tables.Social.ChronicleHourUtc, Is.EqualTo(23));
    }

    [Test]
    public void UnknownKey_IsAProblemThatNamesTheFileAndKeyButNoValue()
    {
        var read = Read("[social]\nsecretValue123 = \"hunter2\"\n");
        Assert.That(read.Problem, Is.Not.Null);
        Assert.That(read.Problem!.Kind, Is.EqualTo(SettingsProblemKind.UnknownKey));
        Assert.That(read.Problem.File, Is.EqualTo("settings.toml"));
        Assert.That(read.Problem.ToString(), Does.Not.Contain("hunter2"));
    }

    [Test]
    public void ASocialTableDoesNotDisturbTheOtherTables()
    {
        var read = Read("[desync]\nheal = false\n[social]\nchronicleHourUtc = 5\n");
        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.Desync.Heal, Is.False);
        Assert.That(read.Tables.Social.ChronicleHourUtc, Is.EqualTo(5));
    }

    [Test]
    public void TheExampleFile_HoldsTheDefaults()
    {
        var dir = TestContext.CurrentContext.TestDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "deploy", "settings.example.toml")))
            dir = Path.GetDirectoryName(dir);
        var read = Read(File.ReadAllText(Path.Combine(dir!, "deploy", "settings.example.toml")));
        Assert.That(read.Problem, Is.Null);
        AssertDefaults(read.Tables.Social);
    }

    [Test]
    public void DefaultWebhookEvents_HoldKnockAndPlans_ButNotTheQuietKinds()
    {
        var o = OpsSettings.Default;
        Assert.That(o.WantsEvent("knock.sent"), Is.True);
        Assert.That(o.WantsEvent("plan.created"), Is.True);
        Assert.That(o.WantsEvent("plan.reminder"), Is.True);
        Assert.That(o.WantsEvent("plan.cancelled"), Is.True);
        Assert.That(o.WantsEvent("distress.called"), Is.False);
        Assert.That(o.WantsEvent("chronicle.weekly"), Is.False);
        Assert.That(o.WantsEvent("board.posted"), Is.False);
    }

    [Test]
    public void OfServer_ReadsTheServersSettings()
    {
        var server = TestServers.Standalone();
        Assert.That(SocialSettings.Of(server), Is.SameAs(SocialSettings.Default));
        var custom = new SocialSettings { StatusMessage = true };
        server.standaloneSettings = new StandaloneSettings { Social = custom };
        Assert.That(SocialSettings.Of(server), Is.SameAs(custom));
    }
}

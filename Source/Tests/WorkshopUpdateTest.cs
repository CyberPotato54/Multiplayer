using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class WorkshopUpdateTest
{
    private static readonly DateTime Written = new(2026, 11, 22, 23, 0, 0, DateTimeKind.Utc);
    private static PendingJoin Sample => new("10.0.0.5:30502", "0.11.5+abc1234", "0.11.4+def5678", Written);

    [TestCase("0.11.5+abc1234; Mod moved to Steam Workshop: https://x/?id=1", "0.11.5+abc1234")]
    [TestCase("0.11.5+abc1234", "0.11.5+abc1234")]
    [TestCase("<b>0.11.5+abc</b>; hint", "b0.11.5+abc/b")]
    [TestCase("0.1.0+abc1234\nThis server runs RimWorld 1.7, and your build is for 1.6.", "0.1.0+abc1234")]
    [TestCase("0.1.0+abc1234; hint\nThis server runs RimWorld 1.7, and your build is for 1.6.", "0.1.0+abc1234")]
    [TestCase("", "")]
    [TestCase(null, "")]
    public void ServerBuildOf_TakesTheCleanedTextBeforeTheHint(string? version, string build) =>
        Assert.That(WorkshopUpdate.ServerBuildOf(version), Is.EqualTo(build));

    [TestCase(true, 5707, 5706, true)]
    // The fork's version line restarts at 0.1.0 with protocol 5708 (A242). A 0.11.5 client (5707) refused by a 0.1.0
    // server (5708) is offered Update now by protocol, whatever the simple versions say.
    [TestCase(true, 5708, 5707, true)]
    [TestCase(true, 5705, 5706, false)]
    [TestCase(true, 5706, 5706, false)]
    [TestCase(false, 5707, 5706, false)]
    // A server of another line is never fixed by updating the mod.
    [TestCase(true, 175710, 5710, false)]
    [TestCase(true, 175709, 5710, false)]
    [TestCase(true, 5710, 175710, false)]
    // Upstream numbers belong to no line: the rule above applies.
    [TestCase(true, 57, 50, true)]
    public void OffersUpdate_OnAProtocolRefusal_OnlyWhenTheServerIsNewer(bool workshop, int server, int client, bool offer) =>
        Assert.That(WorkshopUpdate.OffersUpdate(workshop, server, client), Is.EqualTo(offer));

    [TestCase("0.11.6+aaa1111", "0.11.5+bbb2222", BuildOrder.ServerNewer)]
    [TestCase("0.11.5+aaa1111", "0.11.6+bbb2222", BuildOrder.ClientNewer)]
    [TestCase("0.12.0+aaa1111", "0.11.9+bbb2222", BuildOrder.ServerNewer)]
    [TestCase("0.11.10", "0.11.9", BuildOrder.ServerNewer)]
    [TestCase("0.11.5+aaa1111", "0.11.5+bbb2222", BuildOrder.Unknown)]
    [TestCase("0.11.5", "0.11.5+bbb2222", BuildOrder.Unknown)]
    [TestCase("0.11.5+aaa1111", "0.11.5", BuildOrder.Unknown)]
    [TestCase("0.11.6", "0.11.5", BuildOrder.ServerNewer)]
    [TestCase("", "0.11.5+bbb2222", BuildOrder.Unknown)]
    [TestCase(null, "0.11.5+bbb2222", BuildOrder.Unknown)]
    [TestCase("dev", "0.11.5+bbb2222", BuildOrder.Unknown)]
    [TestCase("0.11.6+aaa1111", "", BuildOrder.Unknown)]
    [TestCase("0.11.6+aaa1111", null, BuildOrder.Unknown)]
    [TestCase("0.11.6+aaa1111", "dev", BuildOrder.Unknown)]
    [TestCase("+aaa1111", "0.11.5+bbb2222", BuildOrder.Unknown)]
    // T8b-a: a missing part counts as 0, so 0.11.5.0 is 0.11.5.
    [TestCase("0.11.5.0+aaa1111", "0.11.5+bbb2222", BuildOrder.Unknown)]
    [TestCase("0.11.5+aaa1111", "0.11.5.0+bbb2222", BuildOrder.Unknown)]
    [TestCase("0.11", "0.11.0", BuildOrder.Unknown)]
    [TestCase("0.11.5.1", "0.11.5", BuildOrder.ServerNewer)]
    [TestCase("0.11.5", "0.11.5.1", BuildOrder.ClientNewer)]
    public void OrderOf_ComparesTheSimpleVersions_AndIsUnknownOtherwise(string? server, string? local, BuildOrder order) =>
        Assert.That(WorkshopUpdate.OrderOf(server, local), Is.EqualTo(order));

    // Cleaning drops markup and control characters, so a newer version wrapped in them still parses.
    [Test]
    public void OrderOf_CleansTheServerSide_First()
    {
        Assert.That(WorkshopUpdate.OrderOf("\u0001<{0.11.6+aaa1111}>", "0.11.5+bbb2222"), Is.EqualTo(BuildOrder.ServerNewer));
        Assert.That(WorkshopUpdate.OrderOf("<0.11.6>+aaa1111; hint", "0.11.5+bbb2222"), Is.EqualTo(BuildOrder.ServerNewer));
    }

    // A whole tag leaves its letters after cleaning, so the build does not parse and the order stays unknown.
    [Test]
    public void OrderOf_IsUnknown_WhenATagsLettersStayInTheBuild() =>
        Assert.That(WorkshopUpdate.OrderOf("<b>0.11.6+aaa1111</b>", "0.11.5+bbb2222"), Is.EqualTo(BuildOrder.Unknown));

    private const string ServerRaw = "0.11.6+aaa1111";
    private const string Local = "0.11.5+bbb2222";

    [TestCase(BuildVerdict.Blocked)]
    [TestCase(BuildVerdict.Differs)]
    public void TheRule_ClientNewer_SaysTheServerIsBehind_WithoutUpdateNow(BuildVerdict verdict)
    {
        Assert.That(WorkshopUpdate.DifferenceText(true, BuildOrder.ClientNewer, false, ServerRaw, Local),
            Is.EqualTo(WorkshopTexts.ServerBehind + "\n" + VersionTexts.ServerAndYou(ServerRaw, Local)));
        Assert.That(WorkshopUpdate.OffersUpdate(true, verdict, BuildOrder.ClientNewer, false), Is.False);
    }

    [TestCase(BuildVerdict.Blocked)]
    [TestCase(BuildVerdict.Differs)]
    public void TheRule_ServerNewer_SaysTheServerIsNewer_WithUpdateNow(BuildVerdict verdict)
    {
        Assert.That(WorkshopUpdate.DifferenceText(true, BuildOrder.ServerNewer, false, ServerRaw, Local),
            Is.EqualTo(WorkshopTexts.Behind + "\n" + VersionTexts.ServerAndYou(ServerRaw, Local)));
        Assert.That(WorkshopUpdate.OffersUpdate(true, verdict, BuildOrder.ServerNewer, false), Is.True);
    }

    [TestCase(BuildVerdict.Blocked)]
    [TestCase(BuildVerdict.Differs)]
    public void TheRule_Unknown_SaysTheBuildsDiffer_WithUpdateNow(BuildVerdict verdict)
    {
        Assert.That(WorkshopUpdate.DifferenceText(true, BuildOrder.Unknown, false, ServerRaw, Local),
            Is.EqualTo(WorkshopTexts.Differs + "\n" + VersionTexts.ServerAndYou(ServerRaw, Local)));
        Assert.That(WorkshopUpdate.OffersUpdate(true, verdict, BuildOrder.Unknown, false), Is.True);
    }

    [TestCase(BuildOrder.ServerNewer, WorkshopTexts.Differs)]
    [TestCase(BuildOrder.Unknown, WorkshopTexts.Differs)]
    [TestCase(BuildOrder.ClientNewer, WorkshopTexts.ServerBehind)]
    public void TheRule_ABuildSteamLacks_NeverGetsUpdateNow_AndSaysDiffersUnlessClientNewer(BuildOrder order, string text)
    {
        Assert.That(WorkshopUpdate.DifferenceText(true, order, true, ServerRaw, Local),
            Is.EqualTo(text + "\n" + VersionTexts.ServerAndYou(ServerRaw, Local)));
        Assert.That(WorkshopUpdate.OffersUpdate(true, BuildVerdict.Blocked, order, true), Is.False);
        Assert.That(WorkshopUpdate.OffersUpdate(true, BuildVerdict.Differs, order, true), Is.False);
    }

    [TestCase(BuildOrder.ServerNewer)]
    [TestCase(BuildOrder.Unknown)]
    [TestCase(BuildOrder.ClientNewer)]
    public void TheRule_ALocalInstall_KeepsTodaysText_WithoutUpdateNow(BuildOrder order)
    {
        Assert.That(WorkshopUpdate.DifferenceText(false, order, false, "<b>" + ServerRaw, Local),
            Is.EqualTo(BuildCheck.BlockedText("<b>" + ServerRaw, Local)));
        Assert.That(WorkshopUpdate.DifferenceText(false, order, false, "", Local),
            Is.EqualTo(BuildCheck.BlockedText("", Local)));
        Assert.That(WorkshopUpdate.OffersUpdate(false, BuildVerdict.Blocked, order, false), Is.False);
        Assert.That(WorkshopUpdate.OffersUpdate(false, BuildVerdict.Differs, order, false), Is.False);
    }

    [TestCase(BuildOrder.ServerNewer)]
    [TestCase(BuildOrder.Unknown)]
    public void TheRule_SameBuild_GetsNoUpdateNow(BuildOrder order) =>
        Assert.That(WorkshopUpdate.OffersUpdate(true, BuildVerdict.Same, order, false), Is.False);

    // L8: a Workshop refusal keeps its text and names both builds, the server's cleaned or "an unnamed build".
    [TestCase(null)]
    [TestCase("")]
    public void DifferenceText_Workshop_NamesAnUnnamedServerBuild(string? server) =>
        Assert.That(WorkshopUpdate.DifferenceText(true, BuildOrder.Unknown, false, server, Local),
            Is.EqualTo(WorkshopTexts.Differs + "\nServer: an unnamed build · You: " + Local));

    [Test]
    public void DifferenceText_Workshop_CleansTheServerBuild() =>
        Assert.That(WorkshopUpdate.DifferenceText(true, BuildOrder.Unknown, false, "<b>0.11.6\n+aaa", Local),
            Is.EqualTo(WorkshopTexts.Differs + "\nServer: b0.11.6+aaa · You: " + Local));

    // L8: the protocol refusal for a Workshop install behind the server keeps its text and names both builds and both
    // protocols. The refusal's build hint is left out, the build cleaned.
    [Test]
    public void ProtocolBehindText_NamesBothBuildsAndProtocols()
    {
        Assert.That(WorkshopUpdate.ProtocolBehindText("0.1.0+aaa1111; Mod moved to Steam Workshop: https://x/?id=1", 5708, Local, 5707),
            Is.EqualTo(WorkshopTexts.Behind + "\nServer: 0.1.0+aaa1111 (protocol 5708) · You: " + Local + " (protocol 5707)"));
        Assert.That(WorkshopUpdate.ProtocolBehindText("<b>0.1.0+aaa1111", 5708, Local, 5707),
            Does.EndWith("Server: b0.1.0+aaa1111 (protocol 5708) · You: " + Local + " (protocol 5707)"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("; hint only")]
    public void ProtocolBehindText_NamesAnUnnamedServerBuild(string? refusal) =>
        Assert.That(WorkshopUpdate.ProtocolBehindText(refusal, 5708, Local, 5707),
            Is.EqualTo(WorkshopTexts.Behind + "\nServer: an unnamed build (protocol 5708) · You: " + Local + " (protocol 5707)"));

    [Test]
    public void Format_AndParse_RoundTrip()
    {
        var text = WorkshopUpdate.Format(Sample);
        Assert.That(text, Is.EqualTo(
            "connect=10.0.0.5:30502\nbuild=0.11.5+abc1234\nlocal=0.11.4+def5678\nwritten=2026-11-22T23:00:00.0000000Z\n"));
        Assert.That(WorkshopUpdate.Parse(text), Is.EqualTo(Sample));
    }

    [Test]
    public void Format_AndParse_KeepTheLocalBuild()
    {
        var pending = Sample with { LocalBuild = "0.10.0+local01" };
        Assert.That(WorkshopUpdate.Parse(WorkshopUpdate.Format(pending))!.LocalBuild, Is.EqualTo("0.10.0+local01"));
    }

    [Test]
    public void Format_RefusesANewlineInAValue()
    {
        Assert.Throws<ArgumentException>(() => WorkshopUpdate.Format(Sample with { Connect = "a\nb" }));
        Assert.Throws<ArgumentException>(() => WorkshopUpdate.Format(Sample with { ServerBuild = "a\rb" }));
        Assert.Throws<ArgumentException>(() => WorkshopUpdate.Format(Sample with { LocalBuild = "a\nb" }));
    }

    // T6-b: Parse accepts only a UTC time, so Format refuses any other kind and never writes a file Parse rejects.
    [TestCase(DateTimeKind.Local)]
    [TestCase(DateTimeKind.Unspecified)]
    public void Format_RefusesATimeThatIsNotUtc(DateTimeKind kind) =>
        Assert.Throws<ArgumentException>(() => WorkshopUpdate.Format(
            Sample with { WrittenUtc = DateTime.SpecifyKind(Written, kind) }));

    [TestCase("")]
    [TestCase("garbage")]
    [TestCase("connect=x\n")]
    [TestCase("connect=x\nbuild=y\n")]
    [TestCase("connect=x\nbuild=y\nlocal=z\n")]
    [TestCase("connect=x\nbuild=y\nwritten=2026-11-22T23:00:00.0000000Z\n")]
    [TestCase("connect=x\nbuild=y\nlocal=z\nwritten=yesterday\n")]
    [TestCase("connect=x\nbuild=y\nlocal=z\nwritten=2026-11-22T23:00:00\n")]
    [TestCase("connect=x\nbuild=y\nlocal=z\nwritten=2026-11-22T23:00:00+02:00\n")]
    [TestCase("\0\0\u0001=\n=\n==\n")]
    // T6-c: a pending join needs a server to join.
    [TestCase("connect=\nbuild=y\nlocal=z\nwritten=2026-11-22T23:00:00.0000000Z\n")]
    [TestCase("connect= \nbuild=y\nlocal=z\nwritten=2026-11-22T23:00:00.0000000Z\n")]
    public void Parse_RejectsMalformedText_WithoutThrowing(string text) =>
        Assert.That(WorkshopUpdate.Parse(text), Is.Null);

    [Test]
    public void Parse_AcceptsAnyLineOrder_AndWindowsLineEnds()
    {
        var text = "written=2026-11-22T23:00:00.0000000Z\r\nlocal=0.11.4+def5678\r\nbuild=0.11.5+abc1234\r\n" +
                   "connect=10.0.0.5:30502\r\n";
        Assert.That(WorkshopUpdate.Parse(text), Is.EqualTo(Sample));
    }

    // Sample: the server runs 0.11.5+abc1234 and this game had 0.11.4+def5678 when Update now was pressed.
    [TestCase("0.11.5+abc1234", true, StartStep.Join)]   // Steam updated this game to the server's build
    [TestCase("0.11.6+aaa0000", true, StartStep.Join)]   // Steam updated this game to another build
    [TestCase("0.11.6+aaa0000", false, StartStep.Join)]
    [TestCase("0.11.4+def5678", false, StartStep.StillOld)] // unchanged, and Steam may still be working
    [TestCase("0.11.4+def5678", true, StartStep.Differs)]   // unchanged, and Steam has nothing newer
    public void StartAction_JoinsAfterAnyLocalChange_AndAsksSteamOnlyWhenNothingChanged(
        string local, bool steamIdle, StartStep step)
    {
        var asked = 0;
        Assert.That(WorkshopUpdate.StartAction(Sample, local, () => { asked++; return steamIdle; }), Is.EqualTo(step));
        Assert.That(asked, Is.EqualTo(step == StartStep.Join ? 0 : 1));
    }

    [Test]
    public void StartAction_Joins_WhenTheUnchangedBuildIsTheServers()
    {
        var pending = Sample with { LocalBuild = Sample.ServerBuild };
        Assert.That(WorkshopUpdate.StartAction(pending, Sample.ServerBuild, () => throw new AssertionException("asked")),
            Is.EqualTo(StartStep.Join));
    }

    [Test]
    public void StartAction_SaysStillOld_ForAnEmptyServerBuild_WhileSteamIsBusy() =>
        Assert.That(WorkshopUpdate.StartAction(Sample with { ServerBuild = "" }, Sample.LocalBuild, () => false),
            Is.EqualTo(StartStep.StillOld));

    // Steam's EItemState flags: Subscribed 1, Installed 4, NeedsUpdate 8, Downloading 16, DownloadPending 32.
    [TestCase(0u, false)]
    [TestCase(1u, false)]
    [TestCase(4u, true)]
    [TestCase(5u, true)]
    [TestCase(5u | 8u, false)]
    [TestCase(5u | 16u, false)]
    [TestCase(5u | 32u, false)]
    [TestCase(1u | 32u, false)]
    public void ItemIdle_OnlyWhenInstalled_WithNoUpdateNeededPendingOrRunning(uint state, bool idle) =>
        Assert.That(WorkshopUpdate.ItemIdle(state), Is.EqualTo(idle));

    [Test]
    public void Clean_DropsMarkupAndLineBreaks_OfAServerBuild()
    {
        var clean = BuildCheck.Clean("<color=red>0.11.5+abc</color>\n");
        Assert.That(clean, Is.EqualTo("color=red0.11.5+abc/color"));
        Assert.That(BuildCheck.Clean(clean), Is.EqualTo(clean), "cleaning twice changes nothing");
        Assert.That(BuildCheck.Clean(new string('9', 200)), Has.Length.EqualTo(64));
    }

    [Test]
    public void TakePending_ReadsOnce_AndDeletesTheFile()
    {
        using var dir = new TempDataDir();
        var path = dir.File(WorkshopUpdate.PendingFileName);
        WorkshopUpdate.WritePending(path, Sample);
        Assert.That(WorkshopUpdate.TakePending(path, Written.AddMinutes(1)), Is.EqualTo(Sample));
        Assert.That(File.Exists(path), Is.False);
        Assert.That(WorkshopUpdate.TakePending(path, Written.AddMinutes(1)), Is.Null);
    }

    [Test]
    public void TakePending_IgnoresAndDeletes_AFileOlderThan24Hours()
    {
        using var dir = new TempDataDir();
        var path = dir.File(WorkshopUpdate.PendingFileName);
        WorkshopUpdate.WritePending(path, Sample);
        Assert.That(WorkshopUpdate.TakePending(path, Written + WorkshopUpdate.PendingLifetime + TimeSpan.FromSeconds(1)), Is.Null);
        Assert.That(File.Exists(path), Is.False);
    }

    [Test]
    public void TakePending_AcceptsAFile_ExactlyAtTheLifetime()
    {
        using var dir = new TempDataDir();
        var path = dir.File(WorkshopUpdate.PendingFileName);
        WorkshopUpdate.WritePending(path, Sample);
        Assert.That(WorkshopUpdate.TakePending(path, Written + WorkshopUpdate.PendingLifetime), Is.EqualTo(Sample));
    }

    [Test]
    public void TakePending_IgnoresAndDeletes_AFileWrittenInTheFuture()
    {
        using var dir = new TempDataDir();
        var path = dir.File(WorkshopUpdate.PendingFileName);
        WorkshopUpdate.WritePending(path, Sample);
        Assert.That(WorkshopUpdate.TakePending(path, Written.AddSeconds(-1)), Is.Null);
        Assert.That(File.Exists(path), Is.False);
    }

    [Test]
    public void TakePending_IgnoresAndDeletes_AMalformedFile()
    {
        using var dir = new TempDataDir();
        var path = dir.File(WorkshopUpdate.PendingFileName);
        File.WriteAllText(path, "connect=x\n");
        Assert.That(WorkshopUpdate.TakePending(path, Written), Is.Null);
        Assert.That(File.Exists(path), Is.False);
    }

    // T6-a: a file the game cannot read is deleted too, so it is not tried again at every start.
    [Test]
    public void TakePending_DeletesAFileItCannotRead()
    {
        using var dir = new TempDataDir();
        var path = dir.File(WorkshopUpdate.PendingFileName);
        WorkshopUpdate.WritePending(path, Sample);

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.That(WorkshopUpdate.TakePending(path, Written.AddMinutes(1)), Is.Null);

        Assert.That(File.Exists(path), Is.False);
    }

    [Test]
    public void TakePending_IsNull_WithoutAFile()
    {
        using var dir = new TempDataDir();
        Assert.That(WorkshopUpdate.TakePending(dir.File(WorkshopUpdate.PendingFileName), Written), Is.Null);
    }

    [Test]
    public void StillOld_NamesBothBuilds()
    {
        var text = WorkshopTexts.StillOld("0.11.5+aaa1111", "0.11.5+bbb2222");
        Assert.That(text, Does.Contain("0.11.5+aaa1111").And.Contain("0.11.5+bbb2222").And.Contain("Update now"));
    }

    [Test]
    public void TheFixedTexts_AreTheSpecs()
    {
        Assert.That(WorkshopTexts.Behind, Is.EqualTo("The server runs a newer build of the mod. Steam has not updated yours yet."));
        Assert.That(WorkshopTexts.UpdateNowButton, Is.EqualTo("Update now"));
        Assert.That(WorkshopTexts.Closing, Is.EqualTo("Steam is updating the mod. Start RimWorld again in a minute and it joins the server."));
        Assert.That(WorkshopTexts.Differs, Is.EqualTo("Your build of the mod differs from the server's."));
        Assert.That(WorkshopTexts.ServerBehind, Is.EqualTo(
            "The server has not been updated to your build yet. Try again in a few minutes."));
    }
}

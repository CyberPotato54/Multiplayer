using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ProblemReportTest
{
    private static readonly DateTime Utc = new(2026, 11, 26, 21, 4, 30, DateTimeKind.Utc);
    private const string Build = "0.1.1+abc1234";

    [Test]
    public void FileName_UsesTheLocalTime() =>
        Assert.That(ProblemReport.FileName(new DateTime(2026, 11, 26, 21, 4, 5)), Is.EqualTo("report-20261126-210405.zip"));

    [Test]
    public void Summary_OfADesync() =>
        Assert.That(ProblemReport.Summary(new ReportFacts(Utc, ReportKind.Desync, Build, Build, null, null, 123456, null)),
            Is.EqualTo("Multiplayer report 2026-11-26 21:04 UTC: desync at tick 123456. Server build 0.1.1+abc1234, " +
                       "game build 0.1.1+abc1234."));

    [Test]
    public void Summary_OfARefusal_WithoutServerBuildOrTick() =>
        Assert.That(ProblemReport.Summary(new ReportFacts(Utc, ReportKind.Disconnect, Build, null, "GenericKeyed", "x", null, null)),
            Is.EqualTo("Multiplayer report 2026-11-26 21:04 UTC: disconnected (GenericKeyed). Server build unknown, " +
                       "game build 0.1.1+abc1234."));

    [Test]
    public void Body_NamesTheHostWithoutPort()
    {
        var host = ConnectionText.HostOf("lnl:play.example.net:30502");
        var body = ProblemReport.Body(new ReportFacts(Utc, ReportKind.Disconnect, Build, "0.1.2+def5678", "GenericKeyed",
            "The server is full.", 77, host));
        Assert.That(body, Does.Contain("Server: play.example.net\n"));
        Assert.That(body, Does.Not.Contain("30502"));
        Assert.That(body, Does.Contain("Reason: GenericKeyed\n"));
        Assert.That(body, Does.Contain("Text: The server is full.\n"));
        Assert.That(body, Does.Contain("Game build: 0.1.1+abc1234\n"));
        Assert.That(body, Does.Contain("Server build: 0.1.2+def5678\n"));
        foreach (var line in body.TrimEnd('\n').Split('\n'))
            Assert.That(line, Does.Match(@"^[A-Za-z ]+: .+$"), line);
    }

    [Test]
    public void Body_CleansControlCharacters()
    {
        var body = ProblemReport.Body(new ReportFacts(Utc, ReportKind.Disconnect, Build, null, "GenericKeyed",
            "one\ntwo\u0007<b>three</b>", null, null));
        Assert.That(body, Does.Contain("Text: one?two?three\n"));
        // An ordinal search: a culture-aware Contain ignores control characters.
        Assert.That(body.IndexOf('\u0007'), Is.EqualTo(-1));
    }

    [Test]
    public void ToDelete_KeepsTheTenNewest()
    {
        var names = Enumerable.Range(0, 12).Select(i => ($"report-{i:00}.zip", new DateTime(2026, 1, 1).AddHours(i)))
            .Reverse().ToList();
        Assert.That(ProblemReport.ToDelete(names), Is.EquivalentTo(new[] { "report-00.zip", "report-01.zip" }));
        Assert.That(ProblemReport.ToDelete(names.Take(10)), Is.Empty);
    }

    [TestCase("connecting to 203.0.113.5:30502 now", "connecting to 203.0.113.5 now")]
    [TestCase("connecting to play.example.net:30502 now", "connecting to play.example.net now")]
    [TestCase("connecting to [2001:db8::1]:30502 now", "connecting to [2001:db8::1] now")]
    [TestCase("connecting to [::1]:30502", "connecting to [::1]")]
    [TestCase("connecting to localhost:30502", "connecting to localhost")]
    [TestCase("address lnl:play.example.net:30502.", "address lnl:play.example.net.")]
    [TestCase("a line with no port", "a line with no port")]
    [TestCase("at 12:34:56 it ran", "at 12:34:56 it ran")]
    [TestCase("(at C:/mods/Multiplayer/Log.cs:123)", "(at C:/mods/Multiplayer/Log.cs:123)")]
    [TestCase("Client.dll:0 and Foo.txt:45", "Client.dll:0 and Foo.txt:45")]
    public void RedactPorts_RemovesTheServerPortOnly(string text, string expected) =>
        Assert.That(ProblemReport.RedactPorts(text, null), Is.EqualTo(expected));

    [Test]
    public void RedactPorts_RemovesTheKnownConnectsPortWhateverItsForm()
    {
        Assert.That(ProblemReport.RedactPorts("joined myserver:30502 and myserver:30502 again", "lnl:myserver:30502"),
            Is.EqualTo("joined myserver and myserver again"));
        Assert.That(ProblemReport.RedactPorts("to [::1]:30502 ok", "lnl:[::1]:30502"), Is.EqualTo("to [::1] ok"));
        Assert.That(ProblemReport.RedactPorts("steam:76561198000000000 stays", "steam:76561198000000000"),
            Is.EqualTo("steam:76561198000000000 stays"));
        Assert.That(ProblemReport.RedactPorts(null, "lnl:a:1"), Is.EqualTo(""));
    }

    // 0.1.2 saved an IPv6 server's text without brackets; the log shows that text or the bracketed form the game writes now.
    [Test]
    public void RedactPorts_RemovesThePortOfAnOldUnbracketedIPv6Text()
    {
        const string known = "lnl:2001:db8::1:5100";
        Assert.That(ProblemReport.RedactPorts("to [2001:db8::1]:5100 ok", known), Is.EqualTo("to [2001:db8::1] ok"));
        Assert.That(ProblemReport.RedactPorts("saved 2001:db8::1:5100 ok", known), Is.EqualTo("saved [2001:db8::1] ok"));
    }

    [Test]
    public void RedactPorts_KnownEndpointDoesNotMatchALongerPort()
    {
        Assert.That(ProblemReport.RedactPorts("to myserver:12345 and myserver:1.", "lnl:myserver:1"),
            Is.EqualTo("to myserver:12345 and myserver."));
    }

    [TestCase("local_logs.txt", true)]
    [TestCase("logs.txt", true)]
    [TestCase("host_logs.txt", true)]
    [TestCase("sub/Player.log.txt", true)]
    [TestCase("local_traces.txt", false)]
    [TestCase("host_traces.txt", false)]
    [TestCase("local_metadata.txt", false)]
    [TestCase("local_incident_tally.txt", false)]
    [TestCase("desync_info", false)]
    [TestCase("replay.rwmts", false)]
    public void IsLogEntry_NamesTheTextLogsOnly(string name, bool expected) =>
        Assert.That(ProblemReport.IsLogEntry(name), Is.EqualTo(expected));

    [Test]
    public void RedactDesyncZip_RewritesTheLogsAndCopiesTheRest()
    {
        var replay = new byte[] { 0, 1, 2, 250, 255 };
        var input = new MemoryStream();
        using (var zip = new ZipArchive(input, ZipArchiveMode.Create, leaveOpen: true))
        {
            Put(zip, "desync_info", "info 203.0.113.5:30502"u8.ToArray());
            Put(zip, "local_logs.txt", "joined play.example.net:30502 at 12:34:56 in Log.cs:123"u8.ToArray());
            Put(zip, "local_traces.txt", "trace play.example.net:30502"u8.ToArray());
            Put(zip, "replay.rwmts", replay);
        }

        using var output = new ZipArchive(new MemoryStream(ProblemReport.RedactDesyncZip(input.ToArray(), "lnl:play.example.net:30502")));
        string Text(string name) => new StreamReader(output.GetEntry(name)!.Open()).ReadToEnd();
        Assert.That(Text("local_logs.txt"), Is.EqualTo("joined play.example.net at 12:34:56 in Log.cs:123"));
        Assert.That(Text("desync_info"), Is.EqualTo("info 203.0.113.5:30502"));
        Assert.That(Text("local_traces.txt"), Is.EqualTo("trace play.example.net:30502"));
        using var copy = new MemoryStream();
        output.GetEntry("replay.rwmts")!.Open().CopyTo(copy);
        Assert.That(copy.ToArray(), Is.EqualTo(replay));
        Assert.That(output.Entries.Count, Is.EqualTo(4));
    }

    [Test]
    public void RedactDesyncZip_ThrowsOnAnUnreadableZip() =>
        Assert.Throws<InvalidDataException>(() => ProblemReport.RedactDesyncZip(new byte[] { 1, 2, 3 }, null));

    private static void Put(ZipArchive zip, string name, byte[] bytes)
    {
        using var s = zip.CreateEntry(name).Open();
        s.Write(bytes, 0, bytes.Length);
    }

    [Test]
    public void UniqueFileName_AddsACounterForTheSameSecond()
    {
        var now = new DateTime(2026, 11, 26, 21, 4, 5);
        var taken = new HashSet<string>();
        Assert.That(ProblemReport.UniqueFileName(now, taken.Contains), Is.EqualTo("report-20261126-210405.zip"));
        taken.Add("report-20261126-210405.zip");
        Assert.That(ProblemReport.UniqueFileName(now, taken.Contains), Is.EqualTo("report-20261126-210405-2.zip"));
        taken.Add("report-20261126-210405-2.zip");
        Assert.That(ProblemReport.UniqueFileName(now, taken.Contains), Is.EqualTo("report-20261126-210405-3.zip"));
    }

    [Test]
    public void NewestSince_TakesTheNewestZipOfThisRun()
    {
        var start = new DateTime(2026, 11, 26, 20, 0, 0, DateTimeKind.Utc);
        var zips = new[]
        {
            ("Desync-01.zip", start.AddHours(-3)),
            ("Desync-02.zip", start.AddMinutes(10)),
            ("Desync-03.zip", start.AddMinutes(30)),
            ("Desync-04.zip", start.AddMinutes(-1))
        };
        Assert.That(ProblemReport.NewestSince(zips, start), Is.EqualTo("Desync-03.zip"));
        Assert.That(ProblemReport.NewestSince(zips.Where(z => z.Item1 is "Desync-01.zip" or "Desync-04.zip"), start), Is.Null);
        Assert.That(ProblemReport.NewestSince(Array.Empty<(string, DateTime)>(), start), Is.Null);
    }

    [Test]
    public void Body_NamesASkippedFile()
    {
        var body = ProblemReport.Body(new ReportFacts(Utc, ReportKind.Desync, Build, null, null, null, 5, null,
            "The desync file could not be read and was skipped."));
        Assert.That(body, Does.Contain("Note: The desync file could not be read and was skipped.\n"));
    }

    [Test]
    public void Texts_HaveNoEmDash()
    {
        var texts = new[]
        {
            ReportTexts.Button, ReportTexts.Written, ReportTexts.Failed, ReportTexts.QuickRepeatLine, ReportTexts.CapLine
        };
        foreach (var text in texts)
            Assert.That(text, Does.Not.Contain("—"), text);

        Assert.That(ReportTexts.Button, Is.EqualTo("Make a report"));
        Assert.That(ReportTexts.Written,
            Is.EqualTo("The report is in the MpLogs folder, and a summary line is on the clipboard."));
        Assert.That(ReportTexts.QuickRepeatLine, Is.EqualTo(
            "Automatic resync is off: two desyncs within 10 minutes. Make a report and send it to the server owner."));
        Assert.That(ReportTexts.CapLine, Is.EqualTo(
            "Automatic resync is off: it ran 3 times in this game session. Make a report and send it to the server owner."));
    }
}

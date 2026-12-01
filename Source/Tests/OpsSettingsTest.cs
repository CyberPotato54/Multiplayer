using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class OpsSettingsTest
{
    private static readonly string[] DefaultKinds =
    {
        "server.*", "player.joined", "player.left", "joinpoint.failed", "desync.*", "shutdown.*", "rollback.requested", "rollback.applied", "rollback.refused",
        "note.posted", "commandlog.failed", "commandlog.recovered", "joinpoint.stuck", "world.size", "mods.planned",
        "knock.sent", "plan.*"
    };

    [TearDown]
    public void TearDown() => MultiplayerServer.instance = null;

    private static OpsSettings Ok(string toml)
    {
        var (ops, _, problems) = OpsToml.Read(toml);
        Assert.That(problems, Is.Empty);
        return ops!;
    }

    private static string OneProblem(string toml)
    {
        var (ops, _, problems) = OpsToml.Read(toml);
        Assert.That(ops, Is.Null);
        Assert.That(problems, Has.Count.EqualTo(1));
        return problems[0];
    }

    [Test]
    public void NoTables_GivesDefaults()
    {
        var ops = Ok("");

        Assert.That(ops, Is.SameAs(OpsSettings.Default));
        Assert.That(ops.WebhookUrl, Is.Null);
        Assert.That(ops.WebhookFormat, Is.EqualTo(WebhookFormatKind.Json));
        Assert.That(ops.WebhookEvents, Is.EqualTo(DefaultKinds));
        Assert.That(ops.JoinPointLeadSeconds, Is.EqualTo(30));
        Assert.That(ops.BuildHint, Is.EqualTo(""));
    }

    [Test]
    public void WebhookTableWithoutEvents_GivesTheDefaultKinds()
    {
        var ops = Ok("[webhook]\nurl = \"\"\n");

        Assert.That(ops, Is.Not.SameAs(OpsSettings.Default));
        Assert.That(ops.WebhookEvents, Is.EqualTo(DefaultKinds));
    }

    [Test]
    public void EmptyEventsList_GivesNoEntries()
    {
        var ops = Ok("[webhook]\nevents = []\n");

        Assert.That(ops.WebhookEvents, Is.Empty);
    }

    [Test]
    public void Lead_0_And_300_AreAccepted()
    {
        Assert.That(Ok("[shutdown]\njoinPointLeadSeconds = 0\n").JoinPointLeadSeconds, Is.EqualTo(0));
        Assert.That(Ok("[shutdown]\njoinPointLeadSeconds = 300\n").JoinPointLeadSeconds, Is.EqualTo(300));
    }

    [Test]
    public void Lead_301_IsOutOfRange()
    {
        var problem = OneProblem("[shutdown]\njoinPointLeadSeconds = 301\n");

        Assert.That(problem, Does.Contain("shutdown.joinPointLeadSeconds").And.Contain("out of range"));
    }

    [Test]
    public void Format_InAnyLetterCase() =>
        Assert.That(Ok("[webhook]\nformat = \"DISCORD\"\n").WebhookFormat, Is.EqualTo(WebhookFormatKind.Discord));

    [TestCase("/relative", "value not allowed")]
    [TestCase("ftp://example.com/x", "value not allowed")]
    [TestCase("http://example.com/x", "value not allowed")]
    [TestCase("http://172.32.0.1/x", "value not allowed")]
    [TestCase("http://[a00::1]/x", "value not allowed")]
    [TestCase("http://[fd00::1]/x", "value not allowed")]
    public void RefusedUrls_NameTheKeyAndNotTheValue(string url, string phrase)
    {
        var problem = OneProblem($"[webhook]\nurl = \"{url}\"\n");

        Assert.That(problem, Does.Contain("webhook.url").And.Contain(phrase));
        Assert.That(problem, Does.Not.Contain(url));
        // On Linux "/relative" parses as an absolute file URI with an empty host.
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
            Assert.That(problem, Does.Not.Contain(uri.Host));
    }

    [Test]
    public void LongUrl_IsTooLong()
    {
        var url = "https://example.com/" + new string('a', 481);
        Assert.That(url.Length, Is.EqualTo(501));

        var problem = OneProblem($"[webhook]\nurl = \"{url}\"\n");

        Assert.That(problem, Does.Contain("webhook.url").And.Contain("too long"));
        Assert.That(problem, Does.Not.Contain(url));
        Assert.That(problem, Does.Not.Contain("example.com"));
    }

    [TestCase("https://example.com/x")]
    [TestCase("http://127.0.0.1:9/x")]
    [TestCase("http://localhost/x")]
    [TestCase("http://[::1]/x")]
    [TestCase("http://192.168.1.5/x")]
    [TestCase("http://10.1.2.3/x")]
    [TestCase("http://172.16.0.1/x")]
    [TestCase("http://172.31.255.255/x")]
    public void AcceptedUrls(string url)
    {
        var ops = Ok($"[webhook]\nurl = \"{url}\"\n");

        Assert.That(ops.WebhookUrl, Is.Not.Null);
        Assert.That(ops.WebhookUrl!.Reveal(), Is.EqualTo(url));
    }

    [Test]
    public void UnknownKey_NamesTheTableAndTheLine_AndNotTheKey()
    {
        var problem = OneProblem("[webhook]\nurl = \"\"\nnosuchkey = 1\n");

        Assert.That(problem, Does.Contain("webhook").And.Contain("line 3"));
        Assert.That(problem, Does.Not.Contain("nosuchkey"));
    }

    [TestCase("control")]
    [TestCase("status")]
    public void ControlOrStatusTable_IsAnUnknownTable(string table)
    {
        var problem = OneProblem($"[{table}]\nx = 1\n");

        Assert.That(problem, Does.Contain("unknown table").And.Contain("line 1"));
    }

    [Test]
    public void Events_Entries()
    {
        Assert.That(Ok("[webhook]\nevents = [\"player.joined\", \"map.*\", \"*\"]\n").WebhookEvents,
            Is.EqualTo(new[] { "player.joined", "map.*", "*" }));

        var long41 = "a" + new string('b', 40);
        Assert.That(OneProblem($"[webhook]\nevents = [\"{long41}\"]\n"),
            Does.Contain("webhook.events").And.Contain("too long"));

        var many = string.Join(", ", Enumerable.Range(0, 33).Select(i => $"\"k{i}\""));
        Assert.That(OneProblem($"[webhook]\nevents = [{many}]\n"),
            Does.Contain("webhook.events").And.Contain("too many entries"));

        Assert.That(OneProblem("[webhook]\nevents = [\"Bad Entry\"]\n"),
            Does.Contain("webhook.events").And.Contain("value not allowed"));
    }

    [Test]
    public void BuildHint_Rules()
    {
        Assert.That(Ok($"[onboarding]\nbuildHint = \"{new string('x', 120)}\"\n").BuildHint.Length, Is.EqualTo(120));

        Assert.That(OneProblem($"[onboarding]\nbuildHint = \"{new string('x', 121)}\"\n"),
            Does.Contain("onboarding.buildHint").And.Contain("too long"));

        Assert.That(OneProblem("[onboarding]\nbuildHint = \"Bitte pr\u00fcfen\"\n"),
            Does.Contain("onboarding.buildHint").And.Contain("value not allowed"));
    }

    [Test]
    public void ToString_HoldsNoUrl()
    {
        var ops = Ok("[webhook]\nurl = \"https://example.com/hook/SECRET\"\n");

        Assert.That(ops.ToString(), Does.Not.Contain("SECRET"));
        Assert.That(ops.WebhookUrl!.ToString(), Does.Not.Contain("SECRET"));
        Assert.That(ops.WebhookUrl!.ToString(), Is.EqualTo("<redacted>"));
        Assert.That(ops.WebhookHost, Is.EqualTo("example.com"));
    }

    [Test]
    public void DefaultEvents_HoldModsPlanned() =>
        Assert.That(OpsSettings.Default.WantsEvent("mods.planned"), Is.True);

    [Test]
    public void DefaultEvents_MatchServerReady() =>
        Assert.That(OpsSettings.Default.WantsEvent("server.ready"), Is.True);

    [Test]
    public void WantsEvent()
    {
        var defaults = Ok("");
        Assert.That(defaults.WantsEvent("server.started"), Is.True);
        Assert.That(defaults.WantsEvent("player.joined"), Is.True);
        Assert.That(defaults.WantsEvent("desync.reported"), Is.True);
        Assert.That(defaults.WantsEvent("webhook.test"), Is.True);
        Assert.That(defaults.WantsEvent("lag.caught_up"), Is.False);
        Assert.That(defaults.WantsEvent("history.not_kept"), Is.False);

        Assert.That(Ok("[webhook]\nevents = [\"*\"]\n").WantsEvent("lag.caught_up"), Is.True);
        Assert.That(Ok("[webhook]\nevents = []\n").WantsEvent("webhook.test"), Is.True);
        Assert.That(Ok("[webhook]\nevents = []\n").WantsEvent("server.started"), Is.False);
    }

    [TestCase("https://example.com/x", true)]
    [TestCase("http://127.0.0.1:9/x", true)]
    [TestCase("http://localhost/x", true)]
    [TestCase("http://[::1]/x", true)]
    [TestCase("http://192.168.1.5/x", true)]
    [TestCase("http://10.1.2.3/x", true)]
    [TestCase("http://172.16.0.1/x", true)]
    [TestCase("http://172.31.255.255/x", true)]
    [TestCase("/relative", false)]
    [TestCase("ftp://example.com/x", false)]
    [TestCase("http://example.com/x", false)]
    [TestCase("http://172.32.0.1/x", false)]
    [TestCase("http://[a00::1]/x", false)]
    [TestCase("http://[fd00::1]/x", false)]
    public void IsAllowedWebhookUrl_IsPure(string url, bool expected) =>
        Assert.That(OpsSettings.IsAllowedWebhookUrl(url), Is.EqualTo(expected));

    [Test]
    public void EventEntry_WithATrailingLineFeed_IsRefused() =>
        Assert.That(OneProblem("[webhook]\nevents = [\"player.joined\\n\"]\n"),
            Does.Contain("webhook.events").And.Contain("value not allowed"));

    [Test]
    public void Boundaries_AreAccepted()
    {
        var url = "https://example.com/" + new string('a', 480);
        Assert.That(url.Length, Is.EqualTo(500));
        Assert.That(Ok($"[webhook]\nurl = \"{url}\"\n").WebhookUrl, Is.Not.Null);

        var long40 = "a" + new string('b', 39);
        Assert.That(Ok($"[webhook]\nevents = [\"{long40}\"]\n").WebhookEvents, Is.EqualTo(new[] { long40 }));

        var many = string.Join(", ", Enumerable.Range(0, 32).Select(i => $"\"k{i}\""));
        Assert.That(Ok($"[webhook]\nevents = [{many}]\n").WebhookEvents, Has.Count.EqualTo(32));

        var hint = new string('h', 120);
        Assert.That(Ok($"[onboarding]\nbuildHint = \"{hint}\"\n").BuildHint, Is.EqualTo(hint));
        Assert.That(OneProblem($"[onboarding]\nbuildHint = \"{hint}h\"\n"),
            Does.Contain("onboarding.buildHint").And.Contain("too long"));
    }

    [Test]
    public void WebhookHost_IsNullWhenTheWebhookIsOff_AndTheHostWhenOn()
    {
        Assert.That(new OpsSettings().WebhookHost, Is.Null);
        Assert.That(Ok("[webhook]\nurl = \"\"\n").WebhookHost, Is.Null);
        Assert.That(Ok("[webhook]\nurl = \"https://example.com/x\"\n").WebhookHost, Is.EqualTo("example.com"));
    }

    [Test]
    public void Apply_SetsTheServersOps()
    {
        var server = TestServers.Standalone();

        OpsToml.Apply(server, "[shutdown]\njoinPointLeadSeconds = 45\n");

        Assert.That(server.standaloneSettings.Ops.JoinPointLeadSeconds, Is.EqualTo(45));
    }

    [Test]
    public void PublicAddress_DefaultsToEmpty()
    {
        Assert.That(OpsSettings.Default.PublicAddress, Is.EqualTo(""));
        Assert.That(Ok("[onboarding]\nbuildHint = \"x\"\n").PublicAddress, Is.EqualTo(""));
        Assert.That(Ok("[webhook]\nurl = \"\"\n").PublicAddress, Is.EqualTo(""));
    }

    [TestCase("play.example.org", "play.example.org", null)]
    [TestCase("play.example.org:30503", "play.example.org", 30503)]
    [TestCase("203.0.113.7", "203.0.113.7", null)]
    [TestCase("203.0.113.7:1", "203.0.113.7", 1)]
    [TestCase("[2001:db8::1]", "2001:db8::1", null)]
    [TestCase("[2001:db8::1]:65535", "2001:db8::1", 65535)]
    public void PublicAddress_AcceptsEachForm(string value, string address, int? port)
    {
        Assert.That(Ok($"[onboarding]\npublicAddress = \"{value}\"\n").PublicAddress, Is.EqualTo(value));
        Assert.That(OpsSettings.TryParsePublicAddress(value, out var a, out var p), Is.True);
        Assert.That(a, Is.EqualTo(address));
        Assert.That(p, Is.EqualTo(port));
    }

    [TestCase("play.example.org:0")]
    [TestCase("play.example.org:030502")]
    [TestCase("play.example.org:00080")]
    [TestCase("010.0.0.1")]
    [TestCase("foo.123")]
    [TestCase("foo.0x1f")]
    [TestCase("foo.0x")]
    [TestCase("0x7f.0x0.0x0.0x1")]
    [TestCase("[2001:db8::1]:08080")]
    [TestCase("play.example.org:65536")]
    [TestCase("play.example.org:abc")]
    [TestCase("play.example.org:")]
    [TestCase("play.example.org:\u0661\u0662")]
    [TestCase("2001:db8::1")]
    [TestCase("[play.example.org]")]
    [TestCase("[2001:db8::1")]
    [TestCase("[2001:db8::1]x")]
    [TestCase("[2001:db8::1]:")]
    [TestCase("a b")]
    [TestCase("1")]
    [TestCase("http://play.example.org")]
    [TestCase("play.example.org/x")]
    [TestCase("play.example.org:1:2")]
    [TestCase("1.2.3.256")]
    public void PublicAddress_RefusesABadValue(string value)
    {
        Assert.That(OneProblem($"[onboarding]\npublicAddress = \"{value}\"\n"),
            Does.Contain("onboarding.publicAddress").And.Contain("value not allowed"));
        Assert.That(OpsSettings.TryParsePublicAddress(value, out _, out _), Is.False);
    }

    [Test]
    public void PublicAddress_RefusesATooLongValue()
    {
        var value = new string('a', 256);
        Assert.That(OneProblem($"[onboarding]\npublicAddress = \"{value}\"\n"),
            Does.Contain("onboarding.publicAddress").And.Contain("too long").And.Not.Contain(value));
        Assert.That(Ok($"[onboarding]\npublicAddress = \"{new string('a', 63)}.{new string('b', 63)}.example.org\"\n")
            .PublicAddress.Length, Is.LessThan(255));
    }

    [Test]
    public void TryParsePublicAddress_NeverThrows()
    {
        var random = new Random(5);
        foreach (var text in new[] { "", "[", "]", "[]", "[]:", ":", "::", ":::", "[:]:1", "\0", "play\u0007.example.org", "play\t.example.org", "\u0661.\u0662.\u0663.\u0664:1" })
        {
            Assert.DoesNotThrow(() => OpsSettings.TryParsePublicAddress(text, out _, out _));
            Assert.That(OpsSettings.TryParsePublicAddress(text, out _, out _), Is.False, text);
        }
        for (var i = 0; i < 2000; i++)
        {
            var chars = new char[random.Next(0, 40)];
            const string pool = "[]:.%a1-\u0661 \0\u00e9z9";
            for (var j = 0; j < chars.Length; j++) chars[j] = pool[random.Next(pool.Length)];
            var text = new string(chars);
            Assert.DoesNotThrow(() => OpsSettings.TryParsePublicAddress(text, out _, out _), text);
        }
    }

    [Test]
    public void AV011SettingsFile_WithNoPublicAddress_ReadsAsBefore()
    {
        var ops = Ok("[webhook]\nurl = \"\"\n[shutdown]\njoinPointLeadSeconds = 45\n[onboarding]\nbuildHint = \"Ask the owner\"\n");

        Assert.That(ops.PublicAddress, Is.EqualTo(""));
        Assert.That(ops.BuildHint, Is.EqualTo("Ask the owner"));
        Assert.That(ops.JoinPointLeadSeconds, Is.EqualTo(45));
    }

    [Test]
    public void TheExampleFile_Parses_WithAnEmptyPublicAddress()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "deploy", "settings.example.toml")))
            dir = Path.GetDirectoryName(dir);
        Assert.That(dir, Is.Not.Null);

        var ops = Ok(File.ReadAllText(Path.Combine(dir!, "deploy", "settings.example.toml")));

        Assert.That(ops.PublicAddress, Is.EqualTo(""));
        Assert.That(ops.BuildHint, Is.EqualTo(""));
    }

    [TestCase("nas1")]
    [TestCase("DESKTOP-4F2K9Q1")]
    [TestCase("server-01.lan1:30600")]
    public void PublicAddress_AcceptsALanName(string value) =>
        Assert.That(Ok("[onboarding]\npublicAddress = \"" + value + "\"\n").PublicAddress, Is.EqualTo(value));

    [Test]
    public void RollbackKept_IsNotInTheDefaultEvents_ButTheOtherRollbackKindsAre_AndEventsAddBringsItBack()
    {
        var defaults = OpsSettings.Default;
        Assert.That(defaults.WantsEvent("rollback.kept"), Is.False, "a heal keeps a generation before every reload");
        Assert.That(defaults.WantsEvent("rollback.requested"), Is.True);
        Assert.That(defaults.WantsEvent("rollback.applied"), Is.True);
        Assert.That(defaults.WantsEvent("rollback.refused"), Is.True);

        var added = OpsToml.Read("[webhook]\nurl = \"https://example.com/h\"\neventsAdd = [\"rollback.kept\"]\n").Ops!;
        Assert.That(added.WantsEvent("rollback.kept"), Is.True);
    }
}

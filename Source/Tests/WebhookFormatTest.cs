using System.Text.Json;
using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
public class WebhookFormatTest
{
    private static readonly DateTime When = new(2026, 11, 20, 19, 3, 12, DateTimeKind.Utc);

    private static WebhookMessage Msg(string text = "alice joined.", string kind = "player.joined",
        string? player = "alice", params KeyValuePair<string, string>[] data) =>
        WebhookMessage.From(new ServerEvent
        {
            Kind = kind, Utc = When, Tick = 1834522, Player = player, Text = text,
            Data = data.Length == 0
                ? new Dictionary<string, string> { ["players"] = "2" }
                : data.ToDictionary(p => p.Key, p => p.Value)
        }, "Example Rim");

    private static string Content(WebhookMessage m) =>
        JsonDocument.Parse(WebhookFormat.Discord(m)).RootElement.GetProperty("content").GetString()!;

    [Test]
    public void Json_HoldsEveryField()
    {
        var root = JsonDocument.Parse(WebhookFormat.Json(Msg())).RootElement;
        Assert.That(root.GetProperty("schema").GetInt32(), Is.EqualTo(1));
        Assert.That(root.GetProperty("server").GetString(), Is.EqualTo("Example Rim"));
        Assert.That(root.GetProperty("kind").GetString(), Is.EqualTo("player.joined"));
        Assert.That(root.GetProperty("utc").GetString(), Is.EqualTo("2026-11-20T19:03:12Z"));
        Assert.That(root.GetProperty("tick").GetInt32(), Is.EqualTo(1834522));
        Assert.That(root.GetProperty("player").GetString(), Is.EqualTo("alice"));
        Assert.That(root.GetProperty("text").GetString(), Is.EqualTo("alice joined."));
        Assert.That(root.GetProperty("data").GetProperty("players").GetString(), Is.EqualTo("2"));
    }

    [Test]
    public void Json_PlayerNull()
    {
        var root = JsonDocument.Parse(WebhookFormat.Json(Msg(player: null))).RootElement;
        Assert.That(root.GetProperty("player").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public void Json_TextWithQuotesAndNonAscii_RoundTrips()
    {
        var m = Msg("say \"hi\" \\ grüße ✓" + (char)0x2028);
        var root = JsonDocument.Parse(WebhookFormat.Json(m)).RootElement;
        Assert.That(m.Text, Is.EqualTo("say \"hi\" \\ grüße ✓"));
        Assert.That(root.GetProperty("text").GetString(), Is.EqualTo(m.Text));
    }

    [Test]
    public void Discord_BoldNameAndEscapedText()
    {
        Assert.That(Content(Msg("bob_1 joined.")), Is.EqualTo("**Example Rim** bob\\_1 joined."));
    }

    [TestCase('\\')]
    [TestCase('*')]
    [TestCase('_')]
    [TestCase('~')]
    [TestCase('`')]
    [TestCase('|')]
    [TestCase('>')]
    [TestCase('<')]
    [TestCase('[')]
    [TestCase(']')]
    [TestCase('(')]
    [TestCase(')')]
    [TestCase('#')]
    public void Discord_EscapesEachOfTheThirteenCharacters(char c)
    {
        var content = Content(Msg("a" + c + "b"));
        Assert.That(content, Does.EndWith("a\\" + c + "b"));
    }

    [Test]
    public void Discord_MaskedLinkAndHeadingStayLiteral()
    {
        Assert.That(Content(Msg("[x](http://e) # h")), Does.EndWith("\\[x\\]\\(http://e\\) \\# h"));
    }

    [TestCase("")]
    [TestCase("a")]
    public void Discord_Cuts3000CharactersTo1900(string lead)
    {
        var content = Content(Msg(lead + new string('*', 3000)));
        Assert.That(content.Length, Is.LessThanOrEqualTo(1900));
        var trailing = content.Length - content.TrimEnd('\\').Length;
        Assert.That(trailing % 2, Is.EqualTo(0));
    }

    [Test]
    public void Discord_CutThatWouldSplitASurrogatePair_DropsTheWholePair()
    {
        // The content starts with "**s** " (6 characters). 1893 more reach 1899, and the pair covers 1899 and 1900.
        var text = new string('a', WebhookFormat.DiscordMaxContent - 7) + "\U0001F600" + "tail";
        var m = new WebhookMessage("k", When, 1, null, text, [], "s");

        var content = Content(m);

        Assert.That(content.Length, Is.EqualTo(WebhookFormat.DiscordMaxContent - 1));
        Assert.That(content, Does.EndWith("a"));
        Assert.That(content.Any(char.IsSurrogate), Is.False);
    }

    [Test]
    public void Discord_CutThatFitsAPairExactly_KeepsIt()
    {
        var text = new string('a', WebhookFormat.DiscordMaxContent - 8) + "\U0001F600" + "tail";
        var m = new WebhookMessage("k", When, 1, null, text, [], "s");

        var content = Content(m);

        Assert.That(content.Length, Is.EqualTo(WebhookFormat.DiscordMaxContent));
        Assert.That(content, Does.EndWith("\U0001F600"));
    }

    [Test]
    public void Discord_NoPings_Flags4_NoUsername()
    {
        var root = JsonDocument.Parse(WebhookFormat.Discord(Msg())).RootElement;
        Assert.That(root.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength(), Is.EqualTo(0));
        Assert.That(root.GetProperty("flags").GetInt32(), Is.EqualTo(4));
        Assert.That(root.TryGetProperty("username", out _), Is.False);
    }

    [Test]
    public void Body_PicksTheFormat()
    {
        var m = Msg();
        Assert.That(WebhookFormat.Body(m, WebhookFormatKind.Json), Is.EqualTo(WebhookFormat.Json(m)));
        Assert.That(WebhookFormat.Body(m, WebhookFormatKind.Discord), Is.EqualTo(WebhookFormat.Discord(m)));
    }

    [Test]
    public void From_CleansAndCuts()
    {
        Assert.That(Msg(new string('x', 600)).Text.Length, Is.EqualTo(500));
        Assert.That(Msg("a\u0007b").Text, Is.EqualTo("ab"));

        var pairs = Enumerable.Range(0, 20).Select(i => new KeyValuePair<string, string>("k" + i, "v")).ToArray();
        Assert.That(Msg(data: pairs).Data.Count, Is.EqualTo(16));

        var big = Msg(data: new KeyValuePair<string, string>(new string('k', 50), new string('v', 300)));
        Assert.That(big.Data[0].Key.Length, Is.EqualTo(40));
        Assert.That(big.Data[0].Value.Length, Is.EqualTo(200));
    }
}

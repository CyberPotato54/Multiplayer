using System.Reflection;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class SitterTextsTest
{
    private static readonly DateTime Until = new(2026, 11, 15, 22, 5, 0, DateTimeKind.Utc);

    [Test]
    public void FixedTexts_AreThePlansExactWords()
    {
        Assert.That(SitterTexts.Usage,
            Is.EqualTo("Usage: /sitter <name> [hours] | /sitter end | /sitter take | /sitter back | /sitter list"));
        Assert.That(SitterTexts.Off, Is.EqualTo("Sitters are off on this server."));
        Assert.That(SitterTexts.NeedsHold,
            Is.EqualTo("Sitters need holdMaps = true and factions = \"Owned\" on this server."));
        Assert.That(SitterTexts.NoGrant, Is.EqualTo("Nobody has let you sit a colony."));
        Assert.That(SitterTexts.NotMemberRefusal,
            Is.EqualTo("Only a member of the colony or an admin can let someone sit."));
        Assert.That(SitterTexts.Spectators, Is.EqualTo("You are not in a colony of your own."));
        Assert.That(SitterTexts.SelfRefusal, Is.EqualTo("You cannot sit your own colony."));
        Assert.That(SitterTexts.ColonyHasSitter,
            Is.EqualTo("This colony has a sitter already. Type /sitter end first."));
        Assert.That(SitterTexts.SitterCannotGrant, Is.EqualTo("A sitter cannot let anyone sit."));
    }

    [Test]
    public void FilledTexts_AreThePlansExactWords()
    {
        Assert.That(SitterTexts.Clamped(48),
            Is.EqualTo("The longest sit on this server is 48 hours, so the sit is 48 hours."));
        Assert.That(SitterTexts.AccountsOff("Sam"),
            Is.EqualTo("Accounts are off on this server, so anyone who joins under the name Sam gets this."));
        Assert.That(SitterTexts.GrantedToOwner("Sam", "Ann's colony", 12, Until),
            Is.EqualTo("Sam may run Ann's colony for 12 h. The sit ends at 2026-11-15 22:05 UTC, when you are back in " +
                       "the game, or when you type /sitter end."));
        Assert.That(SitterTexts.GrantedToSitter("Ann", "Ann's colony", Until),
            Is.EqualTo("Ann lets you run Ann's colony until 2026-11-15 22:05 UTC. When the colony is away, type " +
                       "/sitter take. /sitter back gives it up."));
        Assert.That(SitterTexts.NoMaps("Ann's colony"), Is.EqualTo("Ann's colony has no map to run."));
        Assert.That(SitterTexts.AlreadyMember("Sam"), Is.EqualTo("Sam is a member of this colony already."));
        Assert.That(SitterTexts.SitterBusy("Sam"), Is.EqualTo("Sam is a sitter for another colony already."));
        Assert.That(SitterTexts.UnknownPlayer("Sam"), Is.EqualTo("No player named Sam on this server."));
        Assert.That(SitterTexts.Take("Ann's colony", Until),
            Is.EqualTo("You run Ann's colony until 2026-11-15 22:05 UTC. Press play on a map to start it. You cannot " +
                       "trade, give gifts, pay tribute, a ransom or the price of an AI core request, hand over quests, " +
                       "send pods or a shuttle to give things to another faction or colony or to attack, send the loaded " +
                       "quest shuttle away, load a quest shuttle, launch the ship to the stars, launch a gravship, enter " +
                       "another colony's map with a caravan, use a royal permit on another colony's map, drop gear on " +
                       "another colony's map, banish, release prisoners, free slaves, abandon, settle, attack a " +
                       "settlement, change the relations between colonies, claim pawns or change the colony's " +
                       "storyteller or difficulty."));
        Assert.That(SitterTexts.OwnerHere("Ann's colony"),
            Is.EqualTo("A member of Ann's colony is in the game, so the colony is not away. Try again when it is."));
        Assert.That(SitterTexts.Back("Ann's colony"),
            Is.EqualTo("You left Ann's colony. Your own colony is back in your hands."));
        Assert.That(SitterTexts.Ended("Ann's colony", "time ran out"),
            Is.EqualTo("The sit of Ann's colony ended: time ran out."));
        Assert.That(SitterTexts.Refused("Ann"),
            Is.EqualTo("A colony sitter cannot do this. Ann can when they are back."));
        Assert.That(SitterTexts.Refused(null),
            Is.EqualTo("A colony sitter cannot do this. the owner can when they are back."));
        Assert.That(SitterTexts.RefusedLog("Trade", 17), Is.EqualTo("Sitter: refused Trade for a sitter in faction 17."));
        Assert.That(SitterTexts.EventStarted("Sam", "Ann's colony", 3600),
            Is.EqualTo("Sam is running Ann's colony for 1 h."));
        Assert.That(SitterTexts.EventEnded("Sam", "Ann's colony", 370, "time ran out"),
            Is.EqualTo("Sam ran Ann's colony for 6 h 10 m (time ran out)."));
    }

    [TestCase(22230L, "6 h 10 m")]
    [TestCase(2700L, "45 m")]
    [TestCase(0L, "1 m")]
    [TestCase(59L, "1 m")]
    [TestCase(60L, "1 m")]
    [TestCase(3600L, "1 h")]
    [TestCase(43200L, "12 h")]
    public void Duration(long seconds, string expected) =>
        Assert.That(SitterTexts.Duration(seconds), Is.EqualTo(expected));

    [Test]
    public void Counts()
    {
        Assert.That(SitterTexts.Counts(2, 1), Is.EqualTo("2 threats and 1 death"));
        Assert.That(SitterTexts.Counts(1, 2), Is.EqualTo("1 threat and 2 deaths"));
        Assert.That(SitterTexts.Counts(0, 3), Is.EqualTo("0 threats and 3 deaths"));
        Assert.That(SitterTexts.Counts(0, 0), Is.EqualTo("nothing"));
    }

    [Test]
    public void Reasons_OfTheMail()
    {
        Assert.That(SitterTexts.Reason(SitterEndReason.Expired, "Sam", null), Is.EqualTo("time ran out"));
        Assert.That(SitterTexts.Reason(SitterEndReason.OwnerBack, "Sam", null), Is.EqualTo("a member was back"));
        Assert.That(SitterTexts.Reason(SitterEndReason.MemberEnded, "Sam", "Ann"), Is.EqualTo("Ann ended it"));
        Assert.That(SitterTexts.Reason(SitterEndReason.AdminEnded, "Sam", null), Is.EqualTo("an admin ended it"));
        Assert.That(SitterTexts.Reason(SitterEndReason.SitterEnded, "Sam", null), Is.EqualTo("Sam ended it"));
        Assert.That(SitterTexts.Reason(SitterEndReason.NoMembers, "Sam", null), Is.EqualTo("no members were left"));
        Assert.That(SitterTexts.Reason(SitterEndReason.Disabled, "Sam", null), Is.EqualTo("sitters were turned off"));
    }

    [Test]
    public void ReasonsToTheSitter_AreReadFromHisSide()
    {
        Assert.That(SitterTexts.ReasonToSitter(SitterEndReason.OwnerBack, null), Is.EqualTo("the owner was back"));
        Assert.That(SitterTexts.ReasonToSitter(SitterEndReason.SitterEnded, null), Is.EqualTo("you ended it"));
        Assert.That(SitterTexts.ReasonToSitter(SitterEndReason.MemberEnded, "Ann"), Is.EqualTo("Ann ended it"));
    }

    [Test]
    public void Mail_IsThePlansExample()
    {
        var text = SitterTexts.Mail("Sam", "Hearth", true, 370, SitterEndReason.OwnerBack, null, 2, 1);

        Assert.That(text,
            Is.EqualTo("Sam ran Hearth for 6 h 10 m (a member was back). Reported by the colony's machines: " +
                       "2 threats and 1 death. Your History tab has the rest."));
    }

    [Test]
    public void Mail_NothingReported()
    {
        var text = SitterTexts.Mail("Sam", "Hearth", true, 45, SitterEndReason.Expired, null, 0, 0);

        Assert.That(text,
            Is.EqualTo("Sam ran Hearth for 45 m (time ran out). Reported by the colony's machines: nothing. " +
                       "Your History tab has the rest."));
    }

    [Test]
    public void Mail_AnUnusedGrant()
    {
        Assert.That(SitterTexts.Mail("Sam", "Hearth", false, 0, SitterEndReason.Expired, null, 0, 0),
            Is.EqualTo("Sam did not take Hearth. The sit ended (time ran out)."));
    }

    [TestCase(SitterEndReason.MemberEnded)]
    [TestCase(SitterEndReason.SitterEnded)]
    [TestCase(SitterEndReason.OwnerBack)]
    public void Mail_StaysWithin200Characters_ForLongNames(SitterEndReason reason)
    {
        var name = new string('n', 40);
        var colony = string.Join(", ", Enumerable.Repeat(name, 5)) + "'s colony";

        foreach (var taken in new[] { true, false })
        {
            var text = SitterTexts.Mail(name, colony, taken, 336 * 60 + 59, reason, name, 99999, 99999);

            Assert.That(text.Length, Is.LessThanOrEqualTo(200), text);
            Assert.That(text, Does.Contain(taken ? "Your History tab has the rest." : "The sit ended ("));
        }
    }

    [Test]
    public void Mail_CleansNamesOfControlCharacters()
    {
        var text = SitterTexts.Mail("Sa\nm‮", "Hea\rrth", true, 5, SitterEndReason.Expired, null, 0, 0);

        Assert.That(text.Any(c => char.IsControl(c) || c == '‮'), Is.False, text);
        Assert.That(text, Does.StartWith("Sam ran Hearth"));
    }

    [Test]
    public void WireWords_RoundTrip_ForEveryReason()
    {
        foreach (var reason in Enum.GetValues<SitterEndReason>())
        {
            Assert.That(SitterTexts.TryParseWire(SitterTexts.Wire(reason), out var back), Is.True);
            Assert.That(back, Is.EqualTo(reason));
        }

        Assert.That(SitterTexts.TryParseWire("nonsense", out _), Is.False);
        Assert.That(SitterTexts.TryParseWire(null, out _), Is.False);
    }

    // Every refusal of the sitter guards is named in the Take text, and the text names nothing the guards do not refuse
    [TestCase("trade")]
    [TestCase("give gifts")]
    [TestCase("pay tribute")]
    [TestCase("a ransom")]
    [TestCase("the price of an AI core request")]
    [TestCase("hand over quests")]
    [TestCase("send pods or a shuttle to give things to another faction or colony or to attack")]
    [TestCase("send the loaded quest shuttle away")]
    [TestCase("load a quest shuttle")]
    [TestCase("launch the ship to the stars")]
    [TestCase("launch a gravship")]
    [TestCase("enter another colony's map with a caravan")]
    [TestCase("use a royal permit on another colony's map")]
    [TestCase("drop gear on another colony's map")]
    [TestCase("banish")]
    [TestCase("release prisoners")]
    [TestCase("free slaves")]
    [TestCase("abandon")]
    [TestCase("settle")]
    [TestCase("attack a settlement")]
    [TestCase("change the relations between colonies")]
    [TestCase("claim pawns")]
    [TestCase("change the colony's storyteller or difficulty")]
    public void TheTakeText_NamesEveryRefusal(string refusal) =>
        Assert.That(SitterTexts.Take("Hearth", Until), Does.Contain(refusal));

    [Test]
    public void TheDocsTable_NamesTheDifficultyRefusal()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ClientSource.CommonFile("Multifaction/HeldCaravanRule.cs"))!, "..", "..", ".."));
        var joining = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(Path.Combine(root, "docs", "joining.md")), @"\s+", " ");
        Assert.That(joining, Does.Contain("change the colony's storyteller or difficulty"));
    }

    [Test]
    public void TheDifficultyRefusal_IsOnTheRefusedList()
    {
        Assert.That(SitterRules.RefusedNames, Does.Contain("ColonyDifficulty.Apply"));
    }

    [Test]
    public void TheTakeText_DoesNotPromiseGivingThingsAwayInGeneral()
    {
        // a sitter can still hand things to his own colony's people, so the text must not say he cannot give things away
        Assert.That(SitterTexts.Take("Hearth", Until), Does.Not.Contain("give things away"));
    }

    [Test]
    public void NoText_HasAnEmDash_OrAPrivateString()
    {
        var all = new List<string>();
        foreach (var f in typeof(SitterTexts).GetFields(BindingFlags.Public | BindingFlags.Static))
            if (f.FieldType == typeof(string)) all.Add((string)f.GetValue(null)!);

        all.Add(SitterTexts.Mail("Sam", "Hearth", true, 5, SitterEndReason.Expired, null, 1, 1));
        all.Add(SitterTexts.Take("Hearth", Until));
        all.Add(SitterTexts.GrantedToOwner("Sam", "Hearth", 5, Until));
        all.Add(SitterTexts.GrantLog("Ann", "Sam", 17, Until));
        all.Add(SitterTexts.EndLog("Sam", 17, "time ran out", 60));

        foreach (var text in all)
        {
            Assert.That(text, Does.Not.Contain("—"), text);
            Assert.That(text, Does.Not.Contain("–"), text);
        }
    }

    // ---- The operator lines and words that used to sit in the service (M6) ----

    [Test]
    public void TheOperatorLines_OfTheServiceAndTheFile_AreTheSameWordsAsBefore()
    {
        Assert.That(SitterTexts.LeftLog("Sam", 17), Is.EqualTo("Sitter: Sam left while running faction 17. The grant stays."));
        Assert.That(SitterTexts.SaveFailedLog("disk full"), Is.EqualTo(
            "Could not save Saved/sitters.toml: disk full. The change is kept in memory and written at the next change or at stop."));
        Assert.That(SitterTexts.SavedAgainLog, Is.EqualTo("Saved/sitters.toml was saved again."));
        Assert.That(SitterTexts.ReadFailedLog("denied"),
            Is.EqualTo("Sitter: could not read Saved/sitters.toml: denied. The table starts empty."));
        Assert.That(SitterTexts.LoadedLog(3), Is.EqualTo("Sitter: loaded 3 grants from Saved/sitters.toml."));
        Assert.That(SitterTexts.SetAsideLog("bad row"), Is.EqualTo(
            "Sitter: Saved/sitters.toml is unreadable (bad row). It is kept as sitters.toml.bad and the table starts empty."));
        Assert.That(SitterTexts.NotSetAsideLog("bad row", "locked"), Is.EqualTo(
            "Sitter: Saved/sitters.toml is unreadable (bad row) and could not be set aside: locked. The table starts empty."));
        Assert.That(SitterTexts.WhyNotLoggedIn, Is.EqualTo("not logged in"));
        Assert.That(SitterTexts.WhyRateLimited, Is.EqualTo("too many requests"));
        Assert.That((SitterTexts.ConsoleKey, SitterTexts.ServerName), Is.EqualTo(("console", "Server")));
    }

    [Test]
    public void TheMailReason_ReadsRightForEveryMemberWhoReadsIt()
    {
        foreach (SitterEndReason r in Enum.GetValues(typeof(SitterEndReason)))
            Assert.That(SitterTexts.Reason(r, "Sam", "Ann"), Does.Not.Contain("you"), r.ToString());
    }
}

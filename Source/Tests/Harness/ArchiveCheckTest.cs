using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>The pure half of expect-archive (world news design 8.2): its arguments, the match of one archive entry,
/// the count rule and the check text.</summary>
[TestFixture]
public class ArchiveCheckTest
{
    private static ArchiveEntryFacts Entry(ArchiveKind kind, int[]? worldObjects = null, int[]? things = null,
        int[]? maps = null) =>
        new(kind, worldObjects ?? [], things ?? [], maps ?? []);

    [Test]
    public void Parse_ReadsEveryPart()
    {
        var check = ArchiveCheck.Parse(["16", "message", "caravan:13", "1"]);

        check.Should().Be(new ArchiveCheckArgs(16, ArchiveKind.Message, new ArchiveSelector("caravan", 13), 1, null));
    }

    [Test]
    public void Parse_ReadsTheMax()
    {
        var check = ArchiveCheck.Parse(["16", "message", "caravan:13", "0", "0"]);

        check.Min.Should().Be(0);
        check.Max.Should().Be(0);
    }

    [Test]
    public void Parse_ReadsEveryKindAndTarget()
    {
        ArchiveCheck.Parse(["16", "letter", "map:3", "1"]).Should()
            .Be(new ArchiveCheckArgs(16, ArchiveKind.Letter, new ArchiveSelector("map", 3), 1, null));
        ArchiveCheck.Parse(["16", "dialog", "thing:901", "1"]).Should()
            .Be(new ArchiveCheckArgs(16, ArchiveKind.Dialog, new ArchiveSelector("thing", 901), 1, null));
        ArchiveCheck.Parse(["16", "any", "any", "1"]).Should()
            .Be(new ArchiveCheckArgs(16, ArchiveKind.Any, new ArchiveSelector("any", 0), 1, null));
    }

    [TestCase("x", "message", "any", "1", "expect-archive: the faction must be a faction id, got 'x'")]
    [TestCase("16", "note", "any", "1", "expect-archive: the kind must be message, letter, dialog or any, got 'note'")]
    [TestCase("16", "letter", "site:3", "1",
        "expect-archive: the target must be caravan:<id>, map:<id>, thing:<id> or any, got 'site:3'")]
    [TestCase("16", "letter", "map:x", "1",
        "expect-archive: the target must be caravan:<id>, map:<id>, thing:<id> or any, got 'map:x'")]
    [TestCase("16", "letter", "any", "-1", "expect-archive: the least count must be an integer of 0 or more, got '-1'")]
    public void Parse_RefusesBadValues(string faction, string kind, string target, string min, string reason)
    {
        var act = () => ArchiveCheck.Parse([faction, kind, target, min]);

        act.Should().Throw<ArgumentException>().Which.Message.Should().Be(reason);
    }

    [Test]
    public void Parse_RefusesABadMax()
    {
        var act = () => ArchiveCheck.Parse(["16", "any", "any", "0", "y"]);

        act.Should().Throw<ArgumentException>().Which.Message.Should()
            .Be("expect-archive: the most count must be an integer of 0 or more, got 'y'");
    }

    [Test]
    public void Parse_RefusesAMaxBelowTheMin()
    {
        var act = () => ArchiveCheck.Parse(["16", "any", "any", "2", "1"]);

        act.Should().Throw<ArgumentException>().Which.Message.Should()
            .Be("expect-archive: the most count 1 is below the least count 2");
    }

    [Test]
    public void Matches_ByKindAndTarget()
    {
        var letter = Entry(ArchiveKind.Letter, worldObjects: [13]);

        ArchiveCheck.Matches(ArchiveCheck.Parse(["16", "letter", "caravan:13", "1"]), letter).Should().BeTrue();
        ArchiveCheck.Matches(ArchiveCheck.Parse(["16", "message", "caravan:13", "1"]), letter).Should().BeFalse();
        ArchiveCheck.Matches(ArchiveCheck.Parse(["16", "letter", "caravan:14", "1"]), letter).Should().BeFalse();
    }

    [Test]
    public void Matches_EachTargetReadsItsOwnIds()
    {
        var entry = Entry(ArchiveKind.Message, worldObjects: [13], things: [901], maps: [3]);

        ArchiveCheck.Matches(ArchiveCheck.Parse(["16", "message", "map:3", "1"]), entry).Should().BeTrue();
        ArchiveCheck.Matches(ArchiveCheck.Parse(["16", "message", "thing:901", "1"]), entry).Should().BeTrue();
        ArchiveCheck.Matches(ArchiveCheck.Parse(["16", "message", "map:13", "1"]), entry).Should().BeFalse();
        ArchiveCheck.Matches(ArchiveCheck.Parse(["16", "message", "thing:13", "1"]), entry).Should().BeFalse();
        ArchiveCheck.Matches(ArchiveCheck.Parse(["16", "message", "caravan:901", "1"]), entry).Should().BeFalse();
    }

    [Test]
    public void Matches_AnyKindAndAnyTarget()
    {
        var any = ArchiveCheck.Parse(["16", "any", "any", "1"]);

        ArchiveCheck.Matches(any, Entry(ArchiveKind.Message)).Should().BeTrue();
        ArchiveCheck.Matches(any, Entry(ArchiveKind.Letter, worldObjects: [13])).Should().BeTrue();
        ArchiveCheck.Matches(any, Entry(ArchiveKind.Dialog)).Should().BeTrue();
        ArchiveCheck.Matches(ArchiveCheck.Parse(["16", "any", "caravan:13", "1"]),
            Entry(ArchiveKind.Dialog, worldObjects: [13])).Should().BeTrue();
        ArchiveCheck.Matches(ArchiveCheck.Parse(["16", "dialog", "any", "1"]), Entry(ArchiveKind.Letter))
            .Should().BeFalse();
    }

    [Test]
    public void Matches_AnEntryOfNoKnownKind_OnlyForKindAny()
    {
        var other = Entry(ArchiveKind.Any);

        ArchiveCheck.Matches(ArchiveCheck.Parse(["16", "any", "any", "1"]), other).Should().BeTrue();
        ArchiveCheck.Matches(ArchiveCheck.Parse(["16", "message", "any", "1"]), other).Should().BeFalse();
    }

    [Test]
    public void Holds_ReadsMinAndMax()
    {
        ArchiveCheck.Holds(1, 1, null).Should().BeTrue();
        ArchiveCheck.Holds(0, 1, null).Should().BeFalse();
        ArchiveCheck.Holds(1, 0, 0).Should().BeFalse();
        ArchiveCheck.Holds(0, 0, 0).Should().BeTrue();
    }

    [Test]
    public void Text_NamesWhatWasExpectedAndFound()
    {
        ArchiveCheck.Text(ArchiveCheck.Parse(["16", "message", "caravan:13", "1"]), 0).Should()
            .Be("faction 16 archive: expected 1 or more message naming caravan:13, found 0");
        ArchiveCheck.Text(ArchiveCheck.Parse(["17", "message", "caravan:13", "0", "0"]), 2).Should()
            .Be("faction 17 archive: expected 0 to 0 message naming caravan:13, found 2");
        ArchiveCheck.Text(ArchiveCheck.Parse(["16", "letter", "any", "1"]), 3).Should()
            .Be("faction 16 archive: expected 1 or more letter naming any, found 3");
    }

    // The bound since:<game tick> (A229): only the entries created at or after that tick count, the rule of
    // archive-census. Rows WM1, WM2 and WM2b bound both checks at the seed's start tick, so an entry the seed already
    // holds (two-colony-trade: the spectator's message on caravan 13 at tick 88758, the seed saved at 218542) is left
    // out.
    private const int SeedTick = 218542;

    private static ArchiveEntryFacts At(int tick, ArchiveKind kind = ArchiveKind.Message, int caravan = 13) =>
        new(kind, [caravan], [], [], tick);

    [Test]
    public void Parse_ReadsASinceBoundAfterTheMin()
    {
        ArchiveCheck.Parse(["16", "message", "caravan:13", "1", "since:218542"]).Should()
            .Be(new ArchiveCheckArgs(16, ArchiveKind.Message, new ArchiveSelector("caravan", 13), 1, null, SeedTick));
    }

    [Test]
    public void Parse_ReadsASinceBoundAfterTheMax()
    {
        ArchiveCheck.Parse(["17", "message", "caravan:13", "0", "0", "since:218542"]).Should()
            .Be(new ArchiveCheckArgs(17, ArchiveKind.Message, new ArchiveSelector("caravan", 13), 0, 0, SeedTick));
    }

    [Test]
    public void Parse_WithoutABound_HasNoSince()
    {
        ArchiveCheck.Parse(["17", "message", "caravan:13", "0", "0"]).Since.Should().BeNull();
        ArchiveCheck.Parse(["16", "message", "caravan:13", "1"]).Since.Should().BeNull();
    }

    [TestCase("since:x")]
    [TestCase("since:")]
    [TestCase("since:-1")]
    public void Parse_RefusesABadBound(string bound)
    {
        var act = () => ArchiveCheck.Parse(["16", "message", "caravan:13", "0", "0", bound]);

        act.Should().Throw<ArgumentException>().Which.Message.Should()
            .Be($"expect-archive: the bound must be since:<game tick of 0 or more>, got '{bound}'");
    }

    [Test]
    public void Parse_RefusesASixthArgumentThatIsNoBound()
    {
        var act = () => ArchiveCheck.Parse(["16", "message", "caravan:13", "0", "since:5", "1"]);

        act.Should().Throw<ArgumentException>().Which.Message.Should()
            .Be("expect-archive: the bound must be since:<game tick of 0 or more>, got '1'");
    }

    [Test]
    public void Parse_RefusesNineArguments()
    {
        var act = () => ArchiveCheck.Parse(
            ["16", "letter", "any", "0", "0", "def:A", "label:b", "since:5", "since:6"]);

        act.Should().Throw<ArgumentException>().Which.Message.Should()
            .Be("expect-archive takes 4 to 8 arguments, got 9");
    }

    [Test]
    public void Parse_RefusesAnExtraSince()
    {
        var act = () => ArchiveCheck.Parse(["16", "message", "caravan:13", "0", "0", "since:5", "since:6"]);

        act.Should().Throw<ArgumentException>().Which.Message.Should()
            .Be("expect-archive: the bound must be since:<game tick of 0 or more>, got 'since:5'");
    }

    // The def and label parts of expect-archive (R-RI2): letters of one def whose label holds one word.
    [Test]
    public void Parse_TakesDefAndLabel_BeforeSince()
    {
        var check = ArchiveCheck.Parse(
            ["5", "letter", "any", "1", "def:NeutralEvent", "label:festival", "since:267233"]);

        check.LetterDef.Should().Be("NeutralEvent");
        check.LabelWord.Should().Be("festival");
        check.Since.Should().Be(267233);
        check.Max.Should().BeNull();
    }

    [Test]
    public void Parse_TakesDefAndLabel_AfterTheMax()
    {
        var check = ArchiveCheck.Parse(["5", "letter", "any", "0", "0", "def:NeutralEvent", "label:festival"]);

        check.Max.Should().Be(0);
        check.LetterDef.Should().Be("NeutralEvent");
        check.LabelWord.Should().Be("festival");
        check.Since.Should().BeNull();
    }

    [Test]
    public void Parse_RefusesDefOnAKindOtherThanLetter()
    {
        var act = () => ArchiveCheck.Parse(["5", "message", "any", "1", "def:NeutralEvent"]);

        act.Should().Throw<ArgumentException>().Which.Message.Should().Contain("def: needs the kind letter");
    }

    [Test]
    public void Parse_RefusesLabelOnAKindOtherThanLetter()
    {
        var act = () => ArchiveCheck.Parse(["5", "any", "any", "1", "label:festival"]);

        act.Should().Throw<ArgumentException>().Which.Message.Should().Contain("label: needs the kind letter");
    }

    [TestCase("def:", "expect-archive: the def must be def:<LetterDef>, got 'def:'")]
    [TestCase("label:", "expect-archive: the label must be label:<word>, got 'label:'")]
    public void Parse_RefusesAnEmptyDefOrLabel(string part, string reason)
    {
        var act = () => ArchiveCheck.Parse(["5", "letter", "any", "1", part]);

        act.Should().Throw<ArgumentException>().Which.Message.Should().Be(reason);
    }

    [Test]
    public void Parse_RefusesTheLabelBeforeTheDef()
    {
        var act = () => ArchiveCheck.Parse(["5", "letter", "any", "1", "label:a", "def:B"]);

        act.Should().Throw<ArgumentException>().Which.Message.Should()
            .Be("expect-archive: the parts must come in the order def:, label:, since:, got 'label:a'");
    }

    [Test]
    public void Matches_CountsOnlyTheDef_AndTheLabelWordIgnoringCase()
    {
        var check = ArchiveCheck.Parse(["5", "letter", "any", "1", "def:NeutralEvent", "label:FESTIVAL"]);
        ArchiveEntryFacts Letter(string def, string label) =>
            new(ArchiveKind.Letter, [], [], [], 0, def, label);

        ArchiveCheck.Matches(check, Letter("NeutralEvent", "Festival day")).Should().BeTrue();
        ArchiveCheck.Matches(check, Letter("ThreatBig", "Festival day")).Should().BeFalse();
        ArchiveCheck.Matches(check, Letter("NeutralEvent", "Traders")).Should().BeFalse();
        ArchiveCheck.Matches(check, Letter("neutralevent", "Festival day")).Should().BeFalse();
    }

    [Test]
    public void Text_NamesTheDefAndTheLabel()
    {
        var check = ArchiveCheck.Parse(["5", "letter", "any", "1", "def:NeutralEvent", "label:festival", "since:9"]);

        ArchiveCheck.Text(check, 2).Should().Be(
            "faction 5 archive: expected 1 or more letter naming any def:NeutralEvent label:festival since tick 9, found 2");
    }

    [Test]
    public void Matches_ABoundLeavesOutTheEntriesCreatedBeforeIt()
    {
        var bounded = ArchiveCheck.Parse(["17", "message", "caravan:13", "0", "0", "since:218542"]);

        ArchiveCheck.Matches(bounded, At(88758)).Should().BeFalse();
        ArchiveCheck.Matches(bounded, At(SeedTick - 1)).Should().BeFalse();
        ArchiveCheck.Matches(bounded, At(SeedTick)).Should().BeTrue();
        ArchiveCheck.Matches(bounded, At(253593)).Should().BeTrue();
        ArchiveCheck.Matches(bounded, At(253593, ArchiveKind.Letter)).Should().BeFalse();
        ArchiveCheck.Matches(bounded, At(253593, caravan: 14)).Should().BeFalse();
    }

    [Test]
    public void Matches_WithoutABound_CountsEveryTick()
    {
        var unbounded = ArchiveCheck.Parse(["17", "message", "caravan:13", "0", "0"]);

        ArchiveCheck.Matches(unbounded, At(1)).Should().BeTrue();
        ArchiveCheck.Matches(unbounded, At(88758)).Should().BeTrue();
    }

    // The two-colony-trade archives of the A219 rig run (RWM-report): the seed's entries come before its tick 218542,
    // the run's arrival after it (306498 on the branch, 253593 on the control).
    [Test]
    public void TheRowsChecks_TellTheBranchFromTheControlOnTheSeed()
    {
        var own = ArchiveCheck.Parse(["16", "message", "caravan:13", "1", "since:218542"]);
        var spectators = ArchiveCheck.Parse(["17", "message", "caravan:13", "0", "0", "since:218542"]);
        int Count(ArchiveCheckArgs check, params ArchiveEntryFacts[] archive) =>
            archive.Count(e => ArchiveCheck.Matches(check, e));

        // Branch: faction 16 holds the seed's "formed" message (tick 1) and the run's arrival; the spectator archive
        // holds only the seed's arrival.
        var branchOwn = Count(own, At(1), At(306498));
        var branchSpectators = Count(spectators, At(88758));
        ArchiveCheck.Holds(branchOwn, own.Min, own.Max).Should().BeTrue();
        ArchiveCheck.Holds(branchSpectators, spectators.Min, spectators.Max).Should().BeTrue();
        ArchiveCheck.Text(own, branchOwn).Should()
            .Be("faction 16 archive: expected 1 or more message naming caravan:13 since tick 218542, found 1");
        ArchiveCheck.Text(spectators, branchSpectators).Should()
            .Be("faction 17 archive: expected 0 to 0 message naming caravan:13 since tick 218542, found 0");

        // Control: the run's arrival lands in the spectator archive.
        var controlOwn = Count(own, At(1));
        var controlSpectators = Count(spectators, At(88758), At(253593));
        ArchiveCheck.Holds(controlOwn, own.Min, own.Max).Should().BeFalse();
        ArchiveCheck.Holds(controlSpectators, spectators.Min, spectators.Max).Should().BeFalse();
        ArchiveCheck.Text(own, controlOwn).Should()
            .Be("faction 16 archive: expected 1 or more message naming caravan:13 since tick 218542, found 0");
        ArchiveCheck.Text(spectators, controlSpectators).Should()
            .Be("faction 17 archive: expected 0 to 0 message naming caravan:13 since tick 218542, found 1");
    }

    [Test]
    public void LetterItem_IsFnvOfTheIdAndTheDefHash()
    {
        ArchiveCheck.LetterItem(5, 100).Should().Be(Fnv64.OfInts(5, 100));
    }

    // expect-news <view|stack> <kind> <match> <min> [max] (world news design 6.8, row WM5).

    private static NewsEntryFacts News(ArchiveKind kind, int id = 1, string? letterDef = null, string label = "") =>
        new(kind, id, letterDef, label);

    [Test]
    public void ParseNews_ReadsEveryPart()
    {
        var check = ArchiveCheck.ParseNews(["view", "message", "text:aurora", "1"]);

        check.Should().Be(new NewsCheckArgs(NewsSource.View, ArchiveKind.Message, new NewsMatch("text", "aurora", 0),
            1, null));
    }

    [Test]
    public void ParseNews_ReadsEveryMatchFormAndTheMax()
    {
        ArchiveCheck.ParseNews(["stack", "letter", "def:PositiveEvent", "1"]).Should()
            .Be(new NewsCheckArgs(NewsSource.Stack, ArchiveKind.Letter, new NewsMatch("def", "PositiveEvent", 0), 1,
                null));
        ArchiveCheck.ParseNews(["view", "any", "id:7", "0", "0"]).Should()
            .Be(new NewsCheckArgs(NewsSource.View, ArchiveKind.Any, new NewsMatch("id", "", 7), 0, 0));
        ArchiveCheck.ParseNews(["view", "dialog", "any", "2", "3"]).Should()
            .Be(new NewsCheckArgs(NewsSource.View, ArchiveKind.Dialog, new NewsMatch("any", "", 0), 2, 3));
        ArchiveCheck.ParseNews(["stack", "any", "text:Aurora", "1"]).Match.Should()
            .Be(new NewsMatch("text", "Aurora", 0));
    }

    [TestCase("map", "message", "any", "1", "expect-news: the source must be view or stack, got 'map'")]
    [TestCase("view", "note", "any", "1", "expect-news: the kind must be message, letter, dialog or any, got 'note'")]
    [TestCase("view", "message", "word", "1",
        "expect-news: the match must be any, def:<letter def>, text:<word> or id:<n>, got 'word'")]
    [TestCase("view", "message", "text:", "1",
        "expect-news: the match must be any, def:<letter def>, text:<word> or id:<n>, got 'text:'")]
    [TestCase("view", "letter", "def:", "1",
        "expect-news: the match must be any, def:<letter def>, text:<word> or id:<n>, got 'def:'")]
    [TestCase("view", "letter", "id:x", "1",
        "expect-news: the match must be any, def:<letter def>, text:<word> or id:<n>, got 'id:x'")]
    [TestCase("view", "letter", "site:3", "1",
        "expect-news: the match must be any, def:<letter def>, text:<word> or id:<n>, got 'site:3'")]
    [TestCase("view", "message", "def:PositiveEvent", "1",
        "expect-news: def:<letter def> matches letters only, so the kind must be letter or any, got 'message'")]
    [TestCase("stack", "message", "any", "1",
        "expect-news: the letter stack holds letters only, so the kind must be letter or any, got 'message'")]
    [TestCase("view", "letter", "any", "-1", "expect-news: the least count must be an integer of 0 or more, got '-1'")]
    public void ParseNews_RefusesBadValues(string source, string kind, string match, string min, string reason)
    {
        var act = () => ArchiveCheck.ParseNews([source, kind, match, min]);

        act.Should().Throw<ArgumentException>().Which.Message.Should().Be(reason);
    }

    [Test]
    public void ParseNews_RefusesABadCountOfArguments()
    {
        var few = () => ArchiveCheck.ParseNews(["view", "any", "any"]);
        var many = () => ArchiveCheck.ParseNews(["view", "any", "any", "0", "1", "2"]);

        few.Should().Throw<ArgumentException>().Which.Message.Should().Be("expect-news takes 4 to 5 arguments, got 3");
        many.Should().Throw<ArgumentException>().Which.Message.Should().Be("expect-news takes 4 to 5 arguments, got 6");
    }

    [Test]
    public void ParseNews_RefusesABadMax()
    {
        var bad = () => ArchiveCheck.ParseNews(["view", "any", "any", "0", "y"]);
        var below = () => ArchiveCheck.ParseNews(["view", "any", "any", "2", "1"]);

        bad.Should().Throw<ArgumentException>().Which.Message.Should()
            .Be("expect-news: the most count must be an integer of 0 or more, got 'y'");
        below.Should().Throw<ArgumentException>().Which.Message.Should()
            .Be("expect-news: the most count 1 is below the least count 2");
    }

    [Test]
    public void MatchesNews_Any_ReadsOnlyTheKind()
    {
        var anyMessage = ArchiveCheck.ParseNews(["view", "message", "any", "1"]);
        var anyAtAll = ArchiveCheck.ParseNews(["view", "any", "any", "1"]);

        ArchiveCheck.MatchesNews(anyMessage, News(ArchiveKind.Message)).Should().BeTrue();
        ArchiveCheck.MatchesNews(anyMessage, News(ArchiveKind.Letter, letterDef: "PositiveEvent")).Should().BeFalse();
        ArchiveCheck.MatchesNews(anyAtAll, News(ArchiveKind.Dialog)).Should().BeTrue();
        ArchiveCheck.MatchesNews(anyAtAll, News(ArchiveKind.Any)).Should().BeTrue();
        ArchiveCheck.MatchesNews(anyMessage, News(ArchiveKind.Any)).Should().BeFalse();
    }

    [Test]
    public void MatchesNews_Def_ReadsTheLetterDefExactly()
    {
        var check = ArchiveCheck.ParseNews(["stack", "letter", "def:PositiveEvent", "1"]);
        var anyKind = ArchiveCheck.ParseNews(["view", "any", "def:PositiveEvent", "1"]);

        ArchiveCheck.MatchesNews(check, News(ArchiveKind.Letter, letterDef: "PositiveEvent")).Should().BeTrue();
        ArchiveCheck.MatchesNews(check, News(ArchiveKind.Letter, letterDef: "positiveevent")).Should().BeFalse();
        ArchiveCheck.MatchesNews(check, News(ArchiveKind.Letter, letterDef: "NegativeEvent")).Should().BeFalse();
        ArchiveCheck.MatchesNews(check, News(ArchiveKind.Letter)).Should().BeFalse();
        ArchiveCheck.MatchesNews(anyKind, News(ArchiveKind.Message, label: "PositiveEvent")).Should().BeFalse();
    }

    [Test]
    public void MatchesNews_Text_FindsTheWordInTheLabelInAnyCase()
    {
        var check = ArchiveCheck.ParseNews(["view", "message", "text:aurora", "1"]);

        ArchiveCheck.MatchesNews(check, News(ArchiveKind.Message, label: "The aurora is ending.")).Should().BeTrue();
        ArchiveCheck.MatchesNews(check, News(ArchiveKind.Message, label: "AURORA")).Should().BeTrue();
        ArchiveCheck.MatchesNews(check, News(ArchiveKind.Message, label: "The solar flare is ending.")).Should()
            .BeFalse();
        ArchiveCheck.MatchesNews(check, News(ArchiveKind.Letter, letterDef: "PositiveEvent", label: "Aurora"))
            .Should().BeFalse();
    }

    [Test]
    public void MatchesNews_Id_ReadsTheEntryId()
    {
        var check = ArchiveCheck.ParseNews(["view", "any", "id:7", "1"]);

        ArchiveCheck.MatchesNews(check, News(ArchiveKind.Message, id: 7)).Should().BeTrue();
        ArchiveCheck.MatchesNews(check, News(ArchiveKind.Letter, id: 7, letterDef: "NegativeEvent")).Should().BeTrue();
        ArchiveCheck.MatchesNews(check, News(ArchiveKind.Message, id: 70)).Should().BeFalse();
    }

    [Test]
    public void NewsText_NamesTheSourceWhatWasExpectedAndFound()
    {
        ArchiveCheck.NewsText(ArchiveCheck.ParseNews(["view", "message", "text:aurora", "1"]), 0).Should()
            .Be("history view: expected 1 or more message matching text:aurora, found 0");
        ArchiveCheck.NewsText(ArchiveCheck.ParseNews(["stack", "letter", "def:PositiveEvent", "1", "1"]), 2).Should()
            .Be("letter stack: expected 1 to 1 letter matching def:PositiveEvent, found 2");
        ArchiveCheck.NewsText(ArchiveCheck.ParseNews(["view", "any", "id:7", "0", "0"]), 0).Should()
            .Be("history view: expected 0 to 0 any matching id:7, found 0");
        ArchiveCheck.NewsText(ArchiveCheck.ParseNews(["view", "dialog", "any", "1"]), 3).Should()
            .Be("history view: expected 1 or more dialog matching any, found 3");
    }
}

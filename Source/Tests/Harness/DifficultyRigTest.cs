using FluentAssertions;
using Multiplayer.Common.Multifaction;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>The pure half of the colony difficulty rows (Task 9): the dial table, the readings' text, the arguments of the
/// verbs and the read keys' subjects.</summary>
[TestFixture]
public class DifficultyRigTest
{
    private static string[] A(string args) => args.Split(' ');

    private static string[] Names => DifficultyRig.Dials.Select(d => d.Name).ToArray();

    // ---- the table ----

    [Test]
    public void TheDialTable_NamesEveryFieldTheProductKnowsAndNothingElse()
    {
        var product = DifficultyRanges.All.Select(r => r.Field)
            .Concat(DifficultyRanges.Flags)
            .Concat(DifficultyRanges.OtherSaved.Where(f => f != "anomalyPlaystyleDef"))
            .Concat(DifficultyRanges.Unsaved);
        Names.Should().BeEquivalentTo(product);
        Names.Should().OnlyHaveUniqueItems();
    }

    [Test]
    public void TheDialTable_MatchesTheDecompileTranscription()
    {
        var saved = DifficultyDecompile.Saved.Select(f => f.Name);
        var notSaved = DifficultyDecompile.NotSaved.Where(f => f.Type != "object").Select(f => f.Name);
        Names.Should().BeEquivalentTo(saved.Concat(notSaved));
    }

    [Test]
    public void TheDialKinds_FollowTheDecompiledTypes()
    {
        foreach (var field in DifficultyDecompile.Saved.Concat(DifficultyDecompile.NotSaved.Where(f => f.Type != "object")))
            DifficultyRig.Find(field.Name)!.Kind.Should().Be(field.Type == "bool" ? DifficultyRig.DialKind.Bool
                : DifficultyRig.DialKind.Float, field.Name);
    }

    [Test]
    public void OnlyTheSavedFieldThatIsNoDial_IsReadOnly()
    {
        DifficultyRig.Dials.Where(d => !d.Settable).Select(d => d.Name).Should().Equal("minThreatPointsRangeCeiling");
        DifficultyRig.UnsavedDial.Should().Be(DifficultyRanges.Unsaved.Single());
        DifficultyRig.Find(DifficultyRig.UnsavedDial)!.Settable.Should().BeTrue("a row sends the value a reload does not keep");
    }

    // ---- the text of a reading ----

    [TestCase(0.1f, "0.1")]
    [TestCase(1f, "1")]
    [TestCase(2.5f, "2.5")]
    [TestCase(0.6f, "0.6")]
    [TestCase(-7f, "-7")]
    [TestCase(1.55f, "1.55")]
    [TestCase(0f, "0")]
    public void FloatsPrintAsTheShortestRoundTrip(float value, string text) =>
        DifficultyRig.FormatFloat(value).Should().Be(text);

    [Test]
    public void TheLine_HoldsEveryDialInTableOrderAndThePlaystyle()
    {
        var values = DifficultyRig.Dials.Select((d, i) => "v" + i).ToList();
        var line = DifficultyRig.Line(values, "Standard");
        var parts = line.Split(';');
        parts.Should().HaveCount(DifficultyRig.Dials.Count + 1);
        parts[0].Should().Be("threatScale=v0");
        parts[^2].Should().Be("childShamblersAllowed=v" + (DifficultyRig.Dials.Count - 1));
        parts[^1].Should().Be("playstyle=Standard");
    }

    [Test]
    public void TheHash_IsSixteenHexDigitsAndMovesWithAnyDial()
    {
        var one = DifficultyRig.Hash("threatScale=1");
        one.Should().MatchRegex("^[0-9a-f]{16}$");
        DifficultyRig.Hash("threatScale=1").Should().Be(one);
        DifficultyRig.Hash("threatScale=1.01").Should().NotBe(one);
    }

    // ---- the arguments of the verbs ----

    [Test]
    public void Assignments_ParseFloatsAndFlags()
    {
        var parsed = DifficultyRig.ParseAssignments(A("18 Custom threatScale=2.5 allowTraps=false classicMortars=true"), 2, out var reason)!;
        reason.Should().BeNull();
        parsed.Should().HaveCount(3);
        parsed[0].Dial.Name.Should().Be("threatScale");
        parsed[0].Number.Should().Be(2.5f);
        parsed[1].Flag.Should().BeFalse();
        parsed[2].Flag.Should().BeTrue();
    }

    [Test]
    public void AnOutOfRangeNumber_IsThePlansToSend()
    {
        // The range is the product's refusal; the row sends the value to see it refused.
        DifficultyRig.ParseAssignments(A("18 Custom threatScale=9"), 2, out var reason)!.Single().Number.Should().Be(9f);
        reason.Should().BeNull();
    }

    [TestCase("a=", "a dial is written field=value, got 'a='")]
    [TestCase("=1", "a dial is written field=value, got '=1'")]
    [TestCase("threatScale", "a dial is written field=value, got 'threatScale'")]
    [TestCase("threatscale=1", "no dial of the table")]
    [TestCase("minThreatPointsRangeCeiling=5", "'minThreatPointsRangeCeiling' is read only")]
    [TestCase("allowTraps=maybe", "allowTraps takes true or false, got 'maybe'")]
    [TestCase("threatScale=x", "threatScale takes a number, got 'x'")]
    [TestCase("threatScale=NaN", "threatScale takes a number, got 'NaN'")]
    [TestCase("threatScale=Infinity", "threatScale takes a number, got 'Infinity'")]
    public void Assignments_RefuseABadDial(string arg, string reasonPart)
    {
        DifficultyRig.ParseAssignments(["18", "Custom", arg], 2, out var reason).Should().BeNull();
        reason.Should().Contain(reasonPart);
    }

    [Test]
    public void ADialSetTwice_IsRefused()
    {
        DifficultyRig.ParseAssignments(A("18 Custom threatScale=1 threatScale=2"), 2, out var reason).Should().BeNull();
        reason.Should().Contain("'threatScale' is set twice");
    }

    [TestCase("difficulty-set", "18 Rough", null)]
    [TestCase("difficulty-set", "$aFaction Custom threatScale=2.5 cropYieldFactor=0.5", null)]
    [TestCase("forge-difficulty-set", "$aFaction Extreme", null)]
    [TestCase("difficulty-set", "18", "difficulty-set takes a faction, a difficulty def and field=value dials, got 1 arguments")]
    [TestCase("difficulty-set", "x Rough", "difficulty-set: the faction must be a faction id or a $name, got 'x'")]
    [TestCase("difficulty-set", "18 Rough.x", "difficulty-set: the difficulty def must be one def name, got 'Rough.x'")]
    [TestCase("difficulty-set", "18 Rough nonsense=1", "difficulty-set: 'nonsense' is no dial of the table")]
    public void CheckSet_JudgesTheArguments(string verb, string args, string? reasonPart)
    {
        var reason = DifficultyRig.CheckSet(verb, A(args));
        if (reasonPart == null) reason.Should().BeNull();
        else reason.Should().StartWith(reasonPart);
    }

    [Test]
    public void TheOtherVerbs_TakeTheirOwnArguments()
    {
        DifficultyRig.CheckColonyAndDef("storyteller-set", "storyteller def", A("18 Randy")).Should().BeNull();
        DifficultyRig.CheckColonyAndDef("storyteller-set", "storyteller def", A("18")).Should().Be("storyteller-set takes 2 arguments, got 1");
        DifficultyRig.CheckColonyAndDef("storyteller-set", "storyteller def", A("18 Ran.dy")).Should()
            .Be("storyteller-set: the storyteller def must be one def name, got 'Ran.dy'");
        DifficultyRig.CheckColonyAndDef("forge-admin-apply", "difficulty def", A("$bFaction Rough")).Should().BeNull();
        DifficultyRig.CheckColonyOnly("difficulty-draft", A("$aFaction")).Should().BeNull();
        DifficultyRig.CheckColonyOnly("difficulty-draft", A("a")).Should().Be("difficulty-draft: the faction must be a faction id or a $name, got 'a'");
        DifficultyRig.CheckMode(A("locked")).Should().BeNull();
        DifficultyRig.CheckMode(A("free")).Should().BeNull();
        DifficultyRig.CheckMode(A("Locked")).Should().Be("forge-difficulty-mode: the mode must be free or locked, got 'Locked'");
    }

    // ---- colonies and maps in a subject ----

    [TestCase("18", true)]
    [TestCase("$aFaction", true)]
    [TestCase("spectator", true)]
    [TestCase("newest", true)]
    [TestCase("Spectator", false)]
    [TestCase("second", false)]
    public void AColonyRef(string text, bool ok) => DifficultyRig.IsColonyRef(text).Should().Be(ok);

    [Test]
    public void TheSubjectsOfTheKeys()
    {
        DifficultyRig.IsColonyDial("$aFaction:threatScale").Should().BeTrue();
        DifficultyRig.IsColonyDial("newest:childShamblersAllowed").Should().BeTrue();
        DifficultyRig.IsColonyDial("newest:nonsense").Should().BeFalse();
        DifficultyRig.IsColonyDial("threatScale").Should().BeFalse();
        DifficultyRig.IsColonyPair("newest:spectator").Should().BeTrue();
        DifficultyRig.IsColonyPair("18:$bFaction").Should().BeTrue();
        DifficultyRig.IsColonyPair("18").Should().BeFalse();
        DifficultyRig.IsMapPair("$aMap:$bMap").Should().BeTrue();
        DifficultyRig.IsMapPair("0:1").Should().BeTrue();
        DifficultyRig.IsMapPair("0").Should().BeFalse();
        DifficultyRig.IsMapPair("spectator:1").Should().BeFalse();
    }

    [Test]
    public void ResolveNamesTheNewestColonyAndTheSpectator()
    {
        DifficultyRig.Resolve("newest", [16, 21, 18], 3).Should().Be(21);
        DifficultyRig.Resolve("newest", [], 3).Should().BeNull();
        DifficultyRig.Resolve("spectator", [16], 3).Should().Be(3);
        DifficultyRig.Resolve("spectator", [16], null).Should().BeNull();
        DifficultyRig.Resolve("16", [16], 3).Should().Be(16);
        DifficultyRig.Resolve("x", [16], 3).Should().BeNull();
    }

    [TestCase(5f, 3f, "167")]
    [TestCase(3f, 5f, "60")]
    [TestCase(4f, 4f, "100")]
    [TestCase(220f, 35f, "629")]
    [TestCase(4f, 0f, "none")]
    public void ThePercentOfTwoThreatPoints(float first, float second, string word) => DifficultyRig.Percent(first, second).Should().Be(word);

    [Test]
    public void TheProbeScale_IsTheRangeMaximumOfThreatScale() =>
        ((double)DifficultyRig.ProbeThreatScale).Should().Be(Multiplayer.Common.Multifaction.DifficultyRanges.All
            .Single(r => r.Field == "threatScale").Max);

    [TestCase(224.6f, "225")]
    [TestCase(35f, "35")]
    [TestCase(70.5f, "71")]
    [TestCase(0f, "0")]
    [TestCase(-1f, "0")]
    [TestCase(float.NaN, "nan")]
    public void TheReadingOfThreatPoints_IsAWholeNumberOrNan(float points, string word) => DifficultyRig.WholePoints(points).Should().Be(word);

    // ---- the read keys ----

    private static readonly string[] Keys =
    [
        "storyteller-def", "difficulty-def", "dial", "dial-line", "dial-hash", "comps", "cooldown-left", "last-change",
        "difficulty-mode", "same-difficulty", "difficulty-aliases", "colonies", "threat-ratio", "dont-sync",
        "refusals", "threat-points", "threat-probe",
    ];

    [Test]
    public void TheNewKeys_AreRegistered() =>
        DlcChecks.ReadKeys.Select(k => k.Key).Should().Contain(Keys);

    [TestCase("storyteller-def $aFaction Cassandra", null)]
    [TestCase("storyteller-def spectator Cassandra", null)]
    [TestCase("storyteller-def newest *", null)]
    [TestCase("storyteller-def x *", "expect-read: storyteller-def needs a faction id, spectator or newest, got 'x'")]
    [TestCase("difficulty-def $bFaction Rough", null)]
    [TestCase("dial $aFaction:threatScale 1", null)]
    [TestCase("dial newest:childShamblersAllowed true", null)]
    [TestCase("dial $aFaction:nonsense 1", "expect-read: dial needs <colony>:<dial>, got '$aFaction:nonsense'")]
    [TestCase("dial $aFaction 1", "expect-read: dial needs <colony>:<dial>, got '$aFaction'")]
    [TestCase("dial-line $aFaction *>pre", null)]
    [TestCase("dial-hash $aFaction $pre", null)]
    [TestCase("comps $aFaction *", null)]
    [TestCase("cooldown-left $aFaction >0", null)]
    [TestCase("last-change $aFaction none", null)]
    [TestCase("difficulty-mode - free", null)]
    [TestCase("difficulty-mode 5 free", "expect-read: difficulty-mode takes - as its subject, got '5'")]
    [TestCase("same-difficulty newest:spectator false", null)]
    [TestCase("same-difficulty newest false", "expect-read: same-difficulty needs <colony>:<colony>, got 'newest'")]
    [TestCase("difficulty-aliases - 0", null)]
    [TestCase("colonies - 2", null)]
    [TestCase("threat-ratio $aMap:$bMap >200", null)]
    [TestCase("threat-ratio $aMap 100", "expect-read: threat-ratio needs <mapId>:<mapId>, got '$aMap'")]
    [TestCase("dont-sync - false", null)]
    [TestCase("threat-points $aMap >$ceilA", null)]
    [TestCase("threat-points 0 *>pA", null)]
    [TestCase("threat-probe $aMap >$ceilA", null)]
    [TestCase("threat-probe x 5", "expect-read: threat-probe needs a map id, got 'x'")]
    [TestCase("threat-points - 5", "expect-read: threat-points needs a map id, got '-'")]
    public void TheNewKeys_ValidateTheirSubjects(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", A(args)).Should().Be(reason);

    [Test]
    public void TheNewKeys_CanBeWaitedFor()
    {
        DlcChecks.CheckRead("wait-read", A("difficulty-aliases - >0 aliased")).Should().BeNull();
        DlcChecks.CheckRead("wait-read", A("colonies - >1 made")).Should().BeNull();
    }

    // ---- the verbs in a plan ----

    private const string Header = "role = a\nevents = X:\\harness-root\\runs\\r\\a\\harness\\events.log\n";

    [TestCase("difficulty-set 18 Rough", 2)]
    [TestCase("difficulty-set 18 Custom threatScale=2.5 allowTraps=false", 4)]
    [TestCase("forge-difficulty-set 18 Extreme", 2)]
    [TestCase("storyteller-set 18 Randy", 2)]
    [TestCase("forge-admin-apply 18 Rough", 2)]
    [TestCase("forge-difficulty-mode locked", 1)]
    [TestCase("difficulty-draft 18", 1)]
    [TestCase("set-classic-mortars", 0)]
    [TestCase("set-world-classic-mortars", 0)]
    public void TheVerbsParseInAPlan(string step, int args)
    {
        var plan = PlanParser.Parse(Header + "when playing do " + step + "\n");
        plan.Steps[0].Verb.Should().Be(step.Split(' ')[0]);
        plan.Steps[0].Args.Should().HaveCount(args);
    }

    [TestCase("difficulty-set 18", "difficulty-set takes 2 to 40 arguments, got 1")]
    [TestCase("difficulty-set 18 Rough nonsense=1", "difficulty-set: 'nonsense' is no dial of the table")]
    [TestCase("storyteller-set 18", "storyteller-set takes 2 arguments, got 1")]
    [TestCase("forge-difficulty-mode maybe", "forge-difficulty-mode: the mode must be free or locked, got 'maybe'")]
    [TestCase("difficulty-draft", "difficulty-draft takes 1 arguments, got 0")]
    public void TheVerbsRefuseBadArguments(string step, string reasonStart)
    {
        var act = () => PlanParser.Parse(Header + "when playing do " + step + "\n");
        act.Should().Throw<PlanException>().Where(e => e.Reason.StartsWith(reasonStart));
    }

    [Test]
    public void TheVerbsAreRegisteredWhereTheDriverTableIs()
    {
        var verbs = new[]
        {
            "difficulty-set", "forge-difficulty-set", "storyteller-set", "forge-admin-apply", "forge-difficulty-mode",
            "difficulty-draft", "set-classic-mortars", "set-world-classic-mortars",
        };
        PlanVerbs.ArgCounts.Keys.Should().Contain(verbs);
        var table = File.ReadAllText(Path.Combine(DriverRulesTest.FindRepositoryRoot(), "Source/HarnessDriver/Verbs.cs"));
        foreach (var verb in verbs)
            table.Should().Contain($"[\"{verb}\"]", verb);
    }
}

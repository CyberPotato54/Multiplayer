using System.Globalization;
using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// The colony difficulty rows (Task 9): registration, the plans' shape, the plan cursor's rule (no step waits for a signal, every
/// plan reaches its end) and a model of the product that each row's plan is run against. The model is a stand-in written for
/// this test: it runs the commands and the reads of a row on two PCs, once as the product should behave and once per wrong
/// product the row names, and the row must pass on the first and fail on every other. It checks the plans' logic, not the game.
/// The model's reads of same-difficulty, difficulty-aliases and colonies return constants, so no model run can fail on them: the
/// watcher rows are walked through the real PlanCursor instead, and cd-plain and cd-world-pin run on a model of a load.
/// </summary>
[TestFixture]
public class ColonyDifficultyScenariosTest
{
    private const string RunDir = "/runs/r";
    private const int Start = 39000;

    private static readonly string[] Keys =
    [
        "storyteller-def", "difficulty-def", "dial", "dial-line", "dial-hash", "comps", "cooldown-left", "last-change",
        "difficulty-mode", "same-difficulty", "difficulty-aliases", "colonies", "threat-ratio", "dont-sync",
        "refusals", "threat-points", "threat-probe",
    ];

    private static readonly string[] Rows =
        ["cd-change", "cd-refusals", "cd-new-colony", "cd-rejoin", "cd-maps", "cd-storyteller", "cd-draft", "cd-plain", "cd-world-pin"];

    private static SeedInfo SeedOf(string row) => ColonyDifficultyScenarios.SeedOf(row) switch
    {
        "plain" => new SeedInfo("plain", false, false, 16, [0], null, Start, 1000),
        "mf" => new SeedInfo("mf", true, true, 16, [0], [new SeedColony(16, 0)], Start, 1000),
        var name => new SeedInfo(name!, true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542),
    };

    private static SeedFacts? FactsOf(string row) => ColonyDifficultyScenarios.Required.ContainsKey(row)
        ? new SeedFacts(new Dictionary<string, string>
        {
            ["aFaction"] = "16", ["bFaction"] = "18", ["aMap"] = "0", ["bMap"] = "1", ["aTile"] = "100", ["bTile"] = "200",
        })
        : null;

    private static ScenarioPlan Build(string row, SeedInfo? seed = null) =>
        Scenarios.Build(new ScenarioOptions(row, seed ?? SeedOf(row), RunDir, Scenarios.DefaultTicks(row), Facts: FactsOf(row),
            DebugMode: true));

    private static string Line(PlanStep s) => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}".TrimEnd();

    private static List<string> Lines(Plan plan) => plan.Steps.Select(Line).ToList();

    private static string T(int offset) => $"timer >= {Start + ColonyDifficultyScenarios.ActAt + offset}";

    // ---- registration ----

    [Test]
    public void TheRows_AreRegistered_AndKnowTheirSeedAndTicks()
    {
        ColonyDifficultyScenarios.Names.Should().Equal(Rows);
        foreach (var row in Rows)
        {
            Scenarios.AllNames.Should().Contain(row);
            Build(row).Name.Should().Be(row);
            Scenarios.DefaultTicks(row).Should().Be(ColonyDifficultyScenarios.DefaultTicks(row));
            Scenarios.NeedsDebugMode(row).Should().Be(row is "cd-plain" or "cd-world-pin", row);
        }

        ColonyDifficultyScenarios.SeedOf("cd-new-colony").Should().Be("mf");
        ColonyDifficultyScenarios.SeedOf("cd-plain").Should().Be("plain");
        ColonyDifficultyScenarios.SeedOf("cd-change").Should().Be("two-colony-trade");
        ColonyDifficultyScenarios.SeedOf("pair-run").Should().BeNull();
        Scenarios.PlannedMinutes("cd-new-colony", 12000).Should().Be(Scenarios.PlannedMinutes("cd-plain", 12000) + 3);
    }

    [Test]
    public void TheSeeds_ThatCannotCarryARow_AreRefused()
    {
        var plain = new SeedInfo("plain", false, false, 16, [0], null, Start, 1000);
        var sync = new SeedInfo("mf-sync", true, false, 16, [0], [new SeedColony(16, 0)], Start, 1000);
        var otherTwo = new SeedInfo("other", true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 1);
        foreach (var row in new[] { "cd-change", "cd-refusals", "cd-rejoin", "cd-maps", "cd-storyteller", "cd-draft", "cd-world-pin" })
        {
            Scenarios.Refusal(row, plain).Should().Contain("multifaction");
            Scenarios.Refusal(row, otherTwo).Should().Contain("two-colony-trade");
            var act = () => Build(row, otherTwo);
            act.Should().Throw<ArgumentException>(row);
        }

        Scenarios.Refusal("cd-new-colony", plain).Should().Contain("multifaction");
        Scenarios.Refusal("cd-new-colony", sync).Should().Contain("async time");
        Scenarios.Refusal("cd-new-colony", SeedOf("cd-new-colony")).Should().BeNull();
        Scenarios.Refusal("cd-plain", SeedOf("cd-change")).Should().Contain("without multifaction");
        Scenarios.Refusal("cd-plain", plain).Should().BeNull();
        Scenarios.Refusal("pair-run", plain).Should().BeNull();
    }

    [Test]
    public void TheFacts_TheRowsReadAreNamed()
    {
        foreach (var row in new[] { "cd-change", "cd-refusals", "cd-rejoin", "cd-maps", "cd-storyteller", "cd-draft", "cd-world-pin" })
        {
            ColonyDifficultyScenarios.Required[row].Should().Equal("aFaction", "bFaction", "aMap", "bMap");
            ColonyDifficultyScenarios.MissingFact(row, new SeedFacts(new Dictionary<string, string> { ["aFaction"] = "16" }))
                .Should().Be("bFaction");
            ColonyDifficultyScenarios.MissingFact(row, null).Should().Be("aFaction");
        }

        ColonyDifficultyScenarios.MissingFact("cd-plain", null).Should().BeNull();
        ColonyDifficultyScenarios.MissingFact("cd-new-colony", null).Should().BeNull();
        var act = () => Scenarios.Build(new ScenarioOptions("cd-change", SeedOf("cd-change"), RunDir, 8000, DebugMode: true));
        act.Should().Throw<ArgumentException>().WithMessage("*aFaction*");
    }

    // ---- the plans ----

    [Test]
    public void EveryPlan_ParsesBackThroughThePlanParser_WithItsVerbsAndReadKeysKnown()
    {
        foreach (var row in Rows)
        {
            var built = Build(row);
            foreach (var plan in new[] { built.PlanA, built.PlanB })
            {
                var text = PlanText.Format(plan);
                var parsed = PlanParser.Parse(text);
                parsed.Steps.Count.Should().Be(plan.Steps.Count, row);
            }
        }
    }

    [Test]
    public void EveryPlan_HasNoStepThatWaitsForASignal_AndEndsWithTheCheckAndTheMark()
    {
        foreach (var row in Rows)
        {
            var built = Build(row);
            foreach (var plan in new[] { built.PlanA, built.PlanB })
            {
                plan.Steps.Where(s => s.Condition.Kind == ConditionKind.Event).Select(s => s.Condition.Name).Should()
                    .BeEquivalentTo(["end"], $"{row}: no step waits for a watcher's signal, only the end waits for the end mark");
                var lines = Lines(plan);
                lines[^1].Should().Contain("quit");
                lines.Should().Contain(l => l.Contains("expect-no-error"));
            }
        }
    }

    [Test]
    public void EveryRead_StandsAfterTheChangeItJudgesAndBeforeTheEnd()
    {
        foreach (var row in Rows)
        {
            var built = Build(row);
            foreach (var plan in new[] { built.PlanA, built.PlanB })
            {
                var timers = plan.Steps.Where(s => s.Condition.Kind == ConditionKind.TimerAtLeast).Select(s => s.Condition.Number).ToList();
                timers.Should().BeInAscendingOrder($"{row}: the cursor takes the steps in order, so their timers must not fall");
                timers.Max().Should().BeLessThanOrEqualTo(Start + built.EndTick, row);
            }
        }
    }

    [Test]
    public void TheJoinPointRows_MakeTheJoinPointBeforeBsRejoin_AndNothingElseDoes()
    {
        foreach (var row in new[] { "cd-rejoin", "cd-storyteller", "cd-plain", "cd-world-pin" })
        {
            var built = Build(row);
            var joinpoint = built.Actions.OfType<ConsoleAt>().Single(a => a.Command == "joinpoint").Tick;
            var rejoin = built.PlanB.Steps.Single(s => s.Verb == "rejoin").Condition.Number;
            rejoin.Should().BeGreaterThan(joinpoint, row);
            built.PlanA.Steps.Should().NotContain(s => s.Verb == "rejoin");
            Lines(built.PlanB).Count(l => l.Contains("expect-no-error " + DlcChecks.UnknownOnly)).Should().Be(1, row);
        }

        foreach (var row in new[] { "cd-change", "cd-refusals", "cd-maps", "cd-draft", "cd-new-colony" })
            Build(row).Actions.Should().BeEmpty(row);
    }

    [Test]
    public void TheDraftRow_AndTheNewColonyRow_PreBindTheirSignalToAReadNoPawnOrColonyCanAnswerWrongly()
    {
        var draft = Lines(Build("cd-draft").PlanB);
        Order(draft, "pawn-job $pawn:NoSuchJob", "wait-read pawn-job $pawn:Goto >$base slipped");
        var newColony = Lines(Build("cd-new-colony").PlanA);
        newColony.Should().Contain(l => l.EndsWith("expect-read job-count NoSuchJob *>aliased"));
        newColony.Should().Contain(l => l.EndsWith("wait-read difficulty-aliases - >0 aliased"));
        newColony.Should().Contain(l => l.EndsWith("expect-read difficulty-aliases - $aliased"));
        newColony.Should().Contain(l => l.EndsWith("expect-read colonies - 2"));
        newColony.Should().Contain(l => l.EndsWith("cancel-read aliased"));
    }

    private static void Order(List<string> lines, string first, string second)
    {
        var a = lines.FindIndex(l => l.Contains(first));
        var b = lines.FindIndex(l => l.Contains(second));
        a.Should().BeGreaterThan(-1, first);
        b.Should().BeGreaterThan(-1, second);
        a.Should().BeLessThan(b, "the constant is bound before the watcher starts");
    }

    [Test]
    public void TheDraftRow_OpensTheWindowBeforeTheOrder_AndReadsTheFlagAroundIt()
    {
        var a = Lines(Build("cd-draft").PlanA);
        var draft = a.FindIndex(l => l.Contains("difficulty-draft 16"));
        var order = a.FindIndex(l => l.Contains("order-pawn $pawn"));
        draft.Should().BeGreaterThan(-1);
        order.Should().BeGreaterThan(draft);
        a.Count(l => l.EndsWith("expect-read dont-sync - false")).Should().Be(3);
        Lines(Build("cd-draft").PlanB).Should().NotContain(l => l.Contains("order-pawn"));
    }

    [Test]
    public void TheDebugActionOfThePlainRow_HasALabelDevactionAccepts()
    {
        DevActionArgs.Check(["harnessclassicmortars"]).Should().BeNull();
        var verbs = File.ReadAllText(Path.Combine(DriverRulesTest.FindRepositoryRoot(), "Source/HarnessDriver/ColonyDifficultyVerbs.cs"));
        verbs.Should().Contain("\"harnessclassicmortars\"").And.Contain("classicMortars = true")
            .And.Contain("set-classic-mortars needs the server's debug mode");
        // A built-in difficulty is rebuilt from its def at every load (Storyteller.ExposeData), so the action first makes the
        // game's difficulty the custom one, which the game saves. The finding C-1 of the review: without it the row reads the def's
        // value after the reload on a correct product.
        verbs.Should().Contain("teller.difficultyDef = custom").And.Contain("CustomDifficultyDef()");
    }

    [Test]
    public void TheDocs_NameEveryVerbKeyRowAndDial_AndSayWhatEachRowCatches()
    {
        var docs = File.ReadAllText(Path.Combine(DriverRulesTest.FindRepositoryRoot(), "docs/harness.md")).Replace("\r\n", "\n");
        var start = docs.IndexOf("## Colony difficulty rows (v0.1.3)", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        var section = docs.Substring(start);
        foreach (var verb in new[]
                 {
                     "difficulty-set", "forge-difficulty-set", "storyteller-set", "forge-admin-apply", "forge-difficulty-mode",
                     "difficulty-draft", "set-classic-mortars", "set-world-classic-mortars",
                 })
            section.Should().Contain($"| `{verb}` |", verb);
        foreach (var key in Keys)
            section.Should().Contain($"| `{key}` |", key);
        foreach (var dial in DifficultyRig.Dials)
            section.Should().Contain($"`{dial.Name}`", dial.Name);
        foreach (var row in Rows)
            section.Should().Contain($"`{row}`", row);
        // Every row has an id, in the order of the Rows array (R-CD7 is the sync flag row, R-CD8 the plain game, R-CD9 the world pin).
        var ids = new[] { "R-CD1", "R-CD2", "R-CD3", "R-CD4", "R-CD5", "R-CD6", "R-CD7", "R-CD8", "R-CD9" };
        var order = new[] { "cd-change", "cd-refusals", "cd-new-colony", "cd-rejoin", "cd-maps", "cd-storyteller", "cd-draft", "cd-plain", "cd-world-pin" };
        for (var i = 0; i < ids.Length; i++)
            section.Should().Contain($"| {ids[i]} `{order[i]}`", ids[i]);
        // Every row line names a control build and the events, and the section says what is blocked and what stays by hand.
        foreach (var row in Rows)
        {
            var line = section.Split('\n').Single(l => l.StartsWith("| ", StringComparison.Ordinal) && l.Contains($"`{row}`") &&
                                                       l.Split('|').Length >= 8);
            line.Split('|').Length.Should().Be(8, $"{row}: row, seed, plays, wrong product, control, events");
        }

        section.Should().Contain("BLOCKED").And.Contain("Hand checks").And.Contain("Unproven until a rig run");
        section.Should().NotContain("\u2014").And.NotContain("\u2013");
    }

    // The re-review finding C-1: the seed's one colony is a fact of the seed, so it is a refusal at plan build; a read of the
    // count after B's own creation reads two (a read before it races the creation), so no step reads it before the end.
    [Test]
    public void TheNewColonyRow_TakesTheSeedsOneColonyAsABuildRefusal_AndOnlyReadsTheCountAtTheEnd()
    {
        foreach (var plan in new[] { Build("cd-new-colony").PlanA, Build("cd-new-colony").PlanB })
        {
            var reads = Lines(plan).Where(l => l.Contains(" colonies - ")).ToList();
            reads.Should().ContainSingle().Which.Should().EndWith("expect-read colonies - 2");
        }

        ColonyDifficultyScenarios.Refusal("cd-new-colony", SeedOf("cd-change")).Should()
            .Contain("exactly one colony").And.Contain("holds 2");
        ColonyDifficultyScenarios.Refusal("cd-new-colony", SeedOf("cd-new-colony")).Should().BeNull();
        ColonyDifficultyScenarios.Refusal("cd-new-colony", SeedOf("cd-new-colony") with { Colonies = [] }).Should().Contain("holds 0");
    }

    [TestCase("cd-change")]
    [TestCase("cd-refusals")]
    public void TheBaseline_ReadsTheWorldDefaultsClassicMortars_AndNeedsItOff(string row)
    {
        foreach (var plan in new[] { Build(row).PlanA, Build(row).PlanB })
        {
            var lines = Lines(plan);
            lines.Should().Contain(l => l.EndsWith("precondition dial spectator:classicMortars false world-classic-off"));
            lines.Should().Contain(l => l.EndsWith("expect-read dial spectator:classicMortars *>wdMortars"));
        }
    }

    [Test]
    public void TheChangeRow_ComparesThePinnedDialWithTheWorldDefaultsReading_NotWithAConstant()
    {
        foreach (var plan in new[] { Build("cd-change").PlanA, Build("cd-change").PlanB })
        {
            var lines = Lines(plan);
            lines.Should().Contain(l => l.EndsWith("expect-read dial 18:classicMortars $wdMortars"));
            lines.Should().Contain(l => l.EndsWith("expect-read dial 16:classicMortars $wdMortars"));
            lines.Should().NotContain(l => l.Contains("classicMortars false") && l.Contains("expect-read dial 1"));
        }
    }

    // The constants the rows compare with (the finding M-9): the built-in defs' values as the product's tests transcribe them,
    // printed as a reading prints a float.
    [TestCase("PeacefulThreat", "Peaceful", "threatScale")]
    [TestCase("PeacefulMood", "Peaceful", "colonistMoodOffset")]
    [TestCase("PeacefulCrop", "Peaceful", "cropYieldFactor")]
    [TestCase("RoughThreat", "Rough", "threatScale")]
    [TestCase("RoughMood", "Rough", "colonistMoodOffset")]
    [TestCase("RoughCrop", "Rough", "cropYieldFactor")]
    [TestCase("RoughScaria", "Rough", "scariaRotChance")]
    public void TheRowsConstants_AreTheDecompiledValuesOfTheBuiltInDefs(string constant, string def, string field)
    {
        var text = (string)typeof(ColonyDifficultyScenarios)
            .GetField(constant, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetRawConstantValue()!;
        var value = Tests.DifficultyDecompile.BuiltInDefs[def].Single(f => f.Field == field).Value;

        text.Should().Be(DifficultyRig.FormatFloat(value));
    }

    [Test]
    public void TheTextsOfTheScenariosHoldNoDashAndNoPrivateString()
    {
        var root = DriverRulesTest.FindRepositoryRoot();
        foreach (var file in new[]
                 {
                     "Source/Harness/ColonyDifficultyScenarios.cs", "Source/HarnessDriver/ColonyDifficultyVerbs.cs",
                     "Source/HarnessShared/DifficultyRig.cs",
                 })
        {
            var text = File.ReadAllText(Path.Combine(root, file));
            text.Should().NotContain("\u2014", file).And.NotContain("\u2013", file);
        }
    }

    // ---- a model of the product, and the rows run against it ----

    public enum Wrong
    {
        None, NoIssuerCheck, NoCooldown, NoRange, AdminOpen, ModeOpen, SelfOnly, NoPin, KeepsUnsaved, NoBuiltInRebuild,
        NoCompRebuild, NoDialsApplied, CommandLost, TinyMaps, NoColonyCreated,
    }

    private sealed class Colony
    {
        public string Def = "Peaceful", Teller = "Cassandra";
        public Dictionary<string, string> Dials = Defaults("Peaceful");
        public string Comps = CompsOf("Cassandra");
        public int? Last;

        public Colony Copy() => new() { Def = Def, Teller = Teller, Dials = new(Dials), Comps = Comps, Last = Last };
    }

    private sealed class Pc
    {
        public Dictionary<int, Colony> Colonies = new() { [16] = new(), [18] = new(), [3] = new() };
        public string Mode = "free";
        public Dictionary<string, string> Binds = [];
        public int Now;
        public Dictionary<string, int> Refusals = [];

        public Pc Copy() => new()
        {
            Colonies = Colonies.ToDictionary(kv => kv.Key, kv => kv.Value.Copy()), Mode = Mode, Binds = new(Binds), Now = Now,
            Refusals = new(Refusals),
        };

        // A refusal line: counted under any and under its reason, as RefusalLines counts them.
        public void Refuse(string reason)
        {
            Refusals["any"] = Refusals.GetValueOrDefault("any") + 1;
            Refusals[reason] = Refusals.GetValueOrDefault(reason) + 1;
        }
    }

    private static Dictionary<string, string> Defaults(string def)
    {
        var dials = DifficultyRig.Dials.ToDictionary(d => d.Name, d => d.Kind == DifficultyRig.DialKind.Bool ? "true" : "1");
        dials["classicMortars"] = "false";
        dials["fixedWealthMode"] = "false";
        dials["scariaRotChance"] = "0";
        dials["colonistMoodOffset"] = "0";
        dials["minThreatPointsRangeCeiling"] = "45";
        switch (def)
        {
            case "Peaceful": dials["threatScale"] = "0.1"; dials["colonistMoodOffset"] = "10"; dials["cropYieldFactor"] = "1.2"; break;
            case "Rough": dials["threatScale"] = "1"; dials["scariaRotChance"] = "0.6"; dials["cropYieldFactor"] = "1"; break;
            case "Extreme": dials["threatScale"] = "2.2"; dials["colonistMoodOffset"] = "-10"; dials["cropYieldFactor"] = "0.8"; break;
        }

        return dials;
    }

    private static string CompsOf(string teller) => teller == "Randy" ? "RandomMain" : "CycleThreatBig,OnOffCycle";

    private static string Hash(Colony colony) =>
        DifficultyRig.Hash(string.Join(";", DifficultyRig.Dials.Select(d => d.Name + "=" + colony.Dials[d.Name])));

    private sealed class Model
    {
        public readonly Wrong Wrong;
        public readonly Dictionary<char, Pc> Pcs = new() { ['a'] = new Pc(), ['b'] = new Pc() };
        public readonly List<string> Failures = [];
        // B's create-faction ran: the seed's one colony became two, on every PC.
        public bool Created;

        public Model(Wrong wrong) => Wrong = wrong;

        // What a reload makes of a colony: a built-in difficulty is rebuilt from its def, the unsaved dial is its initial value,
        // classic mortars are the world default's, the comps are the storyteller def's.
        private Colony Reload(Colony colony)
        {
            var copy = colony.Copy();
            if (copy.Def != "Custom")
            {
                var rebuilt = Defaults(copy.Def);
                copy.Dials = rebuilt;
            }

            copy.Dials["childShamblersAllowed"] = "true";
            copy.Dials["classicMortars"] = "false";
            copy.Comps = CompsOf(copy.Teller);
            return copy;
        }

        public void JoinPoint()
        {
            foreach (var pc in Pcs.Values)
                foreach (var id in pc.Colonies.Keys.ToList())
                    pc.Colonies[id] = Reload(pc.Colonies[id]);
        }

        public void Rejoin(char role) => Pcs[role] = Pcs[role == 'a' ? 'b' : 'a'].Copy();

        // The command, as every PC executes it. `issuer` is the faction the server stamps.
        public void Command(char role, string verb, IReadOnlyList<string> args)
        {
            var issuer = role == 'a' ? 16 : 18;
            // A product or a channel that loses what B sends: nothing of it arrives anywhere.
            if (Wrong == Wrong.CommandLost && role == 'b') return;
            switch (verb)
            {
                case "difficulty-set" or "forge-difficulty-set" or "storyteller-set" or "forge-admin-apply":
                    var target = int.Parse(args[0], CultureInfo.InvariantCulture);
                    foreach (var (pcRole, pc) in Pcs)
                    {
                        if (Wrong == Wrong.SelfOnly && pcRole != role) continue;
                        Execute(pc, verb, issuer, target, args);
                    }

                    break;
                case "forge-difficulty-mode":
                    if (Wrong == Wrong.ModeOpen)
                        foreach (var pc in Pcs.Values)
                            pc.Mode = args[0];
                    break;
            }
        }

        private void Execute(Pc pc, string verb, int issuer, int target, IReadOnlyList<string> args)
        {
            var colony = pc.Colonies[target];
            var admin = verb == "forge-admin-apply";
            if (admin && Wrong != Wrong.AdminOpen) return;
            if (!admin)
            {
                if (target != issuer && Wrong != Wrong.NoIssuerCheck) { pc.Refuse("forged"); return; }
                if (pc.Mode == "locked") { pc.Refuse("locked"); return; }
                if (colony.Last is { } last && pc.Now - last < 60000 && Wrong != Wrong.NoCooldown) { pc.Refuse("cooldown"); return; }
            }

            var teller = verb == "storyteller-set" ? args[1] : colony.Teller;
            var def = verb == "storyteller-set" ? colony.Def : args[1];
            var dials = def == "Custom" ? new Dictionary<string, string>(colony.Dials) : Defaults(def);
            if (verb != "storyteller-set")
            {
                var assignments = DifficultyRig.ParseAssignments(args, 2, out _)!;
                foreach (var a in assignments)
                {
                    var text = a.Dial.Kind == DifficultyRig.DialKind.Bool ? (a.Flag ? "true" : "false") : DifficultyRig.FormatFloat(a.Number);
                    if (def == "Custom" || Wrong == Wrong.NoBuiltInRebuild)
                    {
                        if (def == "Custom" && Wrong != Wrong.NoRange && !InRange(a)) { pc.Refuse("range"); return; }
                        dials[a.Dial.Name] = text;
                    }
                }
            }
            else
            {
                dials = new Dictionary<string, string>(colony.Dials);
            }

            if (Wrong != Wrong.NoPin) dials["classicMortars"] = "false";
            if (Wrong != Wrong.KeepsUnsaved) dials["childShamblersAllowed"] = "true";
            if (Wrong == Wrong.NoDialsApplied) return;
            colony.Teller = teller;
            colony.Def = def;
            colony.Dials = dials;
            if (Wrong != Wrong.NoCompRebuild) colony.Comps = CompsOf(teller);
            if (!admin) colony.Last = pc.Now;
        }

        private static bool InRange(DifficultyRig.Assignment a)
        {
            if (a.Dial.Kind == DifficultyRig.DialKind.Bool) return true;
            return Multiplayer.Common.Multifaction.DifficultyRanges.Check(a.Dial.Name, a.Number) == null;
        }

        public string Read(char role, string key, string subject)
        {
            var pc = Pcs[role];
            Colony? Of(string text) => text switch
            {
                "spectator" => pc.Colonies[3],
                "newest" => pc.Colonies[18],
                _ => pc.Colonies.GetValueOrDefault(int.Parse(text, CultureInfo.InvariantCulture)),
            };
            switch (key)
            {
                case "difficulty-def": return Of(subject)!.Def;
                case "storyteller-def": return Of(subject)!.Teller;
                case "dial": return Of(subject.Split(':')[0])!.Dials[subject.Split(':')[1]];
                case "dial-hash": return Hash(Of(subject)!);
                case "dial-line": return string.Join(";", DifficultyRig.Dials.Select(d => d.Name + "=" + Of(subject)!.Dials[d.Name]));
                case "comps": return Of(subject)!.Comps;
                case "last-change": return Of(subject)!.Last?.ToString(CultureInfo.InvariantCulture) ?? "none";
                case "cooldown-left":
                    return Of(subject)!.Last is { } last
                        ? Math.Max(0, last + 60000 - pc.Now).ToString(CultureInfo.InvariantCulture)
                        : "0";
                case "difficulty-mode": return pc.Mode;
                case "same-difficulty": return "false";
                case "difficulty-aliases": return "0";
                case "refusals": return pc.Refusals.GetValueOrDefault(subject).ToString(CultureInfo.InvariantCulture);
                case "colonies": return Created ? "2" : "1";
                case "job-count": return "0";
                case "threat-points" or "threat-probe":
                {
                    // The game's formula: the unclamped value (colonist points x the owner's threat scale) clamped between the
                    // map's floor (a seeded 35 to the ceiling of 45 that Peaceful's def sets: the worst case here, 35 on A's map and 45 on B's) and 10,000.
                    // TinyMaps: one colonist's worth, so that even Extreme sits under the ceiling.
                    var owner = subject == "0" ? "16" : "18";
                    var raw = Wrong == Wrong.TinyMaps ? 5.0 : 45.0;
                    // The probe is the same map with the owner's other dials and the range maximum as the scale: a seed fact.
                    var scale = key == "threat-probe" ? 5.0 : double.Parse(Of(owner)!.Dials["threatScale"], CultureInfo.InvariantCulture);
                    var floor = subject == "0" ? 35.0 : 45.0;
                    return ((int)Math.Round(Math.Clamp(raw * scale, floor, 10000.0))).ToString(CultureInfo.InvariantCulture);
                }
                case "threat-ratio":
                {
                    var parts = subject.Split(':');
                    double Points(string map) => Math.Max(35, 100 * double.Parse(
                        Of(map == "0" ? "16" : "18")!.Dials["threatScale"], CultureInfo.InvariantCulture));
                    return ((int)Math.Round(Points(parts[0]) / Points(parts[1]) * 100)).ToString(CultureInfo.InvariantCulture);
                }
                default: return "*skip*";
            }
        }
    }

    // Both plans as one list of (timer, role, step), in the order of their timers; the actions of the rig join in at theirs.
    private static List<(int Timer, char Role, PlanStep Step)> Merge(ScenarioPlan plan)
    {
        var events = new List<(int, char, PlanStep)>();
        foreach (var (role, p) in new[] { ('a', plan.PlanA), ('b', plan.PlanB) })
        {
            var timer = 0;
            foreach (var step in p.Steps)
            {
                if (step.Condition.Kind == ConditionKind.TimerAtLeast) timer = step.Condition.Number - Start;
                events.Add((timer, role, step));
            }
        }

        foreach (var action in plan.Actions.OfType<ConsoleAt>())
            events.Add((action.Tick - Start, 'j', new PlanStep(new PlanCondition(ConditionKind.Playing), "joinpoint", [])));
        return events.Select((e, i) => (e, i)).OrderBy(x => x.e.Item1).ThenBy(x => x.i).Select(x => x.e).ToList();
    }

    private static readonly HashSet<string> Commands =
        ["difficulty-set", "forge-difficulty-set", "storyteller-set", "forge-admin-apply", "forge-difficulty-mode"];

    /// <summary>Runs the plans' commands and reads on the model. Returns the failed reads.</summary>
    private static List<string> Run(string row, Wrong wrong)
    {
        var plan = Build(row);
        var model = new Model(wrong) { Created = row != "cd-new-colony" };
        foreach (var (timer, role, step) in Merge(plan))
        {
            foreach (var pc in model.Pcs.Values) pc.Now = Math.Max(pc.Now, timer);
            if (role == 'j')
            {
                model.JoinPoint();
                continue;
            }

            var args = step.Args.Select(a => PlanText.Substitute(a, model.Pcs[role].Binds)).ToList();
            if (Commands.Contains(step.Verb))
            {
                model.Command(role, step.Verb, args);
                continue;
            }

            if (step.Verb == "rejoin")
            {
                model.Rejoin(role);
                continue;
            }

            if (step.Verb == "bind-colony")
            {
                model.Pcs[role].Binds[args[0] + "Faction"] = role == 'a' ? "16" : "18";
                continue;
            }

            if (step.Verb == "create-faction")
            {
                if (wrong != Wrong.NoColonyCreated) model.Created = true;
                continue;
            }

            if (step.Verb is not ("expect-read" or "precondition")) continue;
            var read = model.Read(role, args[0], args[1]);
            if (read == "*skip*") continue;
            if (!DlcChecks.ReadHolds(args[2], read))
                model.Failures.Add((step.Verb == "precondition" ? "precondition " : "") +
                                   $"{role} {timer}: {DlcChecks.ReadText(args[0], args[1], args[2], read)}");
            if (DlcChecks.ReadBindName(args[2]) is { } keep)
                model.Pcs[role].Binds[keep] = read;
        }

        return model.Failures;
    }

    [TestCase("cd-change")]
    [TestCase("cd-refusals")]
    [TestCase("cd-rejoin")]
    [TestCase("cd-maps")]
    [TestCase("cd-storyteller")]
    [TestCase("cd-new-colony")]
    public void TheRow_PassesOnTheProductAsItShouldBehave(string row) => Run(row, Wrong.None).Should().BeEmpty();

    // The wrong products the rows name (docs/harness.md), each run through the plan on the model: the row must fail.
    [TestCase("cd-change", Wrong.SelfOnly)]
    [TestCase("cd-change", Wrong.NoPin)]
    [TestCase("cd-change", Wrong.KeepsUnsaved)]
    [TestCase("cd-refusals", Wrong.NoIssuerCheck)]
    [TestCase("cd-refusals", Wrong.NoCooldown)]
    [TestCase("cd-refusals", Wrong.NoRange)]
    [TestCase("cd-refusals", Wrong.AdminOpen)]
    [TestCase("cd-refusals", Wrong.ModeOpen)]
    [TestCase("cd-refusals", Wrong.SelfOnly)]
    [TestCase("cd-refusals", Wrong.CommandLost)]
    [TestCase("cd-rejoin", Wrong.NoBuiltInRebuild)]
    [TestCase("cd-rejoin", Wrong.KeepsUnsaved)]
    [TestCase("cd-rejoin", Wrong.NoPin)]
    [TestCase("cd-rejoin", Wrong.SelfOnly)]
    [TestCase("cd-storyteller", Wrong.NoCompRebuild)]
    [TestCase("cd-storyteller", Wrong.SelfOnly)]
    [TestCase("cd-maps", Wrong.NoDialsApplied)]
    [TestCase("cd-maps", Wrong.SelfOnly)]
    [TestCase("cd-new-colony", Wrong.NoColonyCreated)]
    public void TheRow_FailsOnTheWrongProductItNames(string row, Wrong wrong) =>
        Run(row, wrong).Should().NotBeEmpty($"{row} must fail on {wrong}");

    // The finding I-1: the bounds hold on every correct product by the game's formula, whatever the floor of each map; a map
    // too small for Extreme to rise above the floor ceiling is a precondition that did not come about, not a failure.
    [Test]
    public void TheMapsRow_ComparesByTheFormula_NotByAbsoluteBounds()
    {
        foreach (var plan in new[] { Build("cd-maps").PlanA, Build("cd-maps").PlanB })
        {
            var lines = Lines(plan);
            lines.Should().NotContain(l => l.Contains("threat-ratio") && (l.Contains(">200") || l.Contains("<50")));
            lines.Should().Contain(l => l.EndsWith("expect-read dial 16:minThreatPointsRangeCeiling *>ceilA"));
            lines.Should().Contain(l => l.EndsWith("expect-read dial 18:minThreatPointsRangeCeiling *>ceilB"));
            // The preconditions are seed facts, read with the probe (a scale of 5 whatever the colony's own): they do not depend on
            // what the product did, so a wrong product leaves them held and the claims fail (red), not inconclusive.
            lines.Should().Contain(l => l.EndsWith("precondition threat-probe 0 >$ceilA probe-a-above-ceil-a"));
            lines.Should().Contain(l => l.EndsWith("precondition threat-probe 0 >$ceilB probe-a-above-ceil-b"));
            lines.Should().Contain(l => l.EndsWith("precondition threat-probe 1 <2250 probe-b-small"));
            lines.Should().Contain(l => l.EndsWith("precondition dial 18:minThreatPointsRangeCeiling 45 ceiling-b-is-peaceful-45"));
            lines.Should().Contain(l => l.EndsWith("expect-read threat-points 0 *>pA"));
            lines.Should().Contain(l => l.EndsWith("expect-read threat-points 0 >$ceilA"));
            lines.Should().Contain(l => l.EndsWith("expect-read threat-points 0 >$ceilB"));
            lines.Should().Contain(l => l.EndsWith("expect-read threat-points 1 <=$ceilB"));
            lines.Should().Contain(l => l.EndsWith("expect-read threat-points 1 <$pA"));
            lines.Should().NotContain(l => l.Contains("precondition threat-points"));
        }
    }

    [Test]
    public void TheMapsRow_PutsAThreatScaleOfFiveOnA_TheRangeMaximum()
    {
        Lines(Build("cd-maps").PlanA).Should().Contain(l => l.EndsWith("difficulty-set 16 Custom threatScale=5"));
        Multiplayer.Common.Multifaction.DifficultyRanges.Check("threatScale", 5f).Should().BeNull();
    }

    [Test]
    public void TheMapsRow_EndsInconclusiveNotFailed_WhenExtremeDoesNotRiseAboveTheFloor()
    {
        var failures = Run("cd-maps", Wrong.TinyMaps);

        failures.Should().Contain(f => f.StartsWith("precondition "));
    }

    // The controls of the claim: a dial that does not land is a failed claim and never an unmet precondition.
    [TestCase(Wrong.NoDialsApplied)]
    [TestCase(Wrong.SelfOnly)]
    public void TheMapsRow_FailsRedAndNotInconclusive_WhenTheDialDoesNotLand(Wrong wrong)
    {
        var failures = Run("cd-maps", wrong);

        failures.Should().NotBeEmpty();
        failures.Should().NotContain(f => f.StartsWith("precondition "), "the preconditions are seed facts");
    }

    [Test]
    public void TheMapsRow_PassesWhateverFloorEachMapDrew()
    {
        Run("cd-maps", Wrong.None).Should().BeEmpty();
    }

    // The finding I-3: the refusals must be told from a command that never arrived. B's sends all lost: every state read stays
    // as it was, so only the refusal counts and the honest change at the end of the row can fail.
    [Test]
    public void TheRefusalsRow_SeesACommandThatNeverArrived_ByTheCountsAndByTheHonestChangeThatEndsIt()
    {
        var failures = Run("cd-refusals", Wrong.CommandLost);

        failures.Should().Contain(f => f.Contains("refusals forged"));
        failures.Should().Contain(f => f.Contains("refusals range"));
        failures.Should().Contain(f => f.Contains("difficulty-def 18: expected Custom"));
    }

    [Test]
    public void TheRefusalsRow_EndsWithAnHonestChangeOfBsOwnColony_AfterEveryRefusal()
    {
        var b = Lines(Build("cd-refusals").PlanB);
        var honest = b.FindIndex(l => l.Contains("difficulty-set 18 Custom threatScale=2"));
        honest.Should().BeGreaterThan(-1);
        b.FindLastIndex(l => l.Contains("difficulty-set 18 Custom colonistMoodOffset=-50")).Should().BeLessThan(honest);
        b.FindLastIndex(l => l.Contains("forge-difficulty-set 16 Extreme")).Should().BeLessThan(honest);
        // It is read back on both roles, and the refusals before it spent no cooldown of B's.
        foreach (var plan in new[] { Build("cd-refusals").PlanA, Build("cd-refusals").PlanB })
        {
            var lines = Lines(plan);
            lines.Should().Contain(l => l.EndsWith("expect-read difficulty-def 18 Custom"));
            lines.Should().Contain(l => l.EndsWith("expect-read dial 18:threatScale 2"));
            lines.Should().Contain(l => l.EndsWith("expect-read last-change 18 !none"));
        }
    }

    [Test]
    public void TheRefusalsRow_ReadsAWhyForEveryRefusalThatArrives()
    {
        var a = Lines(Build("cd-refusals").PlanA);
        a.Should().Contain(l => l.EndsWith("expect-read refusals forged 1"));
        a.Should().Contain(l => l.EndsWith("expect-read refusals cooldown 1"));
        a.Should().Contain(l => l.EndsWith("expect-read refusals range 1"));
        a.Should().Contain(l => l.EndsWith("expect-read refusals range 2"));
        a.Should().Contain(l => l.EndsWith("expect-read cooldown-left 16 >0"));
        // Dropped by the server before any client: nothing arrives, so no line: `any` stays at the forged one.
        a.Where(l => l.EndsWith("expect-read refusals any 1")).Should().NotBeEmpty();
    }

    // A wrong product is judged on both roles: the failures of the PC that did not send are in the list for a product that
    // acts on the sender's PC alone.
    [Test]
    public void ASelfOnlyProduct_IsSeenByTheRoleThatDidNotSend()
    {
        var failures = Run("cd-change", Wrong.SelfOnly);
        failures.Should().Contain(f => f.StartsWith("b ")).And.Contain(f => f.StartsWith("a "));
    }

    // ---- the rows that read what a reload gives (cd-plain) ----

    // The plain game and the world pin, on a model of what the game does at a load: a built-in difficulty is rebuilt from its
    // def (classic mortars off), a custom one is saved whole. One colony per PC (the host's, id 16) and the spectator (id 3).
    private sealed class LoadPc
    {
        public Dictionary<int, (string Def, bool Classic)> Colonies = new()
        {
            [16] = ("Rough", false), [18] = ("Peaceful", false), [3] = ("Peaceful", false),
        };

        public int Refusals;
        public int? Last;
        public Dictionary<string, string> Binds = [];

        public LoadPc Copy() => new() { Colonies = new(Colonies), Refusals = Refusals, Last = Last, Binds = new(Binds) };
    }

    public enum LoadWrong
    {
        None, NoCustomSwitch, StaleSpectatorCopy, NoMultifactionRefusal, NoLoadPin,
    }

    private static List<string> RunLoad(string row, LoadWrong wrong, out List<string> unmet)
    {
        var plan = Build(row);
        var pcs = new Dictionary<char, LoadPc> { ['a'] = new LoadPc(), ['b'] = new LoadPc() };
        var failures = new List<string>();
        unmet = [];
        var multifaction = row != "cd-plain";
        // The plain seed runs on Rough; the two-colony seed on Peaceful for both colonies and the world default.
        if (multifaction)
            foreach (var pc in pcs.Values) pc.Colonies[16] = ("Peaceful", false);
        foreach (var (timer, role, step) in Merge(plan))
        {
            if (role == 'j')
            {
                foreach (var pc in pcs.Values) ReloadPc(pc, wrong, multifaction);
                continue;
            }

            var self = pcs[role];
            var args = step.Args.Select(a => PlanText.Substitute(a, self.Binds)).ToList();
            switch (step.Verb)
            {
                case "bind-colony":
                    foreach (var suffix in new[] { "Faction", "Settlement", "Map", "Tile" }) self.Binds[args[0] + suffix] = "16";
                    break;
                case "set-classic-mortars":
                    foreach (var pc in pcs.Values)
                        pc.Colonies[16] = (wrong == LoadWrong.NoCustomSwitch ? pc.Colonies[16].Def : "Custom", true);
                    break;
                case "set-world-classic-mortars":
                    foreach (var pc in pcs.Values)
                    {
                        pc.Colonies[3] = ("Custom", true);
                        foreach (var id in new[] { 16, 18 }) pc.Colonies[id] = (pc.Colonies[id].Def, true);
                    }

                    break;
                case "difficulty-set":
                    foreach (var pc in pcs.Values)
                    {
                        if (multifaction || wrong == LoadWrong.NoMultifactionRefusal)
                        {
                            pc.Colonies[16] = (args[1], pc.Colonies[16].Classic);
                            pc.Last = timer;
                        }
                        else
                            pc.Refusals++;
                    }

                    break;
                case "rejoin":
                    pcs[role] = pcs[role == 'a' ? 'b' : 'a'].Copy();
                    pcs[role].Refusals = 0;
                    pcs[role].Binds = self.Binds;
                    break;
                case "expect-read" or "precondition":
                {
                    var read = ReadLoad(self, args[0], args[1]);
                    if (read == "*skip*") break;
                    var holds = DlcChecks.ReadHolds(args[2], read);
                    var text = DlcChecks.ReadText(args[0], args[1], args[2], read);
                    if (!holds && step.Verb == "expect-read") failures.Add($"{role} {timer}: {text}");
                    if (!holds && step.Verb == "precondition") unmet.Add($"{role} {timer}: {text}");
                    if (DlcChecks.ReadBindName(args[2]) is { } keep) self.Binds[keep] = read;
                    break;
                }
            }
        }

        return failures;
    }

    // A load: a built-in difficulty is rebuilt from its def (classic mortars off); then the load step copies the world default's
    // classic mortars into every colony (PinAfterLoad), which a game without colonies must not do.
    private static void ReloadPc(LoadPc pc, LoadWrong wrong, bool multifaction)
    {
        foreach (var id in pc.Colonies.Keys.ToList())
            if (pc.Colonies[id].Def != "Custom")
                pc.Colonies[id] = (pc.Colonies[id].Def, false);
        var spectator = pc.Colonies[3].Classic;
        if (multifaction && wrong != LoadWrong.NoLoadPin)
            foreach (var id in new[] { 16, 18 }) pc.Colonies[id] = (pc.Colonies[id].Def, spectator);
        if (!multifaction && wrong == LoadWrong.StaleSpectatorCopy)
            pc.Colonies[16] = (pc.Colonies[16].Def, spectator);
    }

    private static string ReadLoad(LoadPc pc, string key, string subject)
    {
        (string Def, bool Classic) Of(string text) => text == "spectator" ? pc.Colonies[3] : pc.Colonies[int.Parse(text, CultureInfo.InvariantCulture)];
        switch (key)
        {
            case "difficulty-def": return Of(subject).Def;
            case "storyteller-def": return "Cassandra";
            case "dial" when subject.EndsWith(":classicMortars", StringComparison.Ordinal):
                return Of(subject.Split(':')[0]).Classic ? "true" : "false";
            case "dial-hash": return Of(subject).Def + (Of(subject).Classic ? "T" : "F");
            case "last-change": return pc.Last?.ToString(CultureInfo.InvariantCulture) ?? "none";
            case "cooldown-left": return pc.Last == null ? "0" : "1";
            case "difficulty-mode": return "free";
            case "refusals": return subject is "any" or "multifaction" ? pc.Refusals.ToString(CultureInfo.InvariantCulture) : "0";
            default: return "*skip*";
        }
    }

    // ---- the world pin (cd-world-pin): the load step on a colony of a built-in difficulty ----

    [Test]
    public void TheWorldPinRow_PassesOnTheProduct_AndHoldsItsPreconditions()
    {
        RunLoad("cd-world-pin", LoadWrong.None, out var unmet).Should().BeEmpty();
        unmet.Should().BeEmpty();
    }

    // The control: the load step does not pin the colonies (PinAfterLoad's PinEveryColony call dropped): the built-in colonies read
    // the def's false after the reload while the world default keeps its true. Before the reload the live pin has run, so only the
    // reads after the join point can see it.
    [Test]
    public void TheWorldPinRow_FailsWhenTheLoadStepDoesNotPinTheColonies_AfterTheReloadOnly()
    {
        var failures = RunLoad("cd-world-pin", LoadWrong.NoLoadPin, out _);

        failures.Should().NotBeEmpty();
        failures.Should().OnlyContain(f => f.Contains("classicMortars"));
        var reload = ColonyDifficultyScenarios.ActAt + 1700;
        failures.Select(f => int.Parse(f.Split(' ')[1].TrimEnd(':'), CultureInfo.InvariantCulture)).Should().OnlyContain(t => t > reload);
        failures.Should().Contain(f => f.StartsWith("a ")).And.Contain(f => f.StartsWith("b "));
    }

    [Test]
    public void TheWorldPinRow_ReadsBuiltInColoniesBeforeAndAfter_AndTheWorldDefaultCustom()
    {
        foreach (var plan in new[] { Build("cd-world-pin").PlanA, Build("cd-world-pin").PlanB })
        {
            var lines = Lines(plan);
            lines.Should().Contain(l => l.EndsWith("precondition difficulty-def 16 Peaceful pin-def-a"));
            lines.Should().Contain(l => l.EndsWith("precondition difficulty-def 18 Peaceful pin-def-b"));
            lines.Should().Contain(l => l.EndsWith("precondition dial spectator:classicMortars false pin-classic-off-spectator"));
            // the spectator's difficulty only needs to be anything but the custom one the row sets, not Peaceful (re-review M-b)
            lines.Should().Contain(l => l.EndsWith("precondition difficulty-def spectator !Custom pin-def-spectator"));
            lines.Count(l => l.EndsWith("expect-read dial 16:classicMortars true")).Should().Be(2, "once live, once after the reload");
            lines.Count(l => l.EndsWith("expect-read dial 18:classicMortars true")).Should().Be(2);
            lines.Count(l => l.EndsWith("expect-read difficulty-def 16 Peaceful")).Should().Be(2, "the colony stays on its built-in def");
            lines.Count(l => l.EndsWith("expect-read dial spectator:classicMortars true")).Should().Be(2);
            lines.Count(l => l.EndsWith("expect-read difficulty-def spectator Custom")).Should().Be(2);
        }

        Lines(Build("cd-world-pin").PlanA).Should().Contain(l => l.EndsWith("set-world-classic-mortars"));
        Lines(Build("cd-world-pin").PlanB).Should().NotContain(l => l.EndsWith("set-world-classic-mortars"));
    }

    [Test]
    public void TheWorldPinRow_ReadsTheSeedBeforeItActs_SoAPinThatCopiesAnOldTrueCouldNotHide()
    {
        var plan = Lines(Build("cd-world-pin").PlanA);

        plan.Should().Contain(l => l.EndsWith("precondition dial 16:classicMortars false pin-classic-off-a"));
        plan.Should().Contain(l => l.EndsWith("precondition dial 18:classicMortars false pin-classic-off-b"));
    }

    [Test]
    public void TheDebugActionOfTheWorldPinRow_HasALabelDevactionAccepts_AndPinsWithTheProductsOwnFunction()
    {
        DevActionArgs.Check(["harnessworlddefault"]).Should().BeNull();
        var verbs = File.ReadAllText(Path.Combine(DriverRulesTest.FindRepositoryRoot(), "Source/HarnessDriver/ColonyDifficultyVerbs.cs"));
        verbs.Should().Contain("\"harnessworlddefault\"").And.Contain("ColonyDifficulty.PinEveryColony")
            .And.Contain("set-world-classic-mortars needs the server's debug mode");
    }

    [Test]
    public void ThePlainRow_PassesOnAGameThatSavesItsCustomDifficulty()
    {
        RunLoad("cd-plain", LoadWrong.None, out var unmet).Should().BeEmpty();
        unmet.Should().BeEmpty();
    }

    // The control build: the load step copies the spectator's stale value into the host (both guards of the product dropped).
    [Test]
    public void ThePlainRow_FailsWhenTheLoadStepCopiesTheSpectatorsValueBack()
    {
        RunLoad("cd-plain", LoadWrong.StaleSpectatorCopy, out _).Should().Contain(f => f.Contains("classicMortars"));
    }

    // The finding C-1: a row on the seed's built-in difficulty reads the def's value after the reload whether or not the load
    // step copies anything, so it cannot tell a correct product from the control. The row must not pass on that state: the
    // switch to the custom difficulty is read back before the join point.
    [Test]
    public void ThePlainRow_DoesNotPassWhenTheGameStaysOnItsBuiltInDifficulty()
    {
        var failures = RunLoad("cd-plain", LoadWrong.NoCustomSwitch, out _);

        failures.Should().Contain(f => f.Contains("difficulty-def") && f.Contains("expected Custom"));
    }

    [Test]
    public void ThePlainRow_FailsWhenTheNewCommandDoesNotRefuseInAGameWithoutColonies()
    {
        var failures = RunLoad("cd-plain", LoadWrong.NoMultifactionRefusal, out _);

        failures.Should().Contain(f => f.Contains("refusals multifaction"))
            .And.Contain(f => f.Contains("difficulty-def"));
    }

    [Test]
    public void ThePlainRow_StartsOnABuiltInDifficulty_OrItEndsInconclusive()
    {
        var plan = Lines(Build("cd-plain").PlanA);

        plan.Should().Contain(l => l.EndsWith("precondition difficulty-def $aFaction Rough plain-seed-difficulty"));
        plan.Should().Contain(l => l.EndsWith("precondition dial $aFaction:classicMortars false plain-classic-off"));
        plan.Should().Contain(l => l.EndsWith("precondition difficulty-mode - free plain-mode-free"));
        // The claims themselves are expect-reads, never preconditions.
        plan.Where(l => l.Contains("expect-read") && l.Contains("refusals")).Should().NotBeEmpty();
        plan.Should().NotContain(l => l.Contains("difficulty-aliases"));
    }

    [Test]
    public void ThePlainRow_ReadsTheRefusalOfTheCommandOnBothRolesBeforeTheReload()
    {
        var built = Build("cd-plain");
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            var lines = Lines(plan);
            var refusal = lines.FindIndex(l => l.EndsWith("expect-read refusals multifaction 1"));
            refusal.Should().BeGreaterThan(-1);
            var reload = lines.FindIndex(l => l.Contains("rejoin")) is var r and > -1 ? r : lines.Count;
            refusal.Should().BeLessThan(reload, "a restarted client counts refusals from 0 again");
        }
    }

    // ---- the watcher rows on the cursor ----

    private sealed class Walked
    {
        public List<(int Timer, PlanStep Step, bool Ok)> Steps { get; } = [];
        public Dictionary<string, string> Binds { get; } = [];
        public int Cursor;
        public bool Finished;
    }

    // The cursor rule frame by frame. A `wait-read` fires 40 timers after it starts when `fires` and the timer is not past a
    // cancel; every other read answers `answers(key)`.
    private static Walked Walk(Plan plan, bool fires, Func<string, string, string> answers)
    {
        var w = new Walked();
        var raised = new HashSet<string> { "end" };
        var watchers = new List<(string Signal, int Start)>();
        var last = plan.Steps.Where(s => s.Condition.Kind == ConditionKind.TimerAtLeast).Max(s => s.Condition.Number) + 200;
        for (var timer = Start - 100; timer <= last && w.Cursor < plan.Steps.Count; timer++)
        {
            foreach (var watcher in watchers.Where(x => fires && timer >= x.Start + 40).ToList())
            {
                w.Binds[watcher.Signal] = timer.ToString(CultureInfo.InvariantCulture);
                raised.Add(watcher.Signal);
                watchers.Remove(watcher);
            }

            var step = plan.Steps[w.Cursor];
            if (!PlanCursor.Holds(step.Condition, true, timer, Start, raised.Contains)) continue;
            var ok = true;
            if (step.Verb == "bind-thing")
                w.Binds[step.Args[0]] = "77";
            else if (step.Verb == "bind-colony")
                foreach (var suffix in new[] { "Faction", "Settlement", "Map", "Tile" })
                    w.Binds[step.Args[0] + suffix] = "16";
            if (step.Verb == "wait-read")
                watchers.Add((step.Args[3], timer));
            else if (step.Verb == "cancel-read")
                watchers.RemoveAll(x => x.Signal == step.Args[0]);
            else if (step.Verb == "expect-read")
            {
                var expected = PlanText.Substitute(step.Args[2], w.Binds);
                var read = answers(step.Args[0], PlanText.Substitute(step.Args[1], w.Binds));
                if (read != "*skip*")
                    ok = DlcChecks.ReadHolds(expected, read);
                if (DlcChecks.ReadBindName(expected) is { } keep)
                    w.Binds[keep] = read == "*skip*" ? "x" : read;
            }

            w.Steps.Add((timer, step, ok));
            w.Cursor++;
        }

        w.Finished = w.Cursor >= plan.Steps.Count;
        return w;
    }

    // The alias watcher of cd-new-colony: right when no pair ever shares an object (the watcher never fires, the count reads 0),
    // wrong when a pair shares while the watcher looks (it fires, and the count at the end may read 0 again: A's own change
    // ended the sharing).
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void TheNewColonyRow_TheWatchersSignalDecidesTheRow_EvenWhenTheEndCountIsZeroAgain(bool aliased, bool passes)
    {
        var built = Build("cd-new-colony");
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            var w = Walk(plan, fires: aliased, (key, _) => key switch
            {
                "job-count" or "difficulty-aliases" => "0",
                "colonies" => "2",
                "dial" or "difficulty-def" => "*skip*",
                "same-difficulty" => "false",
                _ => "*skip*",
            });
            w.Finished.Should().BeTrue("the cursor gets to the end of the plan");
            w.Steps.All(s => s.Ok).Should().Be(passes, $"aliased {aliased}");
        }
    }

    // A creation that did not land is a clear failure (colonies reads 1), not a pass.
    [Test]
    public void TheNewColonyRow_FailsWhenTheColonyWasNeverMade()
    {
        var w = Walk(Build("cd-new-colony").PlanA, false, (key, _) => key == "colonies" ? "1" : key == "job-count" ? "0" : "*skip*");
        w.Steps.Should().Contain(s => !s.Ok && s.Step.Args[0] == "colonies");
    }

    // The draft row: the order that reaches the other PC raises the watcher, one that stayed on the sender (the flag left set)
    // does not, and B's end read then fails.
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void TheDraftRow_BsWatcherDecidesWhetherTheOrderReachedIt(bool reaches, bool passes)
    {
        var plan = Build("cd-draft").PlanB;
        var w = Walk(plan, fires: reaches, (key, _) => key switch
        {
            "pawn-job" => "0",
            "dont-sync" => "false",
            "name-state" => "x",
            _ => "*skip*",
        });
        w.Finished.Should().BeTrue();
        w.Steps.All(s => s.Ok).Should().Be(passes);
    }

    [Test]
    public void TheDraftRow_FailsWhenTheFlagIsLeftSet()
    {
        var w = Walk(Build("cd-draft").PlanA, true, (key, _) => key == "dont-sync" ? "true" : key == "pawn-job" ? "0" : "x");
        w.Steps.Where(s => s.Step.Args.Count > 0 && s.Step.Args[0] == "dont-sync").Should().OnlyContain(s => !s.Ok);
    }

    // Rig B: b plays about 18,000 timers after the seed's start and ran every timed step at once. The guard must flag that,
    // and must not flag a start about 2,000 timers after the seed's start (rig A).
    [Test]
    public void EveryRowsPlan_TheLateStartGuardFlagsALateStartAndNotAnInTimeOne()
    {
        foreach (var row in Rows)
        {
            var built = Build(row);
            foreach (var plan in new[] { built.PlanA, built.PlanB })
            {
                var first = plan.Steps.FirstOrDefault(s => s.Condition.Kind == ConditionKind.TimerAtLeast);
                if (first == null)
                    continue;
                LateStartGuard.Check(plan.Steps, first.Condition.Number - 1).Should().BeNull($"{row} {plan.Role}: in time");
                LateStartGuard.Check(plan.Steps, first.Condition.Number + 14000).Should().NotBeNull($"{row} {plan.Role}: rig B late");
            }
        }
    }
}

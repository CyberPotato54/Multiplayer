using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// Row `dlc-archon-block` (IDEO-2: the accept of an Archonexus quest that founds a colony is refused in the command while unsafe actions are
/// off) and the verb `forge-quest-accept-soft`: the plan, a model run against a product that refuses the accept and against products that let
/// it through, and the wiring. The model checks the plan's logic, not the game.
/// </summary>
[TestFixture]
public class DlcRowsArchonTest
{
    [Test]
    public void TheVerb_TakesOneRoot_AndIsWiredInTheFivePlaces()
    {
        PlanVerbs.ArgCounts["forge-quest-accept-soft"].Should().Be((1, 1));
        var one = PlanParser.Parse("role = a\nevents = X:\\e.log\nwhen playing do forge-quest-accept-soft EndGame_ArchonexusVictory_FirstCycle\n");
        one.Steps.Single().Args.Should().Equal("EndGame_ArchonexusVictory_FirstCycle");
        var none = () => PlanParser.Parse("role = a\nevents = X:\\e.log\nwhen playing do forge-quest-accept-soft\n");
        none.Should().Throw<PlanException>();
        File.ReadAllText(Root("Source/HarnessDriver/Verbs.cs")).Should().Contain("[\"forge-quest-accept-soft\"] = runner => new ForgeQuestAcceptSoftVerb(runner)");
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/QuestHandOffVerbs.cs"));
        verbs.Should().Contain("class ForgeQuestAcceptSoftVerb").And.Contain("Mp.HasOpenQuest(").And.Contain("\"quest-open\"")
            .And.Contain("DlcChecks.LegScope");
        File.ReadAllText(Root("docs/harness.md")).Should().Contain("| `forge-quest-accept-soft` |");
    }

    [Test]
    public void ThePlan_GeneratesTheQuest_ForgesTheAcceptSoftly_AndReadsWhatARefusedAcceptLeaves()
    {
        var plan = Build("dlc-archon-block");
        DlcRowsScenarios.NeedsDebugMode("dlc-archon-block").Should().BeTrue();
        string T(int t) => $"timer >= {Start + t}";
        var a = Lines(plan.PlanA);
        var b = Lines(plan.PlanB);
        a.Should().Contain($"{T(DlcRowsScenarios.ArchonGenerateAt - 100)} precondition unsafe-actions - off unsafe-actions-off");
        a.Where(l => l.Contains("unsafe-actions-off")).Should().NotContain(l => l.EndsWith(" leg"), "the server's setting is a fact of the rig, read before any action");
        a.Should().Contain($"{T(DlcRowsScenarios.ArchonGenerateAt)} quest-generate EndGame_ArchonexusVictory_FirstCycle 1000");
        a.Should().Contain($"{T(DlcRowsScenarios.ArchonForgeAt)} forge-quest-accept-soft EndGame_ArchonexusVictory_FirstCycle");
        b.Should().NotContain(l => l.Contains("forge-") || l.Contains("quest-generate"));
        foreach (var lines in new[] { a, b })
        {
            lines.Should().Contain($"{T(DlcRowsScenarios.ArchonMadeRead)} precondition quests EndGame_ArchonexusVictory_FirstCycle 1 quest-made leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.ArchonMadeRead)} expect-read quests EndGame_ArchonexusVictory_FirstCycle *>made");
            lines.Should().Contain($"{T(DlcRowsScenarios.ArchonMadeRead)} expect-read patch archon-pair ok");
            foreach (var at in new[] { DlcRowsScenarios.ArchonRead, DlcRowsScenarios.ArchonReadAgain })
            {
                lines.Should().Contain($"{T(at)} expect-read cancels ARCHON-MOVE $made");
                lines.Should().Contain($"{T(at)} expect-read quest-state EndGame_ArchonexusVictory_FirstCycle !Ongoing");
                lines.Should().Contain($"{T(at)} expect-read window Dialog_ChooseThingsForNewColony 0");
            }

            lines.Where(l => l.Contains(" precondition ") && !l.Contains("unsafe-actions-off")).Should().OnlyContain(l => l.EndsWith(" leg"));
        }

        (DlcRowsScenarios.ArchonRead - DlcRowsScenarios.ArchonForgeAt).Should().BeGreaterThanOrEqualTo(600);
        DlcRowsScenarios.ArchonReadAgain.Should().BeLessThan(DlcRowsScenarios.ArchonTicks - 1000);
    }

    private enum Wrong { None, NoCancel, PairOff, NoQuest, CancelOnBOnly }

    private sealed class Model(Wrong wrong, string role)
    {
        private bool Forged(int timer) => timer >= Start + DlcRowsScenarios.ArchonForgeAt + 100;
        private bool Refused => wrong is Wrong.None or Wrong.NoQuest || wrong == Wrong.CancelOnBOnly && role == "b";

        public string Read(int timer, string key, string subject)
        {
            var made = wrong == Wrong.NoQuest ? 0 : 1;
            switch (key)
            {
                case "unsafe-actions": return "off";
                case "patch": return wrong == Wrong.PairOff ? "off:whole" : "ok";
                case "quests": return timer >= Start + DlcRowsScenarios.ArchonGenerateAt + 100 ? made.ToString() : "0";
                case "cancels": return Forged(timer) && made == 1 && Refused ? "1" : "0";
                case "quest-state":
                    if (made == 0) return "none";
                    return Forged(timer) && !Refused ? "Ongoing" : "NotYetAccepted";
                case "window": return Forged(timer) && made == 1 && !Refused ? "1" : "0";
                default: return "x";
            }
        }
    }

    private static RowWalker.Walked Walk(Plan plan, string role, Wrong wrong)
    {
        // The forged accept is a command: every PC runs it at the same time, whichever role sent it.
        return RowWalker.Walk(plan, Start, new Model(wrong, role).Read);
    }

    private static string Why(RowWalker.Walked w) => string.Join("; ", w.Failed.Select(f => f.Text));

    [Test]
    public void TheRow_PassesWhenTheAcceptIsRefused_FailsWhenItGoesThrough_AndIsInconclusiveWhenTheQuestWasNeverMade()
    {
        var plan = Build("dlc-archon-block");
        foreach (var (p, role) in new[] { (plan.PlanA, "a"), (plan.PlanB, "b") })
        {
            var good = Walk(p, role, Wrong.None);
            good.Finished.Should().BeTrue();
            good.Passed.Should().BeTrue(Why(good));

            // The accept went through (the cancel is missing): the quest is Ongoing, the dialog opened, no cancel line.
            var through = Walk(p, role, Wrong.NoCancel);
            through.Failed.Select(f => f.Text).Should().Contain(t => t.Contains("cancels ARCHON-MOVE: expected 1, read 0"))
                .And.Contain(t => t.Contains("expected !Ongoing, read Ongoing")).And.Contain(t => t.Contains("window Dialog_ChooseThingsForNewColony: expected 0, read 1"));
            through.Failed.Count(f => f.Step.Verb == "expect-read").Should().Be(6, "three reads at two timers");

            // The pair is off: the accept goes through and the patch check names it.
            Walk(p, role, Wrong.PairOff).Failed.Select(f => f.Text).Should().Contain(t => t.StartsWith("patch archon-pair:"));

            // The quest was never made: the leg is unmet and no check fails (the reads are written so that nothing was refused and nothing was let through).
            var none = Walk(p, role, Wrong.NoQuest);
            none.Failed.Select(f => f.Step.Verb).Distinct().Should().Equal("precondition");
            none.Failed.Select(f => f.Text).Should().ContainSingle(t => t.StartsWith("quest-made:"));
        }

        // A PC that does not log the cancel (A here): its own reads fail, the other role's pass.
        Walk(plan.PlanA, "a", Wrong.CancelOnBOnly).Failed.Should().Contain(f => f.Text.Contains("cancels ARCHON-MOVE: expected 1, read 0"));
        Walk(plan.PlanB, "b", Wrong.CancelOnBOnly).Passed.Should().BeTrue("B refuses");
    }

    [Test]
    public void TheDocs_NameTheVerbAndTheRow()
    {
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        var section = docs.Substring(docs.IndexOf("## DLC small fixes rows (v0.1.3)", StringComparison.Ordinal));
        var line = section.Split('\n').Single(l => l.StartsWith("| ", StringComparison.Ordinal) && l.Contains("`dlc-archon-block`") && l.Split('|').Length >= 8);
        line.Split('|').Length.Should().Be(8);
        line.Should().Contain("ARCHON-MOVE").And.Contain("Dialog_ChooseThingsForNewColony");
    }
}

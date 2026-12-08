using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// Row `dlc-orbit-block` (ODY-12: a launch to a generated location in orbit is refused in the command while unsafe actions are off) and its
/// verb and keys: the pure rules, the plan, a model run against a product that refuses the launch and against products that let it go,
/// and the wiring. The model checks the plan's logic, not the game.
/// </summary>
[TestFixture]
public class DlcRowsOrbitTest
{
    [Test]
    public void TheStateText_SaysGoneOrThePodItsFuelAndTheFlights()
    {
        OrbitRows.StateText(false, 50f, 0).Should().Be("gone");
        OrbitRows.StateText(true, 50f, 0).Should().Be("spawned:50.0:0");
        OrbitRows.StateText(true, 12.25f, 2).Should().Be("spawned:12.2:2");
        OrbitRows.StateText(true, null, 0).Should().Be("spawned:none:0");
        // A launch that went out consumes fuel and removes the pod; the two texts differ in every one of the three.
        OrbitRows.StateText(true, 50f, 0).Should().NotBe(OrbitRows.StateText(true, 40f, 0));
        OrbitRows.StateText(true, 50f, 0).Should().NotBe(OrbitRows.StateText(true, 50f, 1));
    }

    [Test]
    public void TheReasonToken_IsOneWord_AndThePossibleNumberFollowsOk()
    {
        OrbitRows.CannotLaunch("Not loaded.").Should().Be("cannot-launch:not-loaded");
        OrbitRows.CannotLaunch("Fuel: none (0 of 5)").Should().Be("cannot-launch:fuel-none-0-of-5");
        OrbitRows.CannotLaunch("").Should().Be("cannot-launch:unknown");
        OrbitRows.CannotLaunch("...").Should().Be("cannot-launch:unknown");
        OrbitRows.CannotLaunch(new string('x', 100)).Length.Should().BeLessThanOrEqualTo(60);
        OrbitRows.CannotLaunch("a b").Should().NotContain(" ");
        OrbitRows.PossibleText("ok").Should().Be("1");
        OrbitRows.PossibleText("out-of-range").Should().Be("0");
        OrbitRows.PossibleText("cannot-launch:x").Should().Be("0");
    }

    [TestCase("launch-state $pod2 *>before", null)]
    [TestCase("orbit-launch 902 ok", null)]
    [TestCase("orbit-possible $pod2 1", null)]
    [TestCase("launch-state x gone", "expect-read: launch-state needs a thing id, got 'x'")]
    [TestCase("cancels ORBIT-TRAVEL $possible", null)]
    public void TheKeys_TakeAThing(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", args.Split(' ')).Should().Be(reason);

    [Test]
    public void TheVerb_TakesOnePod_AndIsWiredInTheFivePlaces()
    {
        PlanVerbs.ArgCounts["forge-launch-orbit"].Should().Be((1, 1));
        PlanParser.Parse("role = a\nevents = X:\\e.log\nwhen playing do forge-launch-orbit 902\n").Steps.Single().Args.Should().Equal("902");
        var two = () => PlanParser.Parse("role = a\nevents = X:\\e.log\nwhen playing do forge-launch-orbit 1 2\n");
        two.Should().Throw<PlanException>();
        File.ReadAllText(Root("Source/HarnessDriver/Verbs.cs")).Should().Contain("[\"forge-launch-orbit\"] = runner => new ForgeLaunchOrbitVerb(runner)");
        var verbs = File.ReadAllText(Root("Source/HarnessDriver/PodVerbs.cs"));
        verbs.Should().Contain("class ForgeLaunchOrbitVerb").And.Contain("Mp.ForgeLaunchToOrbit(").And.Contain("forge-launch-orbit-skip");
        var reads = File.ReadAllText(Root("Source/HarnessDriver/OrbitReads.cs"));
        reads.Should().Contain("TransportersArrivalAction_VisitSpace").And.Contain("OrbitTravelRule.IsColonyHome(").And.Contain("isSpace")
            .And.Contain("launchable.TryLaunch(").And.Contain("OrbitRows.StateText(");
        // The reads send nothing and draw nothing; only the forged launch sends.
        var readsOnly = reads.Substring(0, reads.IndexOf("public static string ForgeLaunchToOrbit", StringComparison.Ordinal));
        readsOnly.Should().NotContain("TryLaunch(").And.NotContain("Rand.");
        File.ReadAllText(Root("docs/harness.md")).Should().Contain("| `forge-launch-orbit` |");
    }

    [Test]
    public void ThePlan_KeepsTheStateBeforeTheForgedLaunch_AndComparesItAfterwards_OnBothRoles()
    {
        var plan = Build("dlc-orbit-block");
        DlcRowsScenarios.SeedOf("dlc-orbit-block").Should().Be("two-colony-trade");
        DlcRowsScenarios.Required["dlc-orbit-block"].Should().Equal("aFaction", "bFaction", "aMap", "bMap", "pod2");
        string T(int t) => $"timer >= {Start + t}";
        var a = Lines(plan.PlanA);
        var b = Lines(plan.PlanB);
        a.Should().Contain($"{T(DlcRowsScenarios.OrbitForgeAt)} forge-launch-orbit 902");
        b.Should().NotContain(l => l.Contains("forge-launch-orbit"));
        foreach (var lines in new[] { a, b })
        {
            lines.Should().Contain($"{T(DlcRowsScenarios.OrbitReadyAt)} expect-read launch-state 902 *>before");
            lines.Should().Contain($"{T(DlcRowsScenarios.OrbitReadyAt)} expect-read orbit-possible 902 *>possible");
            lines.Should().Contain($"{T(DlcRowsScenarios.OrbitReadyAt)} precondition launch-state 902 !gone pod-ready leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.OrbitReadyAt)} precondition orbit-launch 902 ok launch-possible leg");
            lines.Should().Contain($"{T(DlcRowsScenarios.OrbitReadyAt)} expect-read patch orbit-pair ok");
            lines.Should().Contain($"{T(DlcRowsScenarios.OrbitReadyAt)} expect-read patch layer-key ok");
            foreach (var at in new[] { DlcRowsScenarios.OrbitRead, DlcRowsScenarios.OrbitReadAgain })
            {
                lines.Should().Contain($"{T(at)} expect-read launch-state 902 $before");
                lines.Should().Contain($"{T(at)} expect-read cancels ORBIT-TRAVEL $possible");
            }

            lines.Where(l => l.Contains(" precondition ")).Should().OnlyContain(l => l.EndsWith(" leg"));
        }

        DlcRowsScenarios.OrbitForgeAt.Should().BeGreaterThan(DlcRowsScenarios.OrbitReadyAt);
        DlcRowsScenarios.OrbitRead.Should().BeGreaterThan(DlcRowsScenarios.OrbitForgeAt + 300);
        DlcRowsScenarios.OrbitReadAgain.Should().BeLessThan(DlcRowsScenarios.OrbitTicks - 1000);
    }

    private enum Wrong { None, NoCancel, PairOff, OutOfRange, NoLocation, FuelOnly }

    private sealed class Model(Wrong wrong)
    {
        private static bool Sent(int timer) => timer >= Start + DlcRowsScenarios.OrbitForgeAt + 100;
        private string Launch => wrong switch { Wrong.OutOfRange => "out-of-range", Wrong.NoLocation => "no-location", _ => "ok" };

        public string Read(int timer, string key, string subject)
        {
            switch (key)
            {
                case "patch": return wrong == Wrong.PairOff ? "off:whole" : "ok";
                case "orbit-launch": return Launch;
                case "orbit-possible": return OrbitRows.PossibleText(Launch);
                case "launch-state":
                    if (!Sent(timer) || Launch != "ok") return "spawned:50.0:0";
                    if (wrong == Wrong.NoCancel || wrong == Wrong.PairOff) return "gone";
                    if (wrong == Wrong.FuelOnly) return "spawned:42.0:0";
                    return "spawned:50.0:0";
                case "cancels":
                    return Sent(timer) && Launch == "ok" && wrong == Wrong.None ? "1" : "0";
                default: return "x";
            }
        }
    }

    private static RowWalker.Walked Walk(Plan plan, Wrong wrong) => RowWalker.Walk(plan, Start, new Model(wrong).Read);

    private static string Why(RowWalker.Walked w) => string.Join("; ", w.Failed.Select(f => f.Text));

    [Test]
    public void TheRow_PassesWhenTheLaunchIsRefused_FailsWhenItGoes_AndIsInconclusiveWhenNoLaunchCouldBeMade()
    {
        var plan = Build("dlc-orbit-block");
        foreach (var p in new[] { plan.PlanA, plan.PlanB })
        {
            var good = Walk(p, Wrong.None);
            good.Finished.Should().BeTrue();
            good.Passed.Should().BeTrue(Why(good));

            // No cancel: the pod is gone and no cancel line was logged.
            var through = Walk(p, Wrong.NoCancel);
            through.Failed.Select(f => f.Text).Should().Contain(t => t.Contains("launch-state 9001: expected spawned:50.0:0, read gone") || t.Contains("read gone"))
                .And.Contain(t => t.Contains("cancels ORBIT-TRAVEL: expected 1, read 0"));
            through.Failed.Where(f => f.Step.Verb == "precondition").Should().BeEmpty();

            // Fuel used but the pod kept (a half refusal): the state text differs and the check fails.
            Walk(p, Wrong.FuelOnly).Failed.Select(f => f.Text).Should().Contain(t => t.Contains("read spawned:42.0:0"));

            Walk(p, Wrong.PairOff).Failed.Select(f => f.Text).Should().Contain(t => t.StartsWith("patch orbit-pair:"));

            // A launch that could not be made (out of range, no location): the leg is unmet, nothing fails: nothing was sent, nothing was refused.
            foreach (var wrong in new[] { Wrong.OutOfRange, Wrong.NoLocation })
            {
                var none = Walk(p, wrong);
                none.Failed.Select(f => f.Step.Verb).Distinct().Should().Equal("precondition");
                none.Failed.Select(f => f.Text).Should().ContainSingle(t => t.StartsWith("launch-possible:"));
            }
        }
    }

    [Test]
    public void TheDocs_NameTheKeysTheVerbAndTheRow()
    {
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        var section = docs.Substring(docs.IndexOf("## DLC small fixes rows (v0.1.3)", StringComparison.Ordinal));
        foreach (var key in new[] { "orbit-launch", "orbit-possible", "launch-state" })
            section.Should().Contain($"| `{key}` |", key);
        var line = section.Split('\n').Single(l => l.StartsWith("| ", StringComparison.Ordinal) && l.Contains("`dlc-orbit-block`") && l.Split('|').Length >= 8);
        line.Split('|').Length.Should().Be(8);
        line.Should().Contain("ORBIT-TRAVEL").And.Contain("hand check");
    }
}

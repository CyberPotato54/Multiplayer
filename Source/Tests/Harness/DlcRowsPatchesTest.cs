using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using HarmonyLib;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// Row `dlc-patches` and the read key `patch`: the judgement of the evidence (PatchRows), the plan, a model run of the plan against
/// a product whose patches are applied and against a product with each patch off in turn, and the driver's and the docs' wiring.
/// </summary>
[TestFixture]
public class DlcRowsPatchesTest
{
    private static KeyValuePair<string, bool> E(string name, bool holds) => new(name, holds);

    [Test]
    public void TheText_IsOkOnlyWhenEveryPieceOfEvidenceHolds()
    {
        PatchRows.Text([E("registered", true), E("replaced", true)]).Should().Be("ok");
        PatchRows.Text([E("registered", true), E("replaced", false), E("flag", false)]).Should().Be("off:replaced+flag");
        PatchRows.Text([E("whole", false)]).Should().Be("off:whole");
        PatchRows.Text([]).Should().Be("off:no-evidence", "a patch the driver forgot to look at cannot read ok");
    }

    [Test]
    public void TheTranspilerEvidence_NeedsTheRegistrationTheReplacementAndNoOriginalReadLeft()
    {
        PatchRows.Text(PatchRows.TranspilerEvidence(true, 1, 0, 1)).Should().Be("ok");
        PatchRows.Text(PatchRows.TranspilerEvidence(true, 1, 0, 1, flag: true)).Should().Be("ok");
        // The product's own flag false (the transpiler found another count and changed nothing).
        PatchRows.Text(PatchRows.TranspilerEvidence(true, 1, 0, 1, flag: false)).Should().Be("off:flag");
        // The transpiler found the wrong count and left the body as it was (the case of a game update): nothing replaced, the read stays.
        PatchRows.Text(PatchRows.TranspilerEvidence(true, 2, 2, 0)).Should().Be("off:replaced+original-gone");
        // A patch that was never registered leaves the original body.
        PatchRows.Text(PatchRows.TranspilerEvidence(false, 1, 1, 0)).Should().Be("off:registered+replaced+original-gone");
        // A body with no read at all: there was nothing to replace, which is not an applied patch.
        PatchRows.Text(PatchRows.TranspilerEvidence(true, 0, 0, 0)).Should().Be("off:replaced");
        // Replaced fewer reads than the body held: one is left.
        PatchRows.Text(PatchRows.TranspilerEvidence(true, 2, 1, 1)).Should().Be("off:replaced+original-gone");
    }

    [Test]
    public void TheKey_TakesAPatchName_AndNoOther()
    {
        foreach (var name in PatchRows.Names)
            DlcChecks.CheckRead("expect-read", ["patch", name, "ok"]).Should().BeNull(name);
        DlcChecks.CheckRead("expect-read", ["patch", "nope", "ok"]).Should().Be(
            "expect-read: patch needs one of " + string.Join(", ", PatchRows.Names) + ", got 'nope'");
        DlcChecks.CheckRead("expect-read", ["patch", "-", "ok"]).Should().StartWith("expect-read: patch needs one of");
        DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>("patch", DlcChecks.ReadSubject.PatchName));
        PatchRows.Names.Should().Equal("ideo-recache", "ideo-tracker", "layer-key", "ritual-clock", "scanner-clock", "archon-pair", "orbit-pair");
    }

    [Test]
    public void TheRow_ReadsEveryPatchOnBothRolesAsACheck()
    {
        var built = Build("dlc-patches");
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            var lines = Lines(plan);
            foreach (var name in PatchRows.Names)
                lines.Should().Contain(l => l.EndsWith($"expect-read patch {name} ok"), name);
            lines.Should().NotContain(l => l.Contains("precondition"), "the patches are checks: an off patch must fail the row, not make it inconclusive");
        }
    }

    private static RowWalker.Walked Walk(Plan plan, string? off)
    {
        string Reader(int timer, string key, string subject) => key == "patch" ? (subject == off ? "off:original-gone" : "ok") : "x";
        return RowWalker.Walk(plan, Start, Reader);
    }

    [Test]
    public void TheRow_PassesWhenEveryPatchIsApplied_AndFailsForEachPatchThatIsOff()
    {
        var built = Build("dlc-patches");
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            var good = Walk(plan, null);
            good.Finished.Should().BeTrue();
            good.Passed.Should().BeTrue(string.Join("; ", good.Failed.Select(f => f.Text)));
            good.Steps.Count(s => s.Step.Verb == "expect-read").Should().Be(PatchRows.Names.Count);
        }

        foreach (var name in PatchRows.Names)
            foreach (var plan in new[] { built.PlanA, built.PlanB })
            {
                var bad = Walk(plan, name);
                bad.Finished.Should().BeTrue();
                bad.Failed.Select(f => f.Text).Should().ContainSingle(t => t.Contains($"patch {name}:"), name);
            }
    }

    [Test]
    public void TheDriver_ReadsEveryPatchThroughTheEvidenceRule()
    {
        var reads = File.ReadAllText(Root("Source/HarnessDriver/PatchReads.cs"));
        foreach (var constant in new[] { "IdeoRecache", "IdeoTracker", "LayerKey", "RitualClock", "ScannerClock", "ArchonPair", "OrbitPair" })
            reads.Should().Contain($"case PatchRows.{constant}:", constant);
        reads.Should().Contain("PatchRows.Text(").And.Contain("PatchRows.TranspilerEvidence(")
            .And.Contain("PatchProcessor.GetCurrentInstructions(").And.Contain("PatchProcessor.ReadMethodBody(")
            .And.Contain("IdeoDialogBlind.RecacheApplied").And.Contain("IdeoDialogBlind.TrackerApplied")
            .And.Contain("LocationGeneratorLayerKeyPatch.Applied").And.Contain("ArchonexusPair.Whole").And.Contain("OrbitPair.Whole");
        reads.Should().NotContain("Rand.").And.NotContain(".Send(").And.NotContain("SendCommand");
        File.ReadAllText(Root("Source/HarnessDriver/DevActionVerbs.cs")).Should().Contain("case \"patch\":");
    }

    // The shape of ClockStamps: WorldClock(TickManager) and WorldClock(), the second calls the first.
    private static class TwoOverloads
    {
        public static int WorldClock(object tickManager) => 1;
        public static int WorldClock() => WorldClock(null!);
    }

    [Test]
    public void ALookupWithoutParameterTypes_OfAnOverloadedMethod_PicksTheParameterlessOne()
    {
        // Rig round 6: `patch ritual-clock` read off:replaced on a build whose transpiler is applied. PatchReads looked WorldClock up by
        // name only; Harmony's AccessTools.Method falls back to the overload with no parameters on an ambiguous name, but the transpiler
        // (ClockStamps.ReplaceTicksGame) emits the (TickManager) one, so no replacing call was counted.
        AccessTools.Method(typeof(TwoOverloads), "WorldClock").GetParameters().Should().BeEmpty();
        AccessTools.Method(typeof(TwoOverloads), "WorldClock", [typeof(object)]).GetParameters().Should().HaveCount(1);
    }

    [Test]
    public void TheDriver_LooksUpTheClockReplacementWithItsParameterType_AndEveryOtherMethodByNameOnlyIfItHasOneOverload()
    {
        var reads = File.ReadAllText(Root("Source/HarnessDriver/PatchReads.cs"));
        reads.Should().Contain("AccessTools.Method(typeof(ClockStamps), nameof(ClockStamps.WorldClock), new[] { typeof(TickManager) })");
        // The by-name lookups left (two arguments only) are of methods that have one overload in the game or the mod (decompile 1.6.4871
        // and Source/Client, checked in rig round 6); a new one must be added here after the same check.
        var singles = Regex.Matches(reads, @"AccessTools\.Method\(typeof\((\w+)\),\s*nameof\((\w+)\.(\w+)\)\)")
            .Select(m => m.Groups[1].Value + "." + m.Groups[3].Value).Distinct().ToList();
        singles.Should().BeEquivalentTo("CompLaunchable.TryLaunch", "CompOrbitalScanner.ReceiveSignal", "FactionIdeosTracker.RecalculateIdeosBasedOnPlayerPawns",
            "IdeoDialogBlind.DialogOpen", "Ideo.RecacheColonistBelieverCount", "LocationGeneratorLayerKeyPatch.LayerKey", "Quest.Accept",
            "WorldComponent_LocationGenerator.WorldComponentTick", "object.GetHashCode", "TransportersArrivalAction_VisitSpace.GetFloatMenuOptions");
    }

    [Test]
    public void TheDocs_NameTheKeyTheRowTheControlAndTheEvents()
    {
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        var start = docs.IndexOf("## DLC small fixes rows (v0.1.3)", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        var section = docs.Substring(start);
        section.Should().Contain("| `patch` |").And.Contain("`dlc-patches`");
        foreach (var name in PatchRows.Names)
            section.Should().Contain($"`{name}`", name);
    }
}

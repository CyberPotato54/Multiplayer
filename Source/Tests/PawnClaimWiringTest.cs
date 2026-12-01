using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// F3: "my pawns", read as syntax. The synced claim methods, the saved node, and the interface gate cannot be run by a
/// test, so the wiring is pinned here, with the decision that the gate is interface only.
/// </summary>
[TestFixture]
public class PawnClaimWiringTest
{
    private const string ClaimsFile = "Factions/PawnClaims.cs";
    private const string WorldCompFile = "Comp/World/MultiplayerWorldComp.cs";

    private static string Squash(string text) => Regex.Replace(text, @"\s+", "");

    private static string Code(string relativePath)
    {
        var text = File.ReadAllText(ClientSource.File(relativePath));
        text = Regex.Replace(text, @"/\*.*?\*/", "", RegexOptions.Singleline);
        return Regex.Replace(text, @"//[^\n]*", "");
    }

    // ---- Task 12: the component, the saved node and the synced methods ----

    [Test]
    public void SyncMethodsRegistersTheThreeMethodsAndCancelsANullArgument()
    {
        var init = Squash(ClientSource.Method("Syncing/Game/SyncMethods.cs", "SyncMethods", "Init").ToString());

        foreach (var method in new[] { "Claim", "Release", "TakeOver" })
            Assert.That(init, Does.Contain($"SyncMethod.Register(typeof(PawnClaims),nameof(PawnClaims.{method})).CancelIfAnyArgNull();"),
                method);
    }

    [Test]
    public void EachMethodChecksTheIssuerBeforeAnythingElse()
    {
        foreach (var method in new[] { "Claim", "Release", "TakeOver" })
        {
            var declaration = ClientSource.Method(ClaimsFile, "PawnClaims", method);
            var first = Squash(declaration.Body!.Statements.First().ToString());

            Assert.That(first, Does.Contain("SessionIssuer.Allows(pawn.Faction,\"Pawnclaim\")"), method);
            if (method != "Release")
                Assert.That(Squash(declaration.ToString()), Does.Contain("PawnClaimRule."), method);
        }
    }

    [Test]
    public void EveryMethodPrunesThenAppliesTheRuleThenWrites()
    {
        var prepare = Squash(ClientSource.Method(ClaimsFile, "PawnClaims", "Prepare").ToString());

        Assert.That(prepare, Does.Contain("pawn.Faction.IsPlayer"));
        Assert.That(prepare, Does.Contain("Prune("));

        var prune = Squash(ClientSource.Method(ClaimsFile, "PawnClaims", "Prune").ToString());
        Assert.That(prune, Does.Contain("PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive"));
        Assert.That(prune, Does.Contain("Find.WorldPawns.AllPawnsAliveOrDead"));
        Assert.That(prune, Does.Contain("PawnClaimRule.ShouldDrop("));
        Assert.That(prune, Does.Contain("table.FactionOf("));

        var claim = Squash(ClientSource.Method(ClaimsFile, "PawnClaims", "Claim").ToString());
        Assert.That(claim, Does.Contain("PawnClaimRule.CleanName(name)"));
        Assert.That(claim, Does.Contain("PawnClaimRule.CanClaim(table.CountFor(pawn.Faction.loadID)"));
        Assert.That(claim, Does.Contain("table.Set(pawn.thingIDNumber,clean,pawn.Faction.loadID)"));
        Assert.That(Squash(ClientSource.Method(ClaimsFile, "PawnClaims", "TakeOver").ToString()),
            Does.Contain("PawnClaimRule.CanClaim(table.CountFor(pawn.Faction.loadID)"));
        Assert.That(claim, Does.Contain("table.Set("));
    }

    [Test]
    public void TheNameComesOnlyFromThePayload()
    {
        var code = Code(ClaimsFile);

        foreach (var token in new[]
                 {
                     "Rand.", "Multiplayer.username", "Find.CurrentMap", "Multiplayer.MapContext", "Faction.OfPlayer",
                     "Multiplayer.RealPlayerFaction", "DateTime", "Time.time",
                 })
            Assert.That(code, Does.Not.Contain(token), token);
    }

    [Test]
    public void TheWorldCompSavesTheClaimsAfterTheHandOffs()
    {
        var fields = ClientSource.Root(WorldCompFile).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "pawnClaims")).ToList();
        Assert.That(fields, Has.Count.EqualTo(1));
        Assert.That(fields[0].Declaration.Type.ToString(), Is.EqualTo("PawnClaimComp"));
        Assert.That(fields[0].Declaration.Variables.Single().Initializer, Is.Not.Null, "a new world has the comp");

        var calls = ClientSource.Calls(ClientSource.Method(WorldCompFile, "MultiplayerWorldComp", "ExposeData"))
            .Select(Squash).ToList();
        Assert.That(calls.Count(c => c == "pawnClaims.Expose"), Is.EqualTo(1));
        Assert.That(calls.IndexOf("pawnClaims.Expose"), Is.GreaterThan(calls.IndexOf("questHandOffs.Expose")));

        // Two value lists under "pawnClaimIds" and "pawnClaims", written in Saving and read in LoadingVars only.
        var expose = ClientSource.Method(ClaimsFile, "PawnClaimComp", "Expose");
        var guard = (IfStatementSyntax)expose.Body!.Statements.First();
        Assert.That(Squash(guard.Condition.ToString()),
            Is.EqualTo("Scribe.mode!=LoadSaveMode.Saving&&Scribe.mode!=LoadSaveMode.LoadingVars"));
        var looks = expose.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => Squash(i.Expression.ToString()) == "Scribe_Collections.Look").ToList();
        Assert.That(looks.Select(l => Squash(l.ArgumentList.Arguments[1].ToString())),
            Is.EqualTo(new[] { "\"pawnClaimIds\"", "\"pawnClaims\"", "\"pawnClaimFactions\"" }));
        Assert.That(Squash(expose.ToString()), Does.Contain("PawnClaimTable.FromSaved(ids,names,factions)"));
        Assert.That(Squash(expose.ToString()), Does.Contain("Table.ToSaved()"));
    }

    [Test]
    public void NothingPrunesAtLoad_AndACommandPrunesOnlyItsOwnColonysEntries()
    {
        // A joiner or a reload prunes nothing: its table is the saved one, as the live clients hold it at the same tick.
        var code = Code(ClaimsFile);
        Assert.That(code, Does.Not.Contain("FinalizeInit"));
        Assert.That(code, Does.Not.Contain("DropOrphans"));

        var prune = Squash(ClientSource.Method(ClaimsFile, "PawnClaims", "Prune").ToString());
        Assert.That(prune, Does.Contain("table.DropWhereFaction(factionId"));
        Assert.That(Squash(ClientSource.Method(ClaimsFile, "PawnClaims", "Prepare").ToString()),
            Does.Contain("Prune(table,pawn.Faction.loadID)"));
    }

    [Test]
    public void TakeOverRefusesADeadOrDestroyedPawnToo() =>
        Assert.That(Squash(ClientSource.Method(ClaimsFile, "PawnClaims", "TakeOver").ToString()),
            Does.Contain("pawn.Dead||pawn.Destroyed"));

    [Test]
    public void TheBypassFlagIsAHarnessHookAndSaysSo() =>
        Assert.That(File.ReadAllText(ClientSource.File("Factions/PawnClaimSendGuard.cs")), Does.Contain("harness hook"));

    [Test]
    public void ClaimRefusesADeadOrDestroyedPawn()
    {
        var claim = Squash(ClientSource.Method(ClaimsFile, "PawnClaims", "Claim").ToString());

        Assert.That(claim, Does.Contain("pawn.Dead||pawn.Destroyed"));
    }

    // ---- Task 13: the gate and the gizmos (interface) ----

    private const string GateFile = "Factions/PawnClaimGate.cs";
    private const string GuardFile = "Factions/PawnClaimSendGuard.cs";
    private const string GizmoFile = "Factions/PawnClaimGizmos.cs";

    [Test]
    public void TheGateFileIsInterfaceOnly() => InterfaceOnly.AssertClean(GateFile);

    [Test]
    public void TheGateGatesTheFloatMenuAndTheDraftButtonWithTheClaimedReason()
    {
        var all = Squash(File.ReadAllText(ClientSource.File(GateFile)));

        Assert.That(all, Does.Contain("[HarmonyPatch(typeof(FloatMenuMakerMap),nameof(FloatMenuMakerMap.ShouldGenerateFloatMenuForPawn))]"));
        Assert.That(all, Does.Contain("[HarmonyPatch(typeof(Pawn_DraftController),nameof(Pawn_DraftController.GetGizmos))]"));
        Assert.That(all, Does.Contain(".Disable(reason)"));
        Assert.That(all, Does.Contain("PawnClaimRule.GatesOrders("));
        Assert.That(all, Does.Contain("PawnClaimTexts.Reason("));

        // The local colony's pawns only, in a multifaction game.
        var reason = Squash(ClientSource.Method(GateFile, "PawnClaimGate", "Reason").ToString());
        Assert.That(reason, Does.Contain("multifaction:true"));
        Assert.That(reason, Does.Contain("pawn.Faction!=Multiplayer.RealPlayerFaction"));
        Assert.That(reason, Does.Contain("Multiplayer.username"));
    }

    [Test]
    public void TheThreeSendGuardsCheckShouldSyncFirstAndStopTheSend()
    {
        var all = Squash(File.ReadAllText(ClientSource.File(GuardFile)));

        foreach (var target in new[]
                 {
                     "[HarmonyPatch(typeof(Pawn_JobTracker),nameof(Pawn_JobTracker.TryTakeOrderedJob))]",
                     "[HarmonyPatch(typeof(Pawn_JobTracker),nameof(Pawn_JobTracker.TryTakeOrderedJobPrioritizedWork))]",
                     "[HarmonyPatch(typeof(Pawn_DraftController),nameof(Pawn_DraftController.Drafted),MethodType.Setter)]",
                 })
            Assert.That(all, Does.Contain(target), target);
        Assert.That(Regex.Matches(all, @"\[HarmonyPriority\(Priority\.First\)\]").Count, Is.EqualTo(3));

        var allow = Squash(ClientSource.Method(GuardFile, "PawnClaimSendGuard", "Allow").ToString());
        Assert.That(allow.IndexOf("Multiplayer.ShouldSync", StringComparison.Ordinal),
            Is.LessThan(allow.IndexOf("PawnClaimGate.Reason(", StringComparison.Ordinal)));
        Assert.That(allow, Does.Contain("Messages.Message("));
        Assert.That(allow, Does.Contain("returnfalse;"));
        foreach (var prefix in ClientSource.Methods(GuardFile, "ClaimedOrderGuard")
                     .Concat(ClientSource.Methods(GuardFile, "ClaimedOrderPrioritizedGuard"))
                     .Concat(ClientSource.Methods(GuardFile, "ClaimedDraftGuard")))
            Assert.That(Squash(prefix.ToString()), Does.Contain("PawnClaimSendGuard.Allow("), prefix.Identifier.Text);
    }

    [Test]
    public void TheGizmosCallTheThreeSyncedMethodsAndUseOnlyTheClaimTexts()
    {
        var code = Code(GizmoFile);

        Assert.That(code, Does.Contain("PawnClaims.Claim("));
        Assert.That(code, Does.Contain("PawnClaims.Release("));
        Assert.That(code, Does.Contain("PawnClaims.TakeOver("));
        Assert.That(code, Does.Contain("Multiplayer.username"));
        Assert.That(code, Does.Contain("Multiplayer.session?.players"));
        Assert.That(code, Does.Contain("Dialog_MessageBox"));
        foreach (var text in new[] { "Mine", "MineTip", "TakeOver", "YesTakeOver", "ClaimedBy(" })
            Assert.That(code, Does.Contain("PawnClaimTexts." + text), text);
        Assert.That(Regex.Matches(code, "\"[^\"]+\"").Select(m => m.Value).Where(v => v != "\"CancelButton\""), Is.Empty,
            "player texts belong in PawnClaimTexts");
    }

    [Test]
    public void AClaimIsAnnouncedOnlyWhenTheCommandWouldTakeIt()
    {
        var cap = Squash(ClientSource.Method(GizmoFile, "PawnClaimGizmos", "CapAllows").ToString());

        // The cap is the command's own rule, read locally; a refusal gives the player a message and posts no chat line.
        Assert.That(cap, Does.Contain("PawnClaimRule.CanClaim("));
        Assert.That(cap, Does.Contain("pawn.Dead||pawn.Destroyed"));
        Assert.That(cap, Does.Contain("Messages.Message(PawnClaimTexts.CapReached("));

        foreach (var (method, call) in new[] { ("TryClaim", "PawnClaims.Claim("), ("TryTakeOver", "PawnClaims.TakeOver(") })
        {
            var text = Squash(ClientSource.Method(GizmoFile, "PawnClaimGizmos", method).ToString());
            Assert.That(text.IndexOf("CapAllows(", StringComparison.Ordinal),
                Is.LessThan(text.IndexOf(call, StringComparison.Ordinal)), method);
            Assert.That(text.IndexOf(call, StringComparison.Ordinal), Is.LessThan(text.IndexOf("Say(", StringComparison.Ordinal)), method);
        }
    }

    [Test]
    public void TheGizmosShowOnlyForTheLocalColonyWithAtLeastTwoRealPlayers()
    {
        var gizmos = Squash(ClientSource.Method(GizmoFile, "PawnClaimGizmos", "For").ToString());

        Assert.That(gizmos, Does.Contain("multifaction:true"));
        Assert.That(gizmos, Does.Contain("Multiplayer.RealPlayerFaction"));
        Assert.That(gizmos, Does.Contain("PlayerType.Arbiter"));
        Assert.That(gizmos, Does.Contain(">=2"));
        Assert.That(Squash(File.ReadAllText(ClientSource.File(GizmoFile))),
            Does.Contain("[HarmonyPatch(typeof(Pawn),nameof(Pawn.GetGizmos))]"));
    }

    [Test]
    public void TheGateIsInterfaceOnly_NoCommandPathRefusalExists()
    {
        // The decision (lead ruling A650): the claim is etiquette. A colony mate may take it over with one click, and a
        // command carries no name the simulation could judge, so nothing here refuses a command. The docs say a modded or
        // altered client can still order a claimed pawn.
        foreach (var file in new[] { GateFile, GuardFile, GizmoFile })
            Assert.That(Code(file), Does.Not.Contain("ExecutingCmds"), file);
    }
}

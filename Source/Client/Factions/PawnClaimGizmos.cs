#nullable enable
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using Multiplayer.Common.Networking.Packet;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// "My pawns" (F3): the Mine toggle, or Take over for a pawn that another player claimed, on the colonists of the local
/// colony when at least two real players share it. A click calls the synced claim methods with the player's name, and the
/// interface then posts one plain chat line (not from inside the methods, which stay free of network calls). The claimant
/// name comes from Multiplayer.username here and travels in the payload.
/// </summary>
public static class PawnClaimGizmos
{
    private const char Division = '∕';

    public static IEnumerable<Gizmo> For(Pawn pawn)
    {
        if (Multiplayer.Client == null || Multiplayer.game?.gameComp is not { multifaction: true } || pawn == null)
            yield break;
        if (pawn.Faction == null || pawn.Faction != Multiplayer.RealPlayerFaction || !pawn.IsColonist)
            yield break;

        var local = Multiplayer.RealPlayerFaction;
        var players = Multiplayer.session?.players;
        if (players == null) yield break;
        var sharing = players.Count(p => p.type != PlayerType.Arbiter && p.factionId == local.loadID);
        if (!(sharing >= 2)) yield break;

        var name = Multiplayer.username;
        var claimant = Multiplayer.game.worldComp?.pawnClaims?.Table.ClaimantOf(pawn.thingIDNumber);
        var verdict = PawnClaimRule.Verdict(claimant, name);

        if (verdict == ClaimVerdict.Other)
        {
            yield return new Command_Action
            {
                defaultLabel = PawnClaimTexts.TakeOver,
                defaultDesc = PawnClaimTexts.ClaimedBy(claimant!),
                icon = TexCommand.Draft,
                action = () => Find.WindowStack.Add(new Dialog_MessageBox(
                    PawnClaimTexts.TakeOverAsk(pawn.LabelShort, claimant!),
                    PawnClaimTexts.YesTakeOver, () => TryTakeOver(pawn, name, claimant!),
                    "CancelButton".Translate()))
            };
            yield break;
        }

        yield return new Command_Toggle
        {
            defaultLabel = PawnClaimTexts.Mine,
            defaultDesc = PawnClaimTexts.MineTip,
            icon = TexCommand.Draft,
            isActive = () => verdict == ClaimVerdict.Mine,
            toggleAction = () =>
            {
                if (verdict == ClaimVerdict.Mine)
                {
                    PawnClaims.Release(pawn);
                    Say(PawnClaimTexts.ReleasedLine(name, pawn.LabelShort));
                }
                else
                    TryClaim(pawn, name);
            }
        };
    }

    // The chat line is posted only for a command that the synced method will take: the cap is its own rule, read here from
    // the saved table, and a player whose claim would be refused gets a message instead of a line that says otherwise.
    private static bool CapAllows(Pawn pawn)
    {
        var table = Multiplayer.game?.worldComp?.pawnClaims?.Table;
        if (table == null || pawn.Dead || pawn.Destroyed) return false;

        if (PawnClaimRule.CanClaim(table.CountFor(Multiplayer.RealPlayerFaction.loadID),
                table.ClaimantOf(pawn.thingIDNumber) != null))
            return true;

        Messages.Message(PawnClaimTexts.CapReached(PawnClaimRule.MaxClaims), MessageTypeDefOf.RejectInput, false);
        return false;
    }

    private static void TryClaim(Pawn pawn, string name)
    {
        if (!CapAllows(pawn)) return;

        PawnClaims.Claim(pawn, name);
        Say(PawnClaimTexts.ClaimedLine(name, pawn.LabelShort));
    }

    private static void TryTakeOver(Pawn pawn, string name, string oldClaimant)
    {
        if (!CapAllows(pawn)) return;

        PawnClaims.TakeOver(pawn, name);
        Say(PawnClaimTexts.TookOverLine(name, pawn.LabelShort, oldClaimant));
    }

    // A plain chat line. A line that starts with a slash would run as a chat command, so it is shown with a division slash.
    private static void Say(string line)
    {
        if (Multiplayer.Client == null) return;
        if (line.Length > 0 && line[0] == '/') line = Division + line.Substring(1);
        Multiplayer.Client.Send(ClientChatPacket.Create(line));
    }
}

[HarmonyPatch(typeof(Pawn), nameof(Pawn.GetGizmos))]
static class PawnClaimGizmoPatch
{
    static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result, Pawn __instance)
    {
        foreach (var gizmo in __result)
            yield return gizmo;
        foreach (var gizmo in PawnClaimGizmos.For(__instance))
            yield return gizmo;
    }
}

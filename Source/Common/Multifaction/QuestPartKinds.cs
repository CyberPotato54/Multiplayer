#nullable enable
using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// What a quest hand-off may do with each quest part type (G5). Common has no RimWorld reference, so the types are full
/// type names as strings. The sets come from an audit of every QuestPart subclass of the RimWorld 1.6.4871 decompile
/// (RimWorld/QuestPart_*.cs and RimWorld.QuestGen/QuestPart_*.cs, 246 types, 11 of them abstract): each type with its
/// inherited instance fields. A type is Plain only when it has no field of a map, map parent, pawn, thing, faction,
/// world object, site, cell, lord, target, caravan or transport ship type and no tick field, and does not act on a map
/// or on the game by itself. Anything not named here, a mod part included, is Refused: unknown parts are never guessed.
/// </summary>
public static class QuestPartKinds
{
    /// <summary>Nothing in the part ties it to a colony, a map, a pawn, a thing or a clock.</summary>
    public static readonly HashSet<string> Plain = new()
    {
        "RimWorld.QuestPart_Choice",
        "RimWorld.QuestGen.QuestPart_EngineClaimed",
        "RimWorld.QuestPart_Filter_AnyColonistWithCharityPrecept",
        "RimWorld.QuestPart_Filter_CanAcceptQuest",
        "RimWorld.QuestGen.QuestPart_Filter_DecreeNotPossible",
        "RimWorld.QuestPart_Filter_FactionNonPlayer",
        "RimWorld.QuestPart_Filter_Fail",
        "RimWorld.QuestPart_Filter_Hacked",
        "RimWorld.QuestPart_Filter_PlayerWealth",
        "RimWorld.QuestPart_Filter_AcceptedAfterTicks", // timeTicks is a duration against TicksSinceAccepted, not a stamp
        "RimWorld.QuestPart_Filter_Success",
        "RimWorld.QuestPart_Filter_ThingAnalyzed",
        "RimWorld.QuestPart_Filter_UnknownOutcome",
        "RimWorld.QuestPart_GiveTechprints",
        "RimWorld.QuestPart_Log",
        "RimWorld.QuestPart_MergeOutcomes",
        "RimWorld.QuestPart_Pass",
        "RimWorld.QuestPart_PassAll",
        "RimWorld.QuestPart_PassAllOutMany",
        "RimWorld.QuestPart_PassAllSequence",
        "RimWorld.QuestPart_PassAny",
        "RimWorld.QuestPart_PassAnyOutMany",
        "RimWorld.QuestPart_PassOutMany",
        "RimWorld.QuestPart_PassOutRandom",
        "RimWorld.QuestPart_PlayOneShotOnCamera",
        "RimWorld.QuestPart_QuestEnd",
        "RimWorld.QuestPart_QuestEndParent",
        "RimWorld.QuestPart_RecordHistoryEvent",
        "RimWorld.QuestPart_RequirementsToAcceptNoOngoingBestowingCeremony",
        "RimWorld.QuestPart_RequirementsToAcceptPlayerWealth",
        "RimWorld.QuestPart_RequirementsToAcceptResearch",
        "RimWorld.QuestGen.QuestPart_RoyalTitleHyperlink",
    };

    /// <summary>
    /// The only player-bound field is the map parent (QuestPart_DropPods and QuestPart_PawnsArrive retarget it
    /// themselves when it is null or unsuitable). The cell that aims at the old map (dropSpot, spawnNear) is cleared by
    /// the hand-off.
    /// </summary>
    public static readonly HashSet<string> Retargetable = new()
    {
        "RimWorld.QuestPart_DropPods",
        "RimWorld.QuestPart_JoinPlayer",
        "RimWorld.QuestPart_PawnsArrive",
    };

    /// <summary>
    /// A requirement whose only binding is the map parent (QuestPart_RequirementsToAcceptPlanetLayer: mapParent, and
    /// mapPawn, which must be null). The hand-off sets the map parent. It does not count as a part that moves a quest.
    /// </summary>
    public static readonly HashSet<string> MapParentOnly = new()
    {
        "RimWorld.QuestPart_RequirementsToAcceptPlanetLayer",
    };

    /// <summary>
    /// Timer and text parts of the activable family (QuestPartActivable). In an open offer they are NeverEnabled with
    /// EnableTick -1: nothing is stamped, delayTicks is relative, and accepting the quest enables them on the quest's
    /// clock (QuestPartActivable.cs:28-35, 147, 219-223). They may move only while not started and while the targets
    /// they hold are free (no spawned world object, no colony pawn).
    /// </summary>
    public static readonly HashSet<string> PendingActivable = new()
    {
        "RimWorld.QuestPart_DelayRandom",
        "RimWorld.QuestPart_Delay",
        "RimWorld.QuestPart_DescriptionPart",
        "RimWorld.QuestPart_InspectString",
        "RimWorld.QuestPart_WorldObjectTimeout",
    };

    /// <summary>
    /// Parts that only point at things that no colony holds yet: an unspawned world object of no player faction (a
    /// site that is placed near the giver at generation and spawned at accept, QuestNode_Root_Site.cs:126-138 and
    /// QuestPart_SpawnWorldObject.cs:47-66, so its tile stays near the giver whoever gets the quest), look targets that
    /// are none or such objects. They move only while every target they hold is free.
    /// </summary>
    public static readonly HashSet<string> FreeTargets = new()
    {
        "RimWorld.QuestPart_DestroyWorldObject",
        "RimWorld.QuestPart_Filter_AllPawnsDespawned",
        "RimWorld.QuestPart_Filter_AllPawnsDestroyed",
        "RimWorld.QuestPart_Filter_AllPawnsDowned",
        "RimWorld.QuestPart_Filter_AnyPawn",
        "RimWorld.QuestPart_Filter_AnyPawnAlive",
        "RimWorld.QuestPart_Filter_AnyPawnHasHediff",
        "RimWorld.QuestPart_Filter_AnyPawnInCombatShape",
        "RimWorld.QuestPart_Filter_AnyPawnPlayerControlled",
        "RimWorld.QuestPart_Filter_AnyPawnUnhealthy",
        "RimWorld.QuestPart_Filter_PawnDestroyed",
        "RimWorld.QuestPart_Letter",
        "RimWorld.QuestPart_Message",
        "RimWorld.QuestPart_SpawnWorldObject",
    };

    /// <summary>
    /// Parts whose only binding is a faction field. They count only while that faction is not a player faction (and
    /// for QuestPart_FactionGoodwillChange while it names no look target). The Reward classes of the game are not
    /// quest parts: a reward moves through the parts it generated, which sit in the choices of QuestPart_Choice.
    /// </summary>
    public static readonly HashSet<string> NpcFaction = new()
    {
        "RimWorld.QuestPart_FactionGoodwillChange",
        "RimWorld.QuestPart_FactionRelationChange",
        "RimWorld.QuestPart_InvolvedFactions",
        "RimWorld.QuestPart_PassWithFactionArg",
    };

    /// <summary>
    /// Every other concrete part type of the audit, with the reason of the audit as a trailing comment: a map, pawn,
    /// thing, faction or world object field, a tick field, an activable part (its enable tick is an absolute stamp,
    /// v1: refused), a part that makes child quests, or an effect that acts on the game by itself.
    /// </summary>
    public static readonly HashSet<string> Refused = new()
    {
        "RimWorld.QuestGen.QuestPart_ActivateStructuresAlert", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_AddContentsToShuttle", // map, pawn, thing, faction or world object field: items,pawns,shuttle
        "RimWorld.QuestPart_AddGiverQuest", // map, pawn, thing, faction or world object field: acceptee,parent
        "RimWorld.QuestPart_AddHediff", // map, pawn, thing, faction or world object field: pawns
        "RimWorld.QuestPart_AddMemoryThought", // map, pawn, thing, faction or world object field: otherPawn,pawn
        "RimWorld.QuestPart_AddQuestRefugeeDelayedReward", // map, pawn, thing, faction or world object field: acceptee,faction,lodgers,parent
        "RimWorld.QuestPart_AddQuest_RefugeeBetrayal", // map, pawn, thing, faction or world object field: acceptee,asker,factionOpponent,lodgers
        "RimWorld.QuestGen.QuestPart_AddShipJob", // transport ship
        "RimWorld.QuestGen.QuestPart_AddShipJob_Arrive", // map, pawn, thing, faction or world object field: cell,factionForArrival,mapOfPawn,mapParent
        "RimWorld.QuestGen.QuestPart_AddShipJob_FlyAway", // map, pawn, thing, faction or world object field: arrivalAction
        "RimWorld.QuestGen.QuestPart_AddShipJob_Unload", // transport ship
        "RimWorld.QuestGen.QuestPart_AddShipJob_WaitForever", // map, pawn, thing, faction or world object field: sendAwayIfAllDespawned,sendAwayIfAnyDespawnedDownedOrDead
        "RimWorld.QuestGen.QuestPart_AddShipJob_WaitSendable", // map, pawn, thing, faction or world object field: destination,sendAwayIfAllDespawned,sendAwayIfAnyDespawnedDownedOrDead
        "RimWorld.QuestGen.QuestPart_AddShipJob_WaitTime", // absolute or relative tick field: duration
        "RimWorld.QuestPart_Alert", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestGen.QuestPart_Alert_StructuresArriving", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_AllowDecreesForLodger", // map, pawn, thing, faction or world object field: lodger
        "RimWorld.QuestPart_AssaultColony", // map, pawn, thing, faction or world object field: faction,mapOfPawn,mapParent,pawns
        "RimWorld.QuestPart_AssaultThings", // map, pawn, thing, faction or world object field: faction,mapOfPawn,mapParent,pawns
        "RimWorld.QuestPart_AssignMechToMechanitor", // map, pawn, thing, faction or world object field: mech,mechanitor
        "RimWorld.QuestPart_BegForItems", // map, pawn, thing, faction or world object field: faction,mapOfPawn,mapParent,pawns
        "RimWorld.QuestPart_BestowingCeremony", // map, pawn, thing, faction or world object field: bestower,faction,mapOfPawn,mapParent
        "RimWorld.QuestPart_Bestowing_TargetChangedTitle", // map, pawn, thing, faction or world object field: bestower,pawn
        "RimWorld.QuestPart_BetrayMTB", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_BetrayalOffer", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_BiocodeWeapons", // map, pawn, thing, faction or world object field: pawns
        "RimWorld.QuestPart_Bossgroup", // map, pawn, thing, faction or world object field: bosses,faction,mapOfPawn,mapParent
        "RimWorld.QuestPart_BossgroupArrives", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_CameraJump", // jumps the camera and selects a look target
        "RimWorld.QuestGen.QuestPart_CerebrexCore", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestGen.QuestPart_ChangeGoodwillForAlivePawnsMissingFromShuttle", // map, pawn, thing, faction or world object field: faction,pawns
        "RimWorld.QuestPart_ChangeHeir", // map, pawn, thing, faction or world object field: faction,heir,holder
        "RimWorld.QuestPart_ChangeNeed", // map, pawn, thing, faction or world object field: pawn
        "RimWorld.QuestGen.QuestPart_CleanUpVoidAwakening", // map, pawn, thing, faction or world object field: map
        "RimWorld.QuestGen.QuestPart_CreepJoinerOutcomes", // absolute or relative tick field: timeout
        "RimWorld.QuestPart_DamageUntilDowned", // map, pawn, thing, faction or world object field: pawns
        "RimWorld.QuestGen.QuestPart_DarkenMap", // map, pawn, thing, faction or world object field: mapParent
        "RimWorld.QuestPart_DefendPoint", // map, pawn, thing, faction or world object field: faction,mapOfPawn,mapParent,pawns
        "RimWorld.QuestPart_DelayedRewardDropPods", // absolute or relative tick field: delayTicks
        "RimWorld.QuestGen.QuestPart_DestroyAllThingsOfDef", // map, pawn, thing, faction or world object field: mapParent
        "RimWorld.QuestPart_DestroyThingsOrPassToWorld", // map, pawn, thing, faction or world object field: things
        "RimWorld.QuestPart_DestroyThingsOrPassToWorldOnCleanup", // map, pawn, thing, faction or world object field: things
        "RimWorld.QuestPart_Dialog", // map, pawn, thing, faction or world object field: relatedFaction
        "RimWorld.QuestPart_DisableRandomMoodCausedMentalBreaks", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_DisableTradeRequest", // map, pawn, thing, faction or world object field: settlement
        "RimWorld.QuestGen.QuestPart_DistressCallAmbush", // map, pawn, thing, faction or world object field: site
        "RimWorld.QuestPart_DropMonumentMarkerCopy", // map, pawn, thing, faction or world object field: mapParent
        "RimWorld.QuestPart_EndGame", // ends the game and destroys the sent colonists
        "RimWorld.QuestPart_EnsureNotDowned", // map, pawn, thing, faction or world object field: pawns
        "RimWorld.QuestGen.QuestPart_EntityArrival", // absolute or relative tick field: voidAwakeningBeganTick
        "RimWorld.QuestPart_EscortPawn", // map, pawn, thing, faction or world object field: escortee,faction,mapOfPawn,mapParent
        "RimWorld.QuestPart_ExitOnShuttle", // map, pawn, thing, faction or world object field: faction,mapOfPawn,mapParent,pawns
        "RimWorld.QuestPart_ExtraFaction", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_FactionGoodwillChange_ShuttleSentThings", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_FactionGoodwillForMoodChange", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_FactionGoodwillLocked", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_FactionRelationKind", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_Filter_AllRequiredThingsLoaded", // map, pawn, thing, faction or world object field: shuttle
        "RimWorld.QuestPart_Filter_AllThingsHacked", // map, pawn, thing, faction or world object field: things
        "RimWorld.QuestPart_Filter_AllThingsHackedOrDestroyed", // map, pawn, thing, faction or world object field: things
        "RimWorld.QuestPart_Filter_AnyColonistAlive", // map, pawn, thing, faction or world object field: mapParent
        "RimWorld.QuestPart_Filter_AnyColonistCapableOfHacking", // map, pawn, thing, faction or world object field: mapParent
        "RimWorld.QuestPart_Filter_AnyHostileThreatToPlayer", // map, pawn, thing, faction or world object field: mapParent
        "RimWorld.QuestPart_Filter_AnyOnTransporter", // map, pawn, thing, faction or world object field: pawns,transporter
        "RimWorld.QuestPart_Filter_AnyOnTransporterCapableOfHacking", // map, pawn, thing, faction or world object field: transporter
        "RimWorld.QuestPart_Filter_ArgEqual", // holds an arbitrary object that may be a thing, pawn or faction
        "RimWorld.QuestPart_Filter_ArgNotEqual", // holds an arbitrary object that may be a thing, pawn or faction
        "RimWorld.QuestPart_Filter_BuiltNearSettlement", // map, pawn, thing, faction or world object field: mapParent,settlementFaction
        "RimWorld.QuestPart_Filter_FactionHostileToOtherFaction", // map, pawn, thing, faction or world object field: faction,other
        "RimWorld.QuestPart_GameCondition", // map, pawn, thing, faction or world object field: mapParent
        "RimWorld.QuestPart_GiveDiedOrDownedThoughts", // map, pawn, thing, faction or world object field: aboutPawn
        "RimWorld.QuestPart_GiveHediff", // map, pawn, thing, faction or world object field: aboutPawn
        "RimWorld.QuestGen.QuestPart_GiveMemoryToHumansOnMap", // map, pawn, thing, faction or world object field: mapParent
        "RimWorld.QuestPart_GiveNearPawn", // map, pawn, thing, faction or world object field: importantLookTarget,items,nearPawn,pawns
        "RimWorld.QuestPart_GiveRoyalFavor", // map, pawn, thing, faction or world object field: faction,giveTo
        "RimWorld.QuestPart_GiveToCaravan", // map, pawn, thing, faction or world object field: caravan,items,pawns
        "RimWorld.QuestPart_GuardianShipDelay", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestGen.QuestPart_Hyperlinks", // map, pawn, thing, faction or world object field: factions,pawns
        "RimWorld.QuestPart_Incident", // map, pawn, thing, faction or world object field: incidentParms,mapParent
        "RimWorld.QuestPart_Infestation", // map, pawn, thing, faction or world object field: loc,mapParent,overrideLoc
        "RimWorld.QuestPart_InitiateTradeRequest", // absolute or relative tick field: requestDuration
        "RimWorld.QuestPart_InnerFactionFight", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_IsDead", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_IsPrisoner", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_Leave", // map, pawn, thing, faction or world object field: pawns
        "RimWorld.QuestPart_LeavePlayer", // map, pawn, thing, faction or world object field: pawns,replacementFaction
        "RimWorld.QuestPart_LendColonistsToFaction", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_LinkUnnaturalCorpse", // map, pawn, thing, faction or world object field: aboutPawn
        "RimWorld.QuestPart_LookTargets", // map, pawn, thing, faction or world object field: targets
        "RimWorld.QuestPart_MechCluster", // map, pawn, thing, faction or world object field: dropSpot,mapParent,spawnedClusterPos
        "RimWorld.QuestGen.QuestPart_MechRelay", // map, pawn, thing, faction or world object field: relay
        "RimWorld.QuestGen.QuestPart_MetalHell", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestGen.QuestPart_MonolithPart", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestGen.QuestPart_MonolithTwisting", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_MoodBelow", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_NewColony", // map, pawn, thing, faction or world object field: otherFaction,tmpPawns,worldObjectDef
        "RimWorld.QuestPart_NoWorldObject", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestGen.QuestPart_Noctoliths", // map, pawn, thing, faction or world object field: damagedNoctoliths,mapParent,noctoliths
        "RimWorld.QuestPart_Notify_PlayerRaidedSomeone", // map, pawn, thing, faction or world object field: getRaidersFromMap,getRaidersFromMapParent
        "RimWorld.QuestPart_PassActivable", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_PassAllActivable", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_PassAnyActivable", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_PassOutInterval", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_PassWhileActive", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_PawnJoinOffer", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_PawnKilled", // map, pawn, thing, faction or world object field: faction,mapParent
        "RimWorld.QuestPart_PawnsAvailable", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_PawnsKilled", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestGen.QuestPart_PawnsNoLongerRequiredForShuttleOnRescue", // map, pawn, thing, faction or world object field: pawns,shuttle
        "RimWorld.QuestPart_PlantsHarvested", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_PlayerWealth", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_RandomRaid", // map, pawn, thing, faction or world object field: attackTargets,faction,mapParent
        "RimWorld.QuestGen.QuestPart_RandomWaves", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_RefugeeInteractions", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_ReimplantXenogerm", // absolute or relative tick field: waitDurationTicks
        "RimWorld.QuestGen.QuestPart_RelayStabilizersRemainingAlert", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_ReleaseParalyzedAnimals", // map, pawn, thing, faction or world object field: pawns
        "RimWorld.QuestPart_RemoveEquipmentFromPawns", // map, pawn, thing, faction or world object field: pawns
        "RimWorld.QuestPart_RemoveMemoryThought", // map, pawn, thing, faction or world object field: otherPawn,pawn
        "RimWorld.QuestPart_ReplaceLostLeaderReferences", // rewrites pawn references of the other parts
        "RimWorld.QuestPart_RequirePawnsCurrentlyOnShuttle", // map, pawn, thing, faction or world object field: shuttle
        "RimWorld.QuestPart_RequiredShuttleThings", // map, pawn, thing, faction or world object field: mapParent,shuttle
        "RimWorld.QuestPart_RequirementsToAcceptBedroom", // map, pawn, thing, faction or world object field: culpritsResult,mapParent,targetPawns,tmpOccupiedBeds
        "RimWorld.QuestPart_RequirementsToAcceptColonistWithTitle", // map, pawn, thing, faction or world object field: faction
        "RimWorld.QuestPart_RequirementsToAcceptFactionRelation", // map, pawn, thing, faction or world object field: otherFaction
        "RimWorld.QuestPart_RequirementsToAcceptNoDanger", // map, pawn, thing, faction or world object field: dangerTo,mapParent,mapPawn
        "RimWorld.QuestPart_RequirementsToAcceptPawnOnColonyMap", // map, pawn, thing, faction or world object field: pawn
        "RimWorld.QuestPart_RequirementsToAcceptThingStudied", // map, pawn, thing, faction or world object field: thing
        "RimWorld.QuestPart_RequirementsToAcceptThingStudied_ArchotechStructures", // map, pawn, thing, faction or world object field: thing
        "RimWorld.QuestPart_RequirementsToAcceptThroneRoom", // map, pawn, thing, faction or world object field: faction,forPawn
        "RimWorld.QuestPart_ReserveFaction", // map, pawn, thing, faction or world object field: faction
        "RimWorld.QuestPart_ReservePawns", // map, pawn, thing, faction or world object field: pawns
        "RimWorld.QuestPart_SagnuophageMeeting", // absolute or relative tick field: meetingDurationTicks
        "RimWorld.QuestGen.QuestPart_ScannerDurationRemainingAlert", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_SendShuttleAway", // map, pawn, thing, faction or world object field: shuttle
        "RimWorld.QuestPart_SendShuttleAwayOnCleanup", // map, pawn, thing, faction or world object field: shuttle
        "RimWorld.QuestGen.QuestPart_SendTransportShipAwayOnCleanup", // transport ship
        "RimWorld.QuestPart_SetAllApparelLocked", // map, pawn, thing, faction or world object field: pawns
        "RimWorld.QuestPart_SetFaction", // map, pawn, thing, faction or world object field: faction,things
        "RimWorld.QuestPart_SetFactionHidden", // map, pawn, thing, faction or world object field: faction
        "RimWorld.QuestGen.QuestPart_SetMonolithGleaming", // map, pawn, thing, faction or world object field: monolith
        "RimWorld.QuestPart_SetQuestNotYetAccepted", // flips the quest state
        "RimWorld.QuestPart_SetSitePartThreatPointsToCurrent", // map, pawn, thing, faction or world object field: site,useMapParentThreatPoints
        "RimWorld.QuestGen.QuestPart_SetupTransportShip", // map, pawn, thing, faction or world object field: items,pawns
        "RimWorld.QuestPart_ShuttleDelay", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_ShuttleLeaveDelay", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestGen.QuestPart_SightstealerWave", // map, pawn, thing, faction or world object field: faction,mapOfPawn,mapParent,pawns
        "RimWorld.QuestPart_SituationalThought", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_Skyfaller", // map, pawn, thing, faction or world object field: dropSpot,items,mapParent
        "RimWorld.QuestGen.QuestPart_SleepingMechs", // map, pawn, thing, faction or world object field: defendThing,lord,mapParent
        "RimWorld.QuestGen.QuestPart_SpawnMonolith", // spawns on a random player home map that no routing owner picked
        "RimWorld.QuestGen.QuestPart_SpawnPawnsInStructure", // map, pawn, thing, faction or world object field: pawns
        "RimWorld.QuestPart_SpawnSpaceDrone", // map, pawn, thing, faction or world object field: cell,factionForFindingSpot,innerSkyfallerThing,mapParent
        "RimWorld.QuestPart_SpawnThing", // map, pawn, thing, faction or world object field: cell,factionForFindingSpot,innerSkyfallerThing,mapParent
        "RimWorld.QuestGen.QuestPart_StabilizersRemainingAlert", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_StartDetectionRaids", // absolute or relative tick field: firstRaidDelayTicks
        "RimWorld.QuestPart_StartWick", // map, pawn, thing, faction or world object field: explosiveThing,initiator
        "RimWorld.QuestGen.QuestPart_StructureActivated", // counts structures that a map part spawned
        "RimWorld.QuestGen.QuestPart_StructureSpawned", // map, pawn, thing, faction or world object field: structure
        "RimWorld.QuestPart_SubquestGenerator_ArchonexusVictory", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_SubquestGenerator_Gravcores", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_SubquestGenerator_RelicHunt", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_SurpriseReinforcement", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestGen.QuestPart_SurveyScanner", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_ThingsProduced", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_ThreatsGenerator", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_TrackWhenExitMentalState", // map, pawn, thing, faction or world object field: cachedPawns,mapParent
        "RimWorld.QuestPart_TradeRequestInactive", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_TransporterPawns_Feed", // map, pawn, thing, faction or world object field: pawns,pawnsInTransporter
        "RimWorld.QuestPart_TransporterPawns_Tend", // map, pawn, thing, faction or world object field: pawns,pawnsInTransporter
        "RimWorld.QuestPart_TransporterPawns_TendWithMedicine", // map, pawn, thing, faction or world object field: pawns,pawnsInTransporter
        "RimWorld.QuestPart_Venerate", // absolute or relative tick field: venerateDurationTicks
        "RimWorld.QuestPart_VisitColony", // absolute or relative tick field: durationTicks
        "RimWorld.QuestPart_WaitForDurationThenExit", // absolute or relative tick field: durationTicks
        "RimWorld.QuestPart_WaitForEscort", // map, pawn, thing, faction or world object field: faction,mapOfPawn,mapParent,pawns
        "RimWorld.QuestGen.QuestPart_WanderingEntities", // activable part, its enable tick is an absolute stamp (v1: refused)
        "RimWorld.QuestPart_WorkDisabled", // activable part, its enable tick is an absolute stamp (v1: refused)
    };

    /// <summary>The kind of a part type by its full name. A name that is in no set is Refused.</summary>
    public static PartKind KindOf(string fullTypeName)
    {
        if (Plain.Contains(fullTypeName)) return PartKind.Plain;
        if (Retargetable.Contains(fullTypeName)) return PartKind.Retargetable;
        if (NpcFaction.Contains(fullTypeName)) return PartKind.NpcFaction;
        if (PendingActivable.Contains(fullTypeName)) return PartKind.PendingActivable;
        if (FreeTargets.Contains(fullTypeName)) return PartKind.FreeTargets;
        if (MapParentOnly.Contains(fullTypeName)) return PartKind.MapParentOnly;
        return PartKind.Refused;
    }
}

/// <summary>The way a hand-off treats a quest part type.</summary>
public enum PartKind
{
    Refused,
    Plain,
    Retargetable,
    NpcFaction,
    PendingActivable,
    FreeTargets,
    MapParentOnly,
}

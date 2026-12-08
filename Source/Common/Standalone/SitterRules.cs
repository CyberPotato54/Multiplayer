using System;

namespace Multiplayer.Common;

/// <summary>Why a sit ended. The Wire word goes into the event data and the saved mail text.</summary>
public enum SitterEndReason : byte
{
    /// <summary>The colony has no member left or no map.</summary>
    NoMembers,

    /// <summary>The grant ran out.</summary>
    Expired,

    /// <summary>A member of the colony joined the game while the sitter was in it.</summary>
    OwnerBack,

    /// <summary>A member typed /sitter end.</summary>
    MemberEnded,

    /// <summary>An admin typed /sitter end.</summary>
    AdminEnded,

    /// <summary>The sitter typed /sitter back.</summary>
    SitterEnded,

    /// <summary>Sitters were turned off, or holds or colony ownership were.</summary>
    Disabled
}

public enum GrantVerdict
{
    Ok, Off, NeedsHold, Sitting, Spectators, NotMember, NoMaps, Self, AlreadyMember, ColonyHasSitter, SitterBusy,
    UnknownPlayer
}

public enum TakeVerdict { Ok, Off, NeedsHold, NoGrant, Expired, OwnerHere, NoMaps }

/// <summary>What the service knows when a grant is asked for. Every field is a plain fact; the verdict is the order of the tests.</summary>
public sealed record GrantFacts(
    int MaxHours, bool HoldOn, bool Owned, bool CallerIsAdmin, bool CallerHasColony, bool CallerIsMember,
    bool CallerIsSitting, bool ColonyHasMaps, bool TargetIsCaller, bool TargetIsMember, bool ColonyHasSitter,
    bool SitterBusy, bool TargetKnown);

public sealed record TakeFacts(
    int MaxHours, bool HoldOn, bool Owned, bool HasGrant, bool Expired, bool MemberInGame, bool ColonyHasMaps);

/// <summary>
/// The colony sitter's rules (D7), pure. A sitter is a player the owner of a colony lets run it while no member plays.
/// Nothing here reads a clock: the caller passes the time.
/// </summary>
public static class SitterRules
{
    public const int DefaultHours = 24, DefaultMaxHours = 48, CeilingHours = 336;

    /// <summary>
    /// The documented list of what a sitter may not do, by the type and method of the synced entry (B7 puts a flag on each
    /// registration and its wiring test compares both lists). Trade, gifts, hand-offs, banishing and abandoning, ending
    /// or spending the colony, and the "my pawns" claims.
    /// </summary>
    public static readonly string[] RefusedNames =
    [
        "MpTradeSession.TryExecute",
        "FactionGiftUtility.OfferGiftsCommand",
        "GiftLaunchInCommand",
        "QuestHandOff.Give",
        "PawnBanishUtility.Banish",
        "CaravanAbandonOrBanishUtility.TryAbandonOrBanishViaInterface",
        "CaravanAbandonOrBanishUtility.TryAbandonSpecificCountViaInterface",
        "SettlementAbandonUtility.Abandon",
        "SettleInEmptyTileUtility.Settle",
        "SettleInExistingMapUtility.Settle",
        "SettlementUtility.Attack",
        "PawnClaims.Claim",
        "PawnClaims.Release",
        "PawnClaims.TakeOver",
        // The other ways to the same effects, found in the game's code (B7): a trade request hands goods to a settlement, a
        // ransom pays silver, a relation change declares hostility between colonies, a prisoner set to release or a slave
        // set to emancipate leaves, a pawn's gear dropped on another colony's map is a gift, the demand of a caravan
        // incident is a tribute, the AI core request spends silver, and a caravan sent to attack a settlement attacks on
        // arrival with no command to judge then.
        "TradeRequestComp.Fulfill",
        "ChoiceLetter_RansomDemand.Choices",
        "PawnChangeRelationGizmo.SetRelation",
        "Pawn_GuestTracker.SetExclusiveInteraction",
        "Pawn_GuestTracker.slaveInteractionMode",
        "ITab_Pawn_Gear.InterfaceDrop",
        "IncidentWorker_CaravanDemand.ActionGive",
        "FactionDialogMaker.RequestAICoreQuest",
        "Caravan_PathFollower.StartPath",
        // The vanilla ship to the stars (not a gravship): its countdown destroys the ship and what is in its caskets.
        "Building_ShipComputerCore.TryLaunch",
        // The gravship launch moves the colony and abandons what is left on the old map: the ritual start (refused and left
        // open, nothing consumed) and the two commit points of a launch begun earlier. The cancels, the placing of the ship and
        // AbortLanding stay open: refusing them would strand a ship the owner launched before leaving.
        "RitualSession.Start",
        "CompPilotConsole.StartChoosingDestination_NewTemp",
        "RitualOutcomeEffectWorker_GravshipLaunch.Apply",
        // A quest shuttle can leave from the tick by itself (leaveImmediatelyWhenSatisfied, ShipJob_WaitTime,
        // sendAwayIfAllDespawned), so loading one is refused: the loading accept, the autoload toggle and the order to board.
        // A quest shuttle is a transporter with a CompShuttle that is not the player's own (SitterShuttles).
        "TransporterLoading.TryAccept",
        "CompShuttle.CompGetGizmosExtra",
        "Pawn_JobTracker.TryTakeOrderedJob",
        // A royal permit (an orbital strike, military aid, laborers, resources, a shuttle) used on a map of another colony acts
        // against that colony: the loop that registers the targeting sources flags the permit workers, judged by the command's map.
        "ITargetingSource.OrderForceTarget",
        // "Send loaded shuttle" flies the loaded quest shuttle away with no destination, so what it carries is gone.
        "ShipJob_Wait.GetJobGizmos",
        // The colony's storyteller and difficulty: a change starts the colony's cooldown, which locks the owner out for a world day.
        "ColonyDifficulty.Apply"
    ];

    /// <summary>What a launch of transport pods or a shuttle is sent to do, by its arrival action.</summary>
    public enum LaunchTarget
    {
        /// <summary>Any other arrival action: visit, trade, form a caravan, land on the sender's own map.</summary>
        Other,

        /// <summary>A gift to the settlement of a faction.</summary>
        GiveGift,

        /// <summary>An attack on a settlement.</summary>
        AttackSettlement,

        /// <summary>A gift to a caravan.</summary>
        GiveToCaravan,

        /// <summary>A landing on a map.</summary>
        LandOnMap
    }

    /// <summary>
    /// Whether a gift of pods to a caravan goes to another colony's caravan. Fail closed: when the field that holds the caravan
    /// is not there (the game changed), the caravan cannot be read and the gift counts as going to another colony, so a
    /// sitter's gift is refused.
    /// </summary>
    public static bool GiveToCaravanIsAnotherColonys(bool caravanFieldFound, bool caravanBelongsToAnother) =>
        !caravanFieldFound || caravanBelongsToAnother;

    /// <summary>
    /// What a shuttle's landing (the TransportShip arrival action) is: an attack when it lands at a settlement of another
    /// faction than the sender's colony (the game's "AttackShuttle"), a landing on a map otherwise.
    /// </summary>
    public static LaunchTarget TransportShipTarget(bool atAnotherFactionsSettlement) =>
        atAnotherFactionsSettlement ? LaunchTarget.AttackSettlement : LaunchTarget.LandOnMap;

    /// <summary>
    /// Whether a sitter's launch is refused: gifts to a faction and attacks always, and a gift to a caravan or a landing
    /// when the caravan or the map belongs to another colony than the one the command carries.
    /// </summary>
    public static bool RefusesLaunch(LaunchTarget target, bool targetIsAnotherColonys) => target switch
    {
        LaunchTarget.GiveGift => true,
        LaunchTarget.AttackSettlement => true,
        LaunchTarget.GiveToCaravan => targetIsAnotherColonys,
        LaunchTarget.LandOnMap => targetIsAnotherColonys,
        _ => false
    };

    /// <summary>The hours of a grant: 24 (or the cap when lower) when not asked, at least 1, at most max. A max of 0 is "off"; the caller asks first.</summary>
    public static int ClampHours(int? asked, int max)
    {
        if (max <= 0) return 0;
        if (asked == null) return Math.Min(DefaultHours, max);
        if (asked.Value < 1) return 1;
        return Math.Min(asked.Value, max);
    }

    public static GrantVerdict CanGrant(GrantFacts f)
    {
        if (f.MaxHours <= 0) return GrantVerdict.Off;
        if (!f.HoldOn || !f.Owned) return GrantVerdict.NeedsHold;
        if (f.CallerIsSitting && !f.CallerIsAdmin) return GrantVerdict.Sitting;
        if (!f.CallerIsAdmin)
        {
            if (!f.CallerHasColony) return GrantVerdict.Spectators;
            if (!f.CallerIsMember) return GrantVerdict.NotMember;
        }

        if (!f.ColonyHasMaps) return GrantVerdict.NoMaps;
        if (f.TargetIsCaller) return GrantVerdict.Self;
        if (f.TargetIsMember) return GrantVerdict.AlreadyMember;
        if (f.ColonyHasSitter) return GrantVerdict.ColonyHasSitter;
        if (f.SitterBusy) return GrantVerdict.SitterBusy;
        if (!f.TargetKnown) return GrantVerdict.UnknownPlayer;
        return GrantVerdict.Ok;
    }

    public static TakeVerdict CanTake(TakeFacts f)
    {
        if (f.MaxHours <= 0) return TakeVerdict.Off;
        if (!f.HoldOn || !f.Owned) return TakeVerdict.NeedsHold;
        if (!f.HasGrant) return TakeVerdict.NoGrant;
        if (f.Expired) return TakeVerdict.Expired;
        if (f.MemberInGame) return TakeVerdict.OwnerHere;
        if (!f.ColonyHasMaps) return TakeVerdict.NoMaps;
        return TakeVerdict.Ok;
    }

    /// <summary>
    /// The reason a grant ends now, or null. No members or no map first, then the clock, then the owner's return (only while
    /// the sitter is inside the colony: an unused or parked grant waits for the owner to leave).
    /// </summary>
    public static SitterEndReason? EndDue(SitterGrant g, DateTime now, bool anyMembers, bool hasMaps, bool sitterInside,
        bool memberInColony)
    {
        if (!anyMembers || !hasMaps) return SitterEndReason.NoMembers;
        if (now >= g.UntilUtc) return SitterEndReason.Expired;
        if (sitterInside && memberInColony) return SitterEndReason.OwnerBack;
        return null;
    }
}

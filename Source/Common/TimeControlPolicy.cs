using System.Linq;

namespace Multiplayer.Common;

public enum TimeDenial { None, AdminsOnly, Held, NotOwner }

/// <summary>
/// Who may change the speed of a map or of the whole session (spec 3.5). Called by the command handler for every time
/// command that a player sends. A command that the server sends itself has no source player and is not checked.
/// </summary>
public static class TimeControlPolicy
{
    /// <summary>Step 2 for the global time: under HostOnly only an admin changes it while an admin plays.</summary>
    public static bool CanChangeGlobalTime(MultiplayerServer s, ServerPlayer p) =>
        s.settings.timeControl != TimeControl.HostOnly || p.IsAdmin || !s.PlayingPlayers.Any(x => x.IsAdmin);

    /// <summary>Steps 1 to 7. A denial says why the command is refused.</summary>
    public static bool Allows(MultiplayerServer s, ServerPlayer p, CommandType type, int mapId, byte[] data,
        out TimeDenial denial)
    {
        denial = TimeDenial.None;

        // Step 1
        if (type is not (CommandType.MapTimeSpeed or CommandType.GlobalTimeSpeed or CommandType.TimeSpeedVote))
            return true;

        // Step 2
        if (s.settings.timeControl == TimeControl.HostOnly &&
            type is CommandType.MapTimeSpeed or CommandType.GlobalTimeSpeed &&
            !p.IsAdmin && s.PlayingPlayers.Any(x => x.IsAdmin))
        {
            denial = TimeDenial.AdminsOnly;
            return false;
        }

        // Step 3: nothing has read the payload up to here.
        if (s.offlinePolicy is not { Active: true } offline) return true;

        // Step 4
        var target = TargetMap(type, mapId, data);
        if (target < 0) return true;

        // Step 5: a held colony's map takes no key from anybody. An admin's pause key is accepted: it changes nothing
        // in a map that is paused already and keeps the rule "an admin may pause, never run".
        var pause = IsPauseKey(type, data);
        if (offline.IsHeld(target))
        {
            offline.Reconcile("time");
            if (offline.IsHeld(target))
            {
                if (p.IsAdmin && pause) return true;

                denial = TimeDenial.Held;
                return false;
            }
        }

        // Step 6: under Owners, a colony's map takes its own players' keys. An admin follows the same rule on a colony
        // that is not theirs, except that their pause key (a MapTimeSpeed of 0) is accepted in every timeControl mode, and they
        // may run it after they released it with /offline release. None of their votes is accepted, a Paused vote and a
        // reset included: every client recomputes the map's speed from the votes still standing, so a reset could run a
        // map that another player paused with a speed command. Under LowestWins they pause with /pause.
        if (LagSettings.Of(s).MapSpeed == MapSpeedRule.Owners && offline.Owners.OwnerOf(target) is { } colony &&
            p.FactionId != colony)
        {
            if (p.IsAdmin && pause) return true;
            if (p.IsAdmin)
            {
                offline.Reconcile("time");
                if (offline.IsReleasedAway(colony)) return true;
            }

            denial = TimeDenial.NotOwner;
            return false;
        }

        // Step 7
        return true;
    }

    // The map a command speaks about, or -1: the command's map id for a map speed, the tickable id of a vote of 5 bytes.
    private static int TargetMap(CommandType type, int mapId, byte[] data)
    {
        if (type == CommandType.MapTimeSpeed) return mapId;
        if (type == CommandType.TimeSpeedVote && data.Length == 5) return System.BitConverter.ToInt32(data, 1);
        return -1;
    }

    // The admin's pause key: a MapTimeSpeed of 0. A vote is no pause key, and a reset can run a map from another vote.
    private static bool IsPauseKey(CommandType type, byte[] data) =>
        type == CommandType.MapTimeSpeed && data.Length > 0 && data[0] == 0;

    /// <summary>L421, and R20 to R22 when the player may get feedback now. The payload is read for a vote's map.</summary>
    public static void Refuse(MultiplayerServer s, ServerPlayer p, CommandType type, int mapId, TimeDenial denial,
        byte[]? data = null)
    {
        var target = data != null ? TargetMap(type, mapId, data) : mapId;
        var reason = denial switch
        {
            TimeDenial.Held => OfflineTexts.ReasonHeld,
            TimeDenial.NotOwner => OfflineTexts.ReasonNotOwner,
            _ => OfflineTexts.ReasonAdminsOnly
        };
        ServerLog.Detail(OfflineTexts.L421(type.ToString(), target < 0 ? mapId : target, p.Username, reason));
        if (s.offlinePolicy?.ShouldSendTimeFeedback(p) != true) return;

        p.SendMsg(denial switch
        {
            TimeDenial.Held => Colony(s, target, (c, f) => OfflineTexts.R20(c, f, p.IsAdmin)),
            TimeDenial.NotOwner => Colony(s, target,
                (c, _) => OfflineTexts.R21(c, p.IsAdmin, s.settings.timeControl == TimeControl.LowestWins)),
            _ => OfflineTexts.R22
        });
    }

    // The text for the colony that owns the map, named by its players.
    private static string Colony(MultiplayerServer s, int mapId, System.Func<ColonyLabel, int, string> text)
    {
        var owner = s.offlinePolicy?.Owners.OwnerOf(mapId) ?? -1;
        return text(ColonyLabel.Of(s, owner), owner);
    }
}

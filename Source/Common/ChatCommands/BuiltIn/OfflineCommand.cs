using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("offline", Description = "Show which colonies are held, and claim or assign their maps.",
    Usage = "offline | offline claim [mapId] [auto] | offline unclaim <mapId> | offline assign <mapId> <player|factionId> | offline release <player|factionId>")]
public class OfflineCommand : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Everyone;

    public override bool CanUse(IChatSource source) => Server.IsStandaloneServer && base.CanUse(source);

    // The client's automatic claim (offline claim [mapId] auto) is the client's report; the admin did not type it.
    public override bool RaisesRunEvent(ChatCommandContext context) =>
        !(context.RawArgs.Count > 1 && context.RawArgs[0].Equals("claim", StringComparison.OrdinalIgnoreCase) &&
          context.RawArgs[^1].Equals("auto", StringComparison.OrdinalIgnoreCase));

    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        var sub = args.Count > 0 ? args[0].ToLowerInvariant() : "";
        var ok = sub switch
        {
            "" => args.Count == 0,
            "claim" => args.Count is >= 1 and <= 3,
            "unclaim" or "release" => args.Count == 2,
            "assign" => args.Count == 3,
            _ => false
        };
        if (!ok)
        {
            CommandReply.Fail(context, OfflineTexts.Usage);
            return;
        }

        var policy = Server.offlinePolicy;
        if (policy == null)
        {
            CommandReply.Fail(context, OfflineTexts.R36(OfflineTexts.NoWorldLoaded));
            return;
        }

        switch (sub)
        {
            case "":
                List(context, policy);
                break;
            case "claim":
                Claim(context, policy, args.Skip(1).ToList());
                break;
            default:
                if (!CommandAuthority.Allows(CommandAccess.Admin, context.Source))
                {
                    CommandReply.Fail(context, PermissionDeniedMessage);
                    return;
                }

                if (sub == "unclaim") Unclaim(context, policy, args[1]);
                else if (sub == "assign") Assign(context, policy, args[1], args[2]);
                else Release(context, policy, args[1]);
                break;
        }
    }

    private string DisplayName(string key) => ColonyLabel.DisplayName(Server, key);

    private static string KeyOf(ServerPlayer p) => p.Identity?.Key ?? p.Username.ToLowerInvariant();

    // ---- offline ----

    private void List(ChatCommandContext context, OfflinePolicy policy)
    {
        var settings = LagSettings.Of(Server);
        var inactive = policy.Active ? "" : $", inactive: {policy.InactiveReason}";
        context.Source.SendMsg(
            $"Colonies: hold {(settings.HoldMaps ? "on" : "off")}, map speed {settings.MapSpeed}{inactive}");

        var memory = Server.factionMemory;
        foreach (var f in policy.Owners.Factions)
        {
            var names = memory?.MembersOf(f).Select(DisplayName).ToList() ?? [];
            var members = names.Count == 0 ? "no members" : string.Join(", ", names);
            var state = policy.IsColonyHeld(f) ? "held"
                : policy.IsAttended(f) ? "attended"
                : policy.ReleasedBy(f) is { } by ? $"released by {by}"
                : "away";
            context.Source.SendMsg(
                $"faction {f}: {members} | {state} | maps {string.Join(", ", policy.Owners.MapsOf(f))}");
        }

        var disputed = policy.Owners.DisputedMaps;
        if (disputed.Count > 0)
            context.Source.SendMsg($"disputed maps: {string.Join(", ", disputed)}");

        var unclaimed = LiveMapIds().Where(id => policy.Owners.Get(id) == null).ToList();
        if (unclaimed.Count > 0)
            context.Source.SendMsg($"unclaimed maps: {string.Join(", ", unclaimed)}");
    }

    // The live map ids: the keys of mapData and the maps with a command that a player sent. The world's command key
    // (ScheduledCommand.Global) is not a map.
    private IEnumerable<int> LiveMapIds()
    {
        var world = Server.worldData;
        var gate = Server.lagPolicy?.Gate;
        var ids = new SortedSet<int>(world.mapData.Keys);
        foreach (var id in world.mapCmds.Keys.ToList())
            if (id != ScheduledCommand.Global && gate != null && gate.IsLiveMap(id))
                ids.Add(id);
        return ids;
    }

    // ---- offline claim ----

    private void Claim(ChatCommandContext context, OfflinePolicy policy, List<string> rest)
    {
        var auto = rest.Count > 0 && rest[^1].Equals("auto", StringComparison.OrdinalIgnoreCase);
        if (auto) rest.RemoveAt(rest.Count - 1);

        var requested = -1;
        if (rest.Count > 1 || rest.Count == 1 && !TryInt(rest[0], out requested))
        {
            CommandReply.Fail(context, OfflineTexts.Usage);
            return;
        }

        // An automatic claim is the client's report; it does nothing while the rules are inactive.
        if (auto && !policy.Active) return;

        void Refuse(string text)
        {
            if (!auto) CommandReply.Fail(context, text);
        }

        if (context.Source is not ServerPlayer { hasJoined: true, IsPlaying: true } player)
        {
            Refuse(OfflineTexts.R10);
            return;
        }

        var memory = Server.factionMemory;
        if (memory == null)
        {
            Refuse(OfflineTexts.R36(OfflineTexts.ReasonNoFactionMemory));
            return;
        }

        var key = KeyOf(player);
        var factionId = player.FactionId;
        if (factionId == Server.worldData.spectatorFactionId || !memory.IsMember(key, factionId))
        {
            Refuse(OfflineTexts.R11);
            return;
        }

        var mapId = requested >= 0 ? requested : player.currentMapId;
        if (mapId < 0)
        {
            Refuse(OfflineTexts.R12);
            return;
        }

        // A faction the list calls an NPC faction and the server does not know as a colony claims nothing. The map is not
        // checked against the live maps: a new colony's first map is claimed (auto) before a join point stores it, and a
        // claim by an unvouched member proves nothing to the server (MapOwnership.HasTrustedMap).
        if (FactionIdRules.IsHeldNpc(Server, factionId))
        {
            Refuse(OfflineTexts.NpcFaction);
            return;
        }

        if (!policy.AllowTableRequest(player)) return;

        switch (policy.Owners.Claim(mapId, factionId, key, Server.gameTimer))
        {
            case ClaimResult.Added:
                var added = OfflineTexts.L414(mapId, factionId, player.Username);
                Server.SendChat(OfflineTexts.R15(player.Username, mapId));
                ServerLog.Log(added);
                Server.events.Raise("map.claimed", added, player.Username, MapData(mapId, factionId, "claimed"));
                policy.Reconcile("claim");
                break;
            case ClaimResult.Disputed:
                var entry = policy.Owners.Get(mapId)!;
                if (!auto) player.SendMsg(OfflineTexts.R13(mapId));
                Server.SendChat(OfflineTexts.R34(player.Username, mapId));
                var line = OfflineTexts.L423(mapId, entry.Faction, entry.By, player.Username, factionId);
                ServerLog.Log(line);
                Server.events.Raise("map.disputed", line, player.Username, new Dictionary<string, string>
                {
                    ["map"] = mapId.ToString(),
                    ["faction"] = entry.Faction.ToString(),
                    ["other"] = factionId.ToString()
                });
                policy.Reconcile("claim");
                break;
            case ClaimResult.StillDisputed:
                Refuse(OfflineTexts.R37(mapId));
                break;
            case ClaimResult.AssignedElsewhere:
                Refuse(OfflineTexts.R35(mapId));
                LogRefused(auto, mapId, player, OfflineTexts.ReasonAssigned);
                break;
            case ClaimResult.ColonyFull:
                var limit = LagSettings.Of(Server).MaxMapsPerFaction;
                Refuse(OfflineTexts.R14(limit));
                LogRefused(auto, mapId, player, OfflineTexts.ReasonColonyHolds(limit));
                break;
            case ClaimResult.TableFull:
                Refuse(OfflineTexts.R14(MapOwnership.MaxEntries));
                LogRefused(auto, mapId, player, OfflineTexts.ReasonTableFull(MapOwnership.MaxEntries));
                break;
        }
    }

    private static void LogRefused(bool auto, int mapId, ServerPlayer player, string reason)
    {
        var line = OfflineTexts.L415(mapId, player.Username, reason);
        if (auto) ServerLog.Detail(line);
        else ServerLog.Log(line);
    }

    private static bool TryInt(string text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private static Dictionary<string, string> MapData(int mapId, int factionId, string state) => new()
    {
        ["map"] = mapId.ToString(),
        ["faction"] = factionId.ToString(),
        ["state"] = state
    };

    // ---- offline unclaim, assign, release ----

    // The name that logs and replies show.
    private static string ByName(IChatSource source) => CommandAuthority.SourceName(source);

    // The form the table stores: admin: and the key for a player, else console or control.
    private static string StoredBy(IChatSource source)
    {
        if (source is ServerPlayer p) return "admin:" + KeyOf(p);
        var name = CommandAuthority.SourceName(source);
        return MapOwnership.IsValidBy(name) ? name : "console";
    }

    private static bool LimitOk(ChatCommandContext context, OfflinePolicy policy) =>
        context.Source is not ServerPlayer p || policy.AllowTableRequest(p);

    private void Unclaim(ChatCommandContext context, OfflinePolicy policy, string idText)
    {
        if (!TryInt(idText, out var mapId) || mapId < 0)
        {
            CommandReply.Fail(context, OfflineTexts.Usage);
            return;
        }

        if (!LimitOk(context, policy)) return;

        // MapOwnership.Remove writes L416.
        if (!policy.Owners.Remove(mapId, ByName(context.Source)))
        {
            CommandReply.Fail(context, OfflineTexts.R18(mapId));
            return;
        }

        context.Source.SendMsg(OfflineTexts.R17(mapId));
        policy.Reconcile("claim");
    }

    private void Assign(ChatCommandContext context, OfflinePolicy policy, string idText, string who)
    {
        if (!TryInt(idText, out var mapId) || mapId < 0)
        {
            CommandReply.Fail(context, OfflineTexts.Usage);
            return;
        }

        if (!LimitOk(context, policy)) return;

        if (!TryResolveFaction(policy, who, out var factionId, out var error))
        {
            CommandReply.Fail(context, error);
            return;
        }

        policy.Owners.Assign(mapId, factionId, StoredBy(context.Source), Server.gameTimer);
        var by = ByName(context.Source);
        var line = OfflineTexts.L414(mapId, factionId, by);
        context.Source.SendMsg(OfflineTexts.R16(mapId, ColonyLabel.Of(Server, factionId)));
        ServerLog.Log(line);
        Server.events.Raise("map.claimed", line, context.Source is ServerPlayer ? by : null,
            MapData(mapId, factionId, "assigned"));
        policy.Reconcile("claim");
    }

    private void Release(ChatCommandContext context, OfflinePolicy policy, string who)
    {
        if (!TryResolveFaction(policy, who, out var factionId, out var error))
        {
            CommandReply.Fail(context, error);
            return;
        }

        if (policy.Owners.MapsOf(factionId).Count == 0)
        {
            CommandReply.Fail(context, OfflineTexts.R27(ColonyLabel.Of(Server, factionId)));
            return;
        }

        if (!policy.Release(factionId, ByName(context.Source)))
        {
            CommandReply.Fail(context, OfflineTexts.R33(ColonyLabel.Of(Server, factionId)));
            return;
        }

        context.Source.SendMsg(OfflineTexts.R24(ColonyLabel.Of(Server, factionId)));
    }

    /// <summary>
    /// An all-digit text is a faction id. It is known when the faction memory knows it or when it owns maps, so an admin
    /// can still release or assign a colony whose last member was removed. A name resolves in the order of M4.
    /// </summary>
    private bool TryResolveFaction(OfflinePolicy policy, string text, out int factionId, out string error)
    {
        factionId = 0;
        error = "";
        var memory = Server.factionMemory;
        var spectators = Server.worldData.spectatorFactionId;
        if (memory == null)
        {
            error = OfflineTexts.R36(OfflineTexts.ReasonNoFactionMemory);
            return false;
        }

        if (text.Length > 0 && text.All(c => c is >= '0' and <= '9'))
        {
            if (TryInt(text, out var id) && id != spectators &&
                (memory.IsKnown(id, Server.worldData.hostFactionId, spectators) || policy.Owners.MapsOf(id).Count > 0))
            {
                factionId = id;
                return true;
            }

            error = OfflineTexts.R26(text);
            return false;
        }

        int? Colony(ServerPlayer p)
        {
            var key = KeyOf(p);
            var found = p.FactionId != spectators && memory.IsMember(key, p.FactionId)
                ? p.FactionId
                : ColonyOfKey(memory, key, spectators);
            return found == spectators ? null : found;
        }

        // 1. An online player whose name equals the text, ignoring letter case.
        var online = Server.playerManager.Players.FirstOrDefault(p =>
            p.Username != null && p.Username.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (online != null)
            return Found(Colony(online), online.Username, out factionId, out error);

        // 2. An identity key (an offline member).
        if (ColonyOfKey(memory, text.ToLowerInvariant(), spectators) is { } byKey)
        {
            factionId = byKey;
            return true;
        }

        // 3. PlayerLookup's substring match among joined players.
        var match = PlayerLookup.Find(Server, text, out var lookupError);
        if (match == null)
        {
            error = lookupError!;
            return false;
        }

        return Found(Colony(match), match.Username, out factionId, out error);
    }

    // The colony of an identity key: its home, else the first faction it is a member of (never the spectators).
    private static int? ColonyOfKey(FactionMemory memory, string key, int spectators)
    {
        if (memory.FactionOf(key) is { } home && home != spectators) return home;
        foreach (var f in memory.FactionIds)
            if (f != spectators && memory.IsMember(key, f))
                return f;
        return null;
    }

    private static bool Found(int? colony, string name, out int factionId, out string error)
    {
        factionId = colony ?? 0;
        error = colony == null ? OfflineTexts.R25(name) : "";
        return colony != null;
    }
}

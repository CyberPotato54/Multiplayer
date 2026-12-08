using System.Globalization;
using System.Linq;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("faction", Description = "List colonies and manage their members.",
    Usage = "faction list | faction add <name> <id> | faction remove <name> <id> | faction invite <name> | faction leave")]
public class FactionCommand : ChatCommand
{
    private const string UsageLine =
        "Usage: faction list | faction add <name> <id> | faction remove <name> <id> | faction invite <name> | faction leave";

    private const string MemoryOff = "The faction memory is off on this server.";
    private const string NotInColony = "You are not in a colony of your own.";
    private const string NotLoggedIn = "You are not logged in to an account. Join again first.";

    public override CommandAccess Access => CommandAccess.Everyone;

    public override bool CanUse(IChatSource source) => Server.IsStandaloneServer && base.CanUse(source);

    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        var sub = args.Count > 0 ? args[0].ToLowerInvariant() : "";
        var arity = sub switch { "list" => 1, "add" => 3, "remove" => 3, "invite" => 2, "leave" => 1, _ => -1 };
        if (arity < 0 || args.Count != arity)
        {
            CommandReply.Fail(context, UsageLine);
            return;
        }

        var memory = Server.factionMemory;
        if (memory == null)
        {
            CommandReply.Fail(context, MemoryOff);
            return;
        }

        if (sub != "invite" && sub != "leave" && !CommandAuthority.Allows(CommandAccess.Admin, context.Source))
        {
            CommandReply.Fail(context, PermissionDeniedMessage);
            return;
        }

        switch (sub)
        {
            case "list":
                List(context, memory);
                break;
            case "add":
                Add(context, memory, args[1], args[2]);
                break;
            case "remove":
                Remove(context, memory, args[1], args[2]);
                break;
            case "leave":
                Leave(context, memory);
                break;
            default:
                Invite(context, memory, args[1]);
                break;
        }
    }

    private ServerPlayer? OnlinePlayer(string key) =>
        Server.PlayingPlayers.FirstOrDefault(p => p.Identity?.Key == key);

    private string DisplayName(string key) =>
        Server.accounts?.Find(key)?.Name ?? OnlinePlayer(key)?.Username ?? key;

    private void List(ChatCommandContext context, FactionMemory memory)
    {
        var host = Server.worldData.hostFactionId;
        var spectators = Server.worldData.spectatorFactionId;

        string Members(int id)
        {
            var names = memory.MembersOf(id).Select(DisplayName).ToList();
            return names.Count == 0 ? "no members" : string.Join(", ", names);
        }

        context.Source.SendMsg($"Faction {host} (first colony): {Members(host)}");
        foreach (var id in memory.FactionIds)
        {
            if (id == host || id == spectators || memory.MembersOf(id).Count == 0) continue;
            var line = $"Faction {id}: {Members(id)}";
            if (memory.ClaimedBy(id) is { } claimer) line += $" (claimed by {DisplayName(claimer)})";
            context.Source.SendMsg(line);
        }

        context.Source.SendMsg($"Faction {spectators} (spectators)");
    }

    private bool TryFactionId(string text, out int id) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out id);

    private void Add(ChatCommandContext context, FactionMemory memory, string name, string idText)
    {
        if (!Account.IsValidName(name))
        {
            CommandReply.Fail(context, AccountCommandReplies.BadName);
            return;
        }

        if (!TryFactionId(idText, out var id))
        {
            CommandReply.Fail(context, UsageLine);
            return;
        }

        if (id == Server.worldData.spectatorFactionId)
        {
            CommandReply.Fail(context, $"Faction {id} is the spectators, which have no members.");
            return;
        }

        if (!memory.IsKnown(id, Server.worldData.hostFactionId, Server.worldData.spectatorFactionId))
        {
            CommandReply.Fail(context, $"Unknown faction id {id}.");
            return;
        }

        var key = Account.KeyOf(name);
        var shown = DisplayName(key) is var d && d == key ? name : d;
        if (!memory.AddMember(key, shown, id, CommandAuthority.SourceName(context.Source)))
        {
            CommandReply.Fail(context, FactionTexts.Full);
            return;
        }

        memory.SetHome(key, id);
        if (OnlinePlayer(key) is { } target && target.FactionId != id)
        {
            var old = target.FactionId;
            target.FactionId = id;
            Server.SendToPlaying(new ServerSetFactionPacket(target.id, id));
            Server.sitters?.OnFactionChanged(target, old);
        }

        context.Source.SendMsg($"{shown} is now a member of faction {id}.");
    }

    private void Remove(ChatCommandContext context, FactionMemory memory, string name, string idText)
    {
        if (!Account.IsValidName(name))
        {
            CommandReply.Fail(context, AccountCommandReplies.BadName);
            return;
        }

        if (!TryFactionId(idText, out var id))
        {
            CommandReply.Fail(context, UsageLine);
            return;
        }

        var key = Account.KeyOf(name);
        var shown = DisplayName(key) is var d && d == key ? name : d;
        if (!memory.IsMember(key, id))
        {
            CommandReply.Fail(context, $"{shown} is not a member of faction {id}.");
            return;
        }

        memory.RemoveMember(key, shown, id, CommandAuthority.SourceName(context.Source));
        if (OnlinePlayer(key) is { } target && target.FactionId == id)
        {
            var spectators = Server.worldData.spectatorFactionId;
            target.FactionId = spectators;
            Server.SendToPlaying(new ServerSetFactionPacket(target.id, spectators));
            Server.sitters?.OnFactionChanged(target, id);
        }

        context.Source.SendMsg($"{shown} is no longer a member of faction {id}.");
    }

    /// The caller of invite and leave: a player with an identity, in a colony of their own, logged in to the
    /// account when accounts are on. Replies and returns false otherwise.
    private bool TryCaller(ChatCommandContext context, FactionMemory memory, out ServerPlayer caller)
    {
        caller = null!;
        if (context.Source is not ServerPlayer player || player.Identity == null ||
            player.FactionId == Server.worldData.spectatorFactionId ||
            !memory.IsMember(player.Identity.Key, player.FactionId))
        {
            CommandReply.Fail(context, NotInColony);
            return false;
        }

        if (Server.accounts != null && !player.Identity.Verified)
        {
            CommandReply.Fail(context, NotLoggedIn);
            return false;
        }

        caller = player;
        return true;
    }

    private void Invite(ChatCommandContext context, FactionMemory memory, string name)
    {
        if (!TryCaller(context, memory, out var caller)) return;

        if (!Account.IsValidName(name))
        {
            CommandReply.Fail(context, AccountCommandReplies.BadName);
            return;
        }

        var key = Account.KeyOf(name);
        if (OnlinePlayer(key) is not { } target)
        {
            CommandReply.Fail(context, $"{name} is not online.");
            return;
        }

        if (Server.accounts != null && !target.Identity!.Verified)
        {
            var shownTarget = DisplayName(key);
            CommandReply.Fail(context,
                $"{shownTarget} is not logged in to an account. Invite {shownTarget} after they join again.");
            return;
        }

        var id = caller.FactionId;
        var callerKey = caller.Identity!.Key;
        var callerName = DisplayName(callerKey);
        var targetName = DisplayName(key);
        switch (memory.AddInvite(callerKey, callerName, key, targetName, id))
        {
            case InviteResult.Invited:
                context.Source.SendMsg($"{targetName} may now join your colony.");
                target.SendMsg(
                    $"{callerName} invites you to faction {id}. Use Join in the faction list within 10 minutes.");
                break;
            case InviteResult.Renewed:
                context.Source.SendMsg($"{targetName} may now join your colony.");
                break;
            case InviteResult.AlreadyMember:
                context.Source.SendMsg($"{targetName} is a member of faction {id} already.");
                break;
            case InviteResult.Full:
                CommandReply.Fail(context, FactionTexts.Full);
                break;
            default:
                CommandReply.Fail(context, NotInColony);
                break;
        }
    }

    private void Leave(ChatCommandContext context, FactionMemory memory)
    {
        if (!TryCaller(context, memory, out var caller)) return;

        var id = caller.FactionId;
        var key = caller.Identity!.Key;
        switch (memory.Leave(key, DisplayName(key), id, out var wait))
        {
            case LeaveResult.Left:
                var spectators = Server.worldData.spectatorFactionId;
                caller.FactionId = spectators;
                Server.SendToPlaying(new ServerSetFactionPacket(caller.id, spectators));
                Server.sitters?.OnFactionChanged(caller, id);
                context.Source.SendMsg($"You left faction {id}.");
                break;
            case LeaveResult.LastMember:
                CommandReply.Fail(context,
                    $"You are the last member of faction {id}. An admin can remove you with /faction remove.");
                break;
            case LeaveResult.TooSoon:
                CommandReply.Fail(context, $"You can leave a colony once a minute. Try again in {wait} seconds.");
                break;
            default:
                CommandReply.Fail(context, NotInColony);
                break;
        }
    }
}

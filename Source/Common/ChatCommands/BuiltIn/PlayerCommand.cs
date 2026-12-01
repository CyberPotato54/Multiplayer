using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Multiplayer.Common.ChatCommands;

/// <summary>The replies that the four account commands share.</summary>
internal static class AccountCommandReplies
{
    public const string OnlyConsole = "Only the server console can do that.";
    public const string AccountsOff = "Accounts are off on this server.";
    public const string BadName = "A name is 3 to 15 letters, digits or underscores.";

    public static AccountRegistry? Registry(ChatCommandContext context)
    {
        var registry = MultiplayerServer.instance?.accounts;
        if (registry == null) CommandReply.Fail(context, AccountsOff);
        return registry;
    }

    public static bool IsLocal(ChatCommandContext context) =>
        CommandAuthority.Allows(CommandAccess.Local, context.Source);

    /// <summary>Fails the command with the text of a status other than Done and returns false.</summary>
    public static bool Check(ChatCommandContext context, AccountRegistry registry, AccountChange change, string typedName)
    {
        var shown = registry.Find(Account.KeyOf(typedName))?.Name ?? typedName;
        string text;
        switch (change.Status)
        {
            case AccountChangeStatus.Done:
                return true;
            case AccountChangeStatus.AdminAccount:
                text = OnlyConsole;
                break;
            case AccountChangeStatus.BadName:
                text = BadName;
                break;
            case AccountChangeStatus.Exists:
                text = $"{shown} has an account already.";
                break;
            case AccountChangeStatus.NotFound:
                text = $"No account named {typedName}.";
                break;
            case AccountChangeStatus.Full:
                text = $"No free account ({registry.MaxAccounts}).";
                break;
            case AccountChangeStatus.NoLogin:
                text = $"{shown} has no password yet. Grant admin after the first join.";
                break;
            case AccountChangeStatus.BadReason:
                text = "A ban reason is at most 100 characters without control characters.";
                break;
            case AccountChangeStatus.FileInvalid:
                text = "players.toml changed on disk and is invalid. The change was not applied.";
                break;
            default:
                text = "Could not save players.toml. The change was not applied.";
                break;
        }

        CommandReply.Fail(context, text);
        return false;
    }
}

[ChatCommand("player", Description = "List, add, remove, reset or unlock player accounts.", Usage = "player list | player add <name> | player remove <name> | player reset <name> | player unlock <name> | player invite <name> [hours] | player invite <name> cancel")]
public class PlayerCommand : ChatCommand
{
    public const CommandAccess ResetAccess = CommandAccess.Local;
    public const CommandAccess RemoveAccess = CommandAccess.Local;
    public const CommandAccess UnlockProtectedAccess = CommandAccess.Local;

    private const string UsageLine = "Usage: player list | player add <name> | player remove <name> | player reset <name> | player unlock <name> | player invite <name> [hours] | player invite <name> cancel";

    public override CommandAccess Access => CommandAccess.Admin;

    public override bool CanUse(IChatSource source) => Server.IsStandaloneServer && base.CanUse(source);

    public override void Execute(ChatCommandContext context)
    {
        var registry = AccountCommandReplies.Registry(context);
        if (registry == null) return;

        var args = context.RawArgs;
        var sub = args.Count > 0 ? args[0].ToLowerInvariant() : "";
        var source = CommandAuthority.SourceName(context.Source);

        if (sub == "list" && args.Count == 1)
        {
            List(context, registry);
            return;
        }

        if (sub == "invite")
        {
            PlayerInviteCommand.Run(this, context, registry, args);
            return;
        }

        if (args.Count != 2 || sub is not ("add" or "remove" or "reset" or "unlock"))
        {
            CommandReply.Fail(context, UsageLine);
            return;
        }

        var name = args[1];
        switch (sub)
        {
            case "add":
            {
                var change = registry.Add(name, source);
                if (!AccountCommandReplies.Check(context, registry, change, name)) return;
                var added = change.Account!.Name;
                context.Source.SendMsg($"Added {added}. {added} joins with the server password and chooses a personal password in the join window.");
                break;
            }
            case "remove":
            {
                if (!Allowed(context, RemoveAccess)) return;
                var change = registry.Remove(name, source);
                if (!AccountCommandReplies.Check(context, registry, change, name)) return;
                context.Source.SendMsg($"Removed {change.Account!.Name}.");
                break;
            }
            case "reset":
            {
                if (!Allowed(context, ResetAccess)) return;
                var change = registry.Reset(name, source);
                if (change.Status == AccountChangeStatus.Unchanged)
                {
                    context.Source.SendMsg($"{change.Account!.Name} has no password yet, so nothing was reset.");
                    break;
                }

                if (!AccountCommandReplies.Check(context, registry, change, name)) return;
                var n = change.Account!.Name;
                context.Source.SendMsg($"Reset {n}'s password. Anyone who holds the server password can claim the name until {n} sets a new one: change the server password now and give it to {n} alone.");
                break;
            }
            default:
                Unlock(context, registry, name, source);
                break;
        }
    }

    private static bool Allowed(ChatCommandContext context, CommandAccess required)
    {
        if (CommandAuthority.Allows(required, context.Source)) return true;
        CommandReply.Fail(context, AccountCommandReplies.OnlyConsole);
        return false;
    }

    private void Unlock(ChatCommandContext context, AccountRegistry registry, string name, string source)
    {
        var isServer = name == LoginLimiter.ServerRecord;
        if (!isServer && !Account.IsValidName(name))
        {
            CommandReply.Fail(context, AccountCommandReplies.BadName);
            return;
        }

        var key = isServer ? name : Account.KeyOf(name);
        if ((isServer || registry.Find(key) is { Admin: true }) && !Allowed(context, UnlockProtectedAccess)) return;
        var shown = isServer ? name : registry.Find(key)?.Name ?? name;
        registry.Logins.Limiter.UnlockName(key);
        ServerLog.Log($"Login unlocked: {shown}, by {source}.");
        Server.events.Raise("account.unlocked", $"Login unlocked: {shown}.", isServer ? null : shown);
        context.Source.SendMsg($"Unlocked {shown}.");
    }

    private static void List(ChatCommandContext context, AccountRegistry registry)
    {
        context.Source.SendMsg($"Accounts ({registry.Count} of {registry.MaxAccounts}):");
        foreach (var account in registry.All)
        {
            var line = new StringBuilder("- ").Append(account.Name);
            if (account.Banned)
            {
                line.Append(": banned");
                if (account.BanReason != null) line.Append(" (").Append(account.BanReason).Append(')');
            }
            else
            {
                var parts = new List<string>();
                if (account.Hash == null) parts.Add("no password yet");
                if (account.Hash == null && registry.Invites.ExpiresOf(account.Key) is { } inviteEnds)
                    parts.Add("invite until " + inviteEnds.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC");
                if (account.Admin) parts.Add("admin");
                if (registry.IsOnline(account.Key)) parts.Add("online");
                else if (registry.IsOnlineWithoutLogin(account.Key)) parts.Add("online without a login");
                if (parts.Count > 0) line.Append(": ").Append(string.Join(", ", parts));
            }

            context.Source.SendMsg(line.ToString());
        }

        // The invites are read by the lines above. A file that cannot be used hides every invite, so say so.
        if (registry.Invites.ReadProblem != null)
            context.Source.SendMsg(PlayerInviteCommand.UnreadableText(registry.Invites));
    }
}

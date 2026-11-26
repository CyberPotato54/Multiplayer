using System.Linq;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("ban", Description = "Ban a player name.", Usage = "ban <name> [reason]")]
public class BanCommand : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Admin;

    public override bool CanUse(IChatSource source) => Server.IsStandaloneServer && base.CanUse(source);

    public override void Execute(ChatCommandContext context)
    {
        var registry = AccountCommandReplies.Registry(context);
        if (registry == null) return;

        var args = context.RawArgs;
        if (args.Count < 1)
        {
            CommandReply.Fail(context, "Usage: ban <name> [reason]");
            return;
        }

        var name = args[0];
        if (registry.Find(Account.KeyOf(name)) is { Admin: true } && !AccountCommandReplies.IsLocal(context))
        {
            CommandReply.Fail(context, AccountCommandReplies.OnlyConsole);
            return;
        }

        var reason = args.Count > 1 ? string.Join(" ", args.Skip(1)) : null;
        var change = registry.Ban(name, reason, CommandAuthority.SourceName(context.Source),
            refuseAdmin: !AccountCommandReplies.IsLocal(context));
        if (change.Status == AccountChangeStatus.Unchanged)
        {
            context.Source.SendMsg($"{change.Account!.Name} is banned already with that reason.");
            return;
        }

        if (!AccountCommandReplies.Check(context, registry, change, name)) return;
        context.Source.SendMsg($"Banned {change.Account!.Name}.");
    }
}

[ChatCommand("unban", Description = "Lift a ban.", Usage = "unban <name>")]
public class UnbanCommand : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Admin;

    public override bool CanUse(IChatSource source) => Server.IsStandaloneServer && base.CanUse(source);

    public override void Execute(ChatCommandContext context)
    {
        var registry = AccountCommandReplies.Registry(context);
        if (registry == null) return;

        if (context.RawArgs.Count != 1)
        {
            CommandReply.Fail(context, "Usage: unban <name>");
            return;
        }

        var name = context.RawArgs[0];
        var change = registry.Unban(name, CommandAuthority.SourceName(context.Source));
        if (change.Status == AccountChangeStatus.Unchanged)
        {
            context.Source.SendMsg($"{change.Account!.Name} is not banned.");
            return;
        }

        if (!AccountCommandReplies.Check(context, registry, change, name)) return;
        context.Source.SendMsg($"Unbanned {change.Account!.Name}.");
    }
}

using System.Linq;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("admin", Description = "List, grant or revoke admins.", Usage = "admin list | admin add <name> | admin remove <name>")]
public class AdminCommand : ChatCommand
{
    public const CommandAccess GrantAccess = CommandAccess.Local;

    private const string UsageLine = "Usage: admin list | admin add <name> | admin remove <name>";

    public override CommandAccess Access => CommandAccess.Admin;

    public override bool CanUse(IChatSource source) => Server.IsStandaloneServer && base.CanUse(source);

    /// <summary>The sentence that tells the owner when dev mode reaches the new or former admin.</summary>
    public static string DevModeSentence(string name)
    {
        var settings = MultiplayerServer.instance!.settings;
        return settings.debugMode && settings.devModeScope == DevModeScope.HostOnly
            ? $" Dev mode in {name}'s game follows at the next join."
            : "";
    }

    public override void Execute(ChatCommandContext context)
    {
        var registry = AccountCommandReplies.Registry(context);
        if (registry == null) return;

        var args = context.RawArgs;
        var sub = args.Count > 0 ? args[0].ToLowerInvariant() : "";

        if (sub == "list" && args.Count == 1)
        {
            var names = registry.All.Where(a => a.Admin).Select(a => a.Name).ToList();
            context.Source.SendMsg(names.Count == 0 ? "No admins." : $"Admins: {string.Join(", ", names)}.");
            return;
        }

        if (args.Count != 2 || sub is not ("add" or "remove"))
        {
            CommandReply.Fail(context, UsageLine);
            return;
        }

        if (!CommandAuthority.Allows(GrantAccess, context.Source))
        {
            CommandReply.Fail(context, PermissionDeniedMessage);
            return;
        }

        var name = args[1];
        var source = CommandAuthority.SourceName(context.Source);
        if (sub == "add")
        {
            var account = registry.Find(Account.KeyOf(name));
            if (account == null)
            {
                CommandReply.Fail(context, $"No account named {name}.");
                return;
            }

            if (account.Hash == null)
            {
                CommandReply.Fail(context, $"{account.Name} has no password yet. Grant admin after the first join.");
                return;
            }

            if (!registry.IsOnline(account.Key))
            {
                CommandReply.Fail(context, registry.IsOnlineWithoutLogin(account.Key)
                    ? $"{account.Name} is in the game without logging in to the account. Grant admin after {account.Name} joins again."
                    : $"{account.Name} is not online. Grant admin while the player is in the game.");
                return;
            }

            var change = registry.SetAdmin(name, true, source);
            if (change.Status == AccountChangeStatus.Unchanged)
            {
                context.Source.SendMsg($"{change.Account!.Name} is an admin already.");
                return;
            }

            if (!AccountCommandReplies.Check(context, registry, change, name)) return;
            var granted = change.Account!;
            context.Source.SendMsg($"{granted.Name} is now an admin. {granted.Name}'s password was set on {granted.PasswordSet ?? "an unknown day"}.{DevModeSentence(granted.Name)}");
        }
        else
        {
            var change = registry.SetAdmin(name, false, source);
            if (change.Status == AccountChangeStatus.Unchanged)
            {
                context.Source.SendMsg($"{change.Account!.Name} is not an admin.");
                return;
            }

            if (!AccountCommandReplies.Check(context, registry, change, name)) return;
            var revoked = change.Account!.Name;
            context.Source.SendMsg($"{revoked} is no longer an admin.{DevModeSentence(revoked)}");
        }
    }
}

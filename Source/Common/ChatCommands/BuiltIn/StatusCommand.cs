using System;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("status", Description = "Show multiplayer server status.", Usage = "status [full|--json]")]
public class StatusCommand : ChatCommand
{
    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        var full = args.Count == 1 && args[0].Equals("full", StringComparison.OrdinalIgnoreCase);
        var json = args.Count == 1 && args[0].Equals("--json", StringComparison.OrdinalIgnoreCase);
        if (args.Count > 1 || (args.Count == 1 && !full && !json))
        {
            CommandReply.Fail(context, "Usage: status [full|--json]");
            return;
        }

        if ((full || json) && !CommandAuthority.Allows(CommandAccess.Admin, context.Source))
        {
            CommandReply.Fail(context, PermissionDeniedMessage);
            return;
        }

        if ((full || json) && !Server.IsStandaloneServer)
        {
            CommandReply.Fail(context, "Only available on a standalone server.");
            return;
        }

        var facts = full || json ? HostStatus.Gather(Server) : HostStatus.GatherBase(Server);
        if (json)
        {
            context.Source.SendMsg(HostStatus.Json(facts));
            return;
        }

        foreach (var line in HostStatus.BaseLines(facts))
            context.Source.SendMsg(line);
        if (full)
            foreach (var line in HostStatus.HostLines(facts))
                context.Source.SendMsg(line);
    }
}

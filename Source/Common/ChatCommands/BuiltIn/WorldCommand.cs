using System.Globalization;

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("world", Description = "Audit the size of the world: by map, by colony and by kind.",
    Usage = "world audit [top N]", RequiresHost = true)]
public class WorldCommand : ChatCommand
{
    public override bool CanUse(IChatSource s) => Server.IsStandaloneServer && Server.history != null && base.CanUse(s);

    public override void Execute(ChatCommandContext context)
    {
        var args = context.RawArgs;
        var top = 3;
        var ok = args.Count >= 1 && string.Equals(args[0], "audit", System.StringComparison.OrdinalIgnoreCase);
        if (ok && args.Count == 3)
            ok = string.Equals(args[1], "top", System.StringComparison.OrdinalIgnoreCase) &&
                 int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out top) && top is >= 1 and <= 10;
        else if (ok && args.Count != 1)
            ok = false;
        if (!ok)
        {
            CommandReply.Fail(context, WorldAuditTexts.Usage);
            return;
        }

        var refusal = WorldAuditRunner.TryStart(Server, top);
        if (refusal != null)
        {
            CommandReply.Fail(context, refusal);
            return;
        }
        context.Source.SendMsg(WorldAuditTexts.Started);
    }
}

namespace Multiplayer.Common.ChatCommands;

[ChatCommand("reload", Description = "Reload settings.toml and players.toml.", Usage = "reload")]
public class ReloadCommand : ChatCommand
{
    public override CommandAccess Access => CommandAccess.Admin;

    public override bool CanUse(IChatSource source) => Server.IsStandaloneServer && base.CanUse(source);

    public override void Execute(ChatCommandContext context)
    {
        var reloader = Server.settingsReloader;
        if (reloader == null)
        {
            CommandReply.Fail(context, "Reload is not available on this server.");
            return;
        }

        var result = reloader.Reload(CommandAuthority.SourceName(context.Source));
        if (!result.Ok)
        {
            CommandReply.Fail(context, result.Reply);
            return;
        }

        context.Source.SendMsg(result.Reply);
        foreach (var note in result.Notes) context.Source.SendMsg(note);
    }
}

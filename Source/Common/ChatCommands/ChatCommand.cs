using Multiplayer.Common;

namespace Multiplayer.Common.ChatCommands;

public abstract class ChatCommand : IChatCommand
{
    private bool requiresHost;

    protected MultiplayerServer Server => MultiplayerServer.instance!;

    internal void ConfigurePermissions(bool requiresHost)
    {
        this.requiresHost = requiresHost;
    }

    /// <summary>Who may run the command. A command registered with requiresHost needs an admin.</summary>
    public virtual CommandAccess Access => requiresHost ? CommandAccess.Admin : CommandAccess.Everyone;

    public virtual bool CanUse(IChatSource source) => CommandAuthority.Allows(Access, source);

    public virtual string PermissionDeniedMessage => "No permission";

    public abstract void Execute(ChatCommandContext context);

    /// <summary>
    /// Whether an admin's run of this command raises the command.run event. A command that the client types for the
    /// player by itself returns false for that form, so the log shows only what a person typed.
    /// </summary>
    public virtual bool RaisesRunEvent(ChatCommandContext context) => true;

    public ServerPlayer? FindPlayer(string username)
    {
        return Server.GetPlayer(username);
    }
}

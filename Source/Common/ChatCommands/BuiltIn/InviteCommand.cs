using Multiplayer.Common.Util;

namespace Multiplayer.Common.ChatCommands;

/// <summary>
/// Prints the invite line of this server to the player who asked. Open to every player: the line holds the address the
/// owner chose to publish, the port, the build and the Workshop item, and no secret (v0.1.2 Q8).
/// </summary>
[ChatCommand("invite", Description = "Show the line that lets a friend find this server.", Usage = "invite")]
public class InviteCommand : ChatCommand
{
    public override bool CanUse(IChatSource source) => Server.IsStandaloneServer && base.CanUse(source);

    public override void Execute(ChatCommandContext context)
    {
        var configured = Server.standaloneSettings.Ops.PublicAddress;
        if (configured.Length == 0 || !OpsSettings.TryParsePublicAddress(configured, out var address, out var port))
        {
            CommandReply.Fail(context, InviteTexts.NoPublicAddress);
            return;
        }

        var data = new InviteData(address, port ?? DirectPort(), MpVersion.Version, ForkIds.WorkshopItemId);
        if (!InviteLine.IsValid(data))
        {
            // The build text of a debug or local build can hold a character the line does not take.
            CommandReply.Fail(context, InviteTexts.BuildNotAllowed);
            return;
        }

        context.Source.SendMsg(InviteTexts.ChatPrefix + InviteLine.Encode(data));
        context.Source.SendMsg(InviteTexts.SendHelp);
    }

    // The port of the first entry of directAddress, else the default port.
    private int DirectPort()
    {
        var first = Server.settings.directAddress.Split(MultiplayerServer.EndpointSeparator)[0];
        return Endpoints.TryParse(first, MultiplayerServer.DefaultPort, out var endpoint)
            ? endpoint.Port
            : MultiplayerServer.DefaultPort;
    }
}

using Multiplayer.Common.ChatCommands;

namespace Multiplayer.Common;

public static class CommandReply
{
    /// <summary>Sends the text to the source of the command and tells a source that records failures about it.</summary>
    public static void Fail(ChatCommandContext context, string text)
    {
        context.Source.SendMsg(text);
        (context.Source as ICommandFailureSink)?.MarkFailed();
    }
}

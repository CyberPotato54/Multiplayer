using Multiplayer.Common;

namespace Tests;

public class RecordingChatSource : IChatSource
{
    public List<string> Messages { get; } = [];
    public List<string> RawMessages { get; } = [];

    public void SendMsg(string msg)
    {
        Messages.Add(msg);
    }

    public void SendRawMsg(string msg)
    {
        Messages.Add(msg);
        RawMessages.Add(msg);
    }
}

public sealed class PrivateRecordingChatSource : RecordingChatSource, IPrivateChatSource, ICommandFailureSink
{
    public List<string> Failures { get; } = [];

    public void MarkFailed() => Failures.Add(Messages[^1]);
}

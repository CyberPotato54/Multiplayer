namespace Multiplayer.Common;

/// <summary>A chat source whose replies reach only the sender, such as a control channel.</summary>
public interface IPrivateChatSource : IChatSource
{
}

/// <summary>A chat source that is no player but has a name for the event log, such as a control channel.</summary>
public interface INamedChatSource : IChatSource
{
    string SourceName { get; }
}

/// <summary>A chat source that wants to know that a command failed. CommandReply.Fail calls it after the text.</summary>
public interface ICommandFailureSink
{
    void MarkFailed();
}

using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;

namespace Tests;

[TestFixture]
public class CommandReplyTest
{
    [Test]
    public void Fail_SendsTheText_ToAnyContext()
    {
        var source = new RecordingChatSource();

        CommandReply.Fail(new ChatCommandContext(source, "x", []), "No.");

        Assert.That(source.Messages, Is.EqualTo(new[] { "No." }));
    }

    [Test]
    public void Fail_MarksASourceThatRecordsFailures()
    {
        var source = new PrivateRecordingChatSource();

        CommandReply.Fail(new ChatCommandContext(source, "x", []), "No.");

        Assert.That(source.Messages, Is.EqualTo(new[] { "No." }));
        Assert.That(source.Failures, Is.EqualTo(new[] { "No." }));
    }

    [Test]
    public void SendMsg_AloneIsNoFailure()
    {
        var source = new PrivateRecordingChatSource();

        source.SendMsg("fine");

        Assert.That(source.Failures, Is.Empty);
    }

    [Test]
    public void PrivateRecordingChatSource_IsPrivate_AndRecordsFailures()
    {
        var source = new PrivateRecordingChatSource();

        Assert.That(source, Is.InstanceOf<IPrivateChatSource>());
        Assert.That(source, Is.InstanceOf<ICommandFailureSink>());
    }
}

using System.Collections.Generic;

namespace Multiplayer.Common.Social;

/// <summary>
/// The attachment of an event that pings friends on Discord: account keys, never ids. The webhook sink turns the keys into
/// Discord ids when it queues the message, so an id is in no event, log or status file.
/// </summary>
public sealed class MentionList
{
    public MentionList(IReadOnlyList<string> accountKeys) => AccountKeys = accountKeys;

    public IReadOnlyList<string> AccountKeys { get; }
}

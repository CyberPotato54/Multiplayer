using System;
using System.Collections.Generic;

namespace Multiplayer.Common;

/// <summary>
/// Something that happened on the server. Kind is a dotted name such as player.joined. Text is one sentence for a
/// log or a message. Data and Attachment carry the details for a subscriber that wants them. Neither Text nor Data
/// holds a secret or text from a client other than a username that passed the username pattern.
/// </summary>
public sealed class ServerEvent
{
    private static readonly IReadOnlyDictionary<string, string> NoData = new Dictionary<string, string>();

    public string Kind { get; init; } = "";
    public DateTime Utc { get; init; }
    public int Tick { get; init; }
    public string? Player { get; init; }
    public string Text { get; init; } = "";
    public IReadOnlyDictionary<string, string> Data { get; init; } = NoData;
    public object? Attachment { get; init; }
}

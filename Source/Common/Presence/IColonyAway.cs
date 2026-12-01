namespace Multiplayer.Common.Presence;

/// <summary>The optional source of "how long has this colony been empty". The Who is on window prints it when it has a value.</summary>
public interface IColonyAway
{
    string? AwayText(int factionId);
}

/// <summary>The source that knows nothing: every colony answers null.</summary>
public sealed class NoColonyAway : IColonyAway
{
    public string? AwayText(int factionId) => null;
}

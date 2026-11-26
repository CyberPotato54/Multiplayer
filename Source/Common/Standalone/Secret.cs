namespace Multiplayer.Common;

/// <summary>A value that must not reach a log line, an event or a reply. ToString never shows it.</summary>
public sealed class Secret(string value)
{
    public string Reveal() => value;

    public override string ToString() => "<redacted>";
}

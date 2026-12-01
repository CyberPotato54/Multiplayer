namespace Multiplayer.Common.Social;

/// <summary>The line under a server's name in the join menu, filled by the status probe. Sent nowhere: client texts.</summary>
public static class GlanceTexts
{
    public const string Checking = "Checking the server...";
    public const string Starting = "The server is starting.";
    public const string NoAnswer = "No answer. The server may be off, or too old to answer.";

    public static string Up(bool sameBuild, int? count)
    {
        var text = "Up, same build";
        if (count != null) text += ", " + count.Value + " online";
        return text + ".";
    }

    public static string OtherBuild(string version) =>
        "Up, but on another build (" + version + "). Update before joining.";

    public static string Tooltip(int secondsAgo) =>
        "Checked " + secondsAgo + " s ago. The server tells strangers only its state, its build and, if the owner allows it, " +
        "how many players are in.";
}

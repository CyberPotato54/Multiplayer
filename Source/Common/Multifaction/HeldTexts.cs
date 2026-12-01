namespace Multiplayer.Common.Multifaction;

/// <summary>The words of the lock that marks a held colony (Q1). Plain English, like VisitLinkTexts.</summary>
public static class HeldTexts
{
    public const string ThisColony = "this colony";

    public static string Tip(string? colonyName)
    {
        var colony = string.IsNullOrWhiteSpace(colonyName) ? ThisColony : colonyName!.Trim();
        return $"Held while the players of {colony} are away. The server refuses orders on this map until they play " +
               "again or an admin releases the colony.";
    }
}

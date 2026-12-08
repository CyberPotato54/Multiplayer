namespace Multiplayer.Common.Multifaction;

/// <summary>The words of the void monolith gate. Plain English; the grey reason and the refusal's log line share them.</summary>
public static class MonolithTexts
{
    /// <summary>The reason shown on a greyed button or option of the monolith's sequence.</summary>
    public const string NotYourMonolith = "This choice belongs to the colony that owns the void monolith.";

    /// <summary>The reason on a greyed gizmo or option of the monolith's comps when the world has no monolith (nothing can be ordered).</summary>
    public const string NoMonolith = "There is no void monolith to act on.";

    /// <summary>The subject of the refusal's log line (SessionIssuer.Allows: "Void monolith: refused a command from faction ...").</summary>
    public const string Subject = "Void monolith";
}

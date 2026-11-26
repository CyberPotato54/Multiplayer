namespace Multiplayer.Harness.Shared;

/// <summary>The read verbs and the class constructor hook (design-sync 2.7 and 14a). A read verb writes a `read` event
/// with `what`, `tick` and the value as its text; the rig compares the reads of both roles at the same tick, so the
/// scenarios run them as tick steps.</summary>
public static class ReadTargets
{
    public const string ReadEvent = "read";

    /// <summary>The statics static-read reads: the raid delay of the ancient signal quest (audit R20).</summary>
    public static readonly IReadOnlyList<string> Statics = ["RaidDelayTicks"];

    /// <summary>The classes whose class constructor the driver-only cctor hook runs (audit R20 and R21).</summary>
    public static readonly IReadOnlyList<string> ClassConstructors =
        ["CompCableConnection", "QuestNode_Root_AncientSignalActivation"];
}

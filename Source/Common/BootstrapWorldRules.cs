using System.Collections.Generic;
using Multiplayer.Common.Multifaction;

namespace Multiplayer.Common;

/// <summary>
/// The three rules a world is created with and keeps for good: async time, multifaction and time control. A standalone
/// server that holds no world sends the rules of its settings to the client that creates the world, and stores an
/// uploaded world only when it has them. The fourth member, the colony difficulty mode, is the mode a new world starts with;
/// the world owns it from then on and an admin may switch it, so it is carried and shown but never compared.
/// </summary>
public readonly record struct BootstrapWorldRules(bool AsyncTime, bool Multifaction, TimeControl TimeControl,
    ColonyDifficultyMode ColonyDifficulty = ColonyDifficultyPolicy.DefaultMode)
{
    public static BootstrapWorldRules From(ServerSettings settings) =>
        new(settings.asyncTime, settings.multifaction, settings.timeControl, settings.colonyDifficulty);

    /// <summary>Sets the rules in the settings a game is hosted with. Every other value stays.</summary>
    public void ApplyTo(ServerSettings settings)
    {
        settings.asyncTime = AsyncTime;
        settings.multifaction = Multifaction;
        settings.timeControl = TimeControl;
        settings.colonyDifficulty = ColonyDifficulty;
    }

    public static string OnOff(bool on) => on ? "on" : "off";

    public static string TimeControlName(TimeControl mode) => mode switch
    {
        TimeControl.EveryoneControls => "Everyone controls",
        TimeControl.LowestWins => "Lowest wins",
        TimeControl.HostOnly => "Host only",
        _ => mode.ToString()
    };

    /// <summary>The lines the bootstrap window shows above its create button.</summary>
    public string[] Lines() =>
    [
        $"Async time: {OnOff(AsyncTime)}",
        $"Multifaction: {OnOff(Multifaction)}",
        $"Time control: {TimeControlName(TimeControl)}",
        ColonyDifficultyTexts.RuleLine(ColonyDifficulty)
    ];

    /// <summary>
    /// One sentence for each rule in which the world differs from these rules, the server's. Empty when the world has
    /// all three.
    /// The colony difficulty mode is not compared: the admin may switch it later.
    /// </summary>
    public List<string> DifferencesOf(BootstrapWorldRules world)
    {
        var lines = new List<string>();
        if (world.AsyncTime != AsyncTime)
            lines.Add($"The world has async time {OnOff(world.AsyncTime)} and this server's settings say {OnOff(AsyncTime)}.");
        if (world.Multifaction != Multifaction)
            lines.Add($"The world has multifaction {OnOff(world.Multifaction)} and this server's settings say {OnOff(Multifaction)}.");
        if (world.TimeControl != TimeControl)
            lines.Add($"The world has time control \"{TimeControlName(world.TimeControl)}\" and this server's settings say " +
                      $"\"{TimeControlName(TimeControl)}\".");
        return lines;
    }
}

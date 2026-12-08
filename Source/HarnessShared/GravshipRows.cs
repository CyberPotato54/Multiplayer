using System.Collections.Generic;

namespace Multiplayer.Harness.Shared;

/// <summary>
/// The pure rules of the Gravship creation row (v0.1.3, ODY-10: The Gravship scenario cannot start a new colony while the server does not
/// allow unsafe actions; a creation command that names it is refused on every PC and the pawns its issuer sent for it are dropped, so
/// they do not join the next creation). The menu greys the scenario in the interface; a modified client sends the command anyway.
/// </summary>
public static class GravshipRows
{
    /// <summary>The ScenarioDef the product blocks (ScenarioGuard.TheGravship).</summary>
    public const string TheGravship = "TheGravship";

    /// <summary>The pawns a new colony starts with from the scenario the honest creation names (Crashlanded: three; vanilla's
    /// `startingPawnCount` default). A colony of more is a creation that took pawns it did not send: the refused creation's.</summary>
    public const int StartingPawns = 3;

    /// <summary>The log line every PC writes when it refuses a creation for its scenario (ScenarioTexts.RefusedLog, which a test
    /// compares). The read key `creation-refused` counts it through the driver's mark lines.</summary>
    public static string CreationRefusedLine(string scenarioDef) =>
        "Colony creation was refused: the scenario " + scenarioDef + " is not allowed while the server does not allow unsafe actions.";

    /// <summary>The start of that line, which the driver's log watch matches (LogMarks).</summary>
    public const string CreationRefusedPrefix = "Colony creation was refused: ";

    /// <summary>The reason the arguments of forge-create-faction (a faction name and a scenario def name) are refused, or null.</summary>
    public static string? CheckForge(IReadOnlyList<string> args)
    {
        const string verb = "forge-create-faction";
        if (args.Count != 2)
            return $"{verb} takes 2 arguments, got {args.Count}";
        if (CreateFactionArgs.Check([args[0]]) is { } nameRefusal)
            return $"{verb}: {nameRefusal}";
        if (!DlcChecks.IsDefName(args[1]))
            return $"{verb}: the scenario must be one def name, got '{args[1]}'";
        return null;
    }
}

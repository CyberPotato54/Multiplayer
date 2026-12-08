#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// Colony difficulty knows every field of the game's <c>Difficulty</c> by class (<see cref="DifficultyRanges.Classify"/>). A game
/// update can add a field. Copying it by reflection would still carry a value, but a reference type (a list, say) would be shared
/// between colonies and a dial that the normaliser does not know would be dropped without a word. So the first copy or
/// normalisation checks the class once and writes one error line that names the fields.
/// </summary>
public static class DifficultyFieldWatch
{
    private static bool reported;

    /// <summary>Logs, once, every field that is not in a known class or that holds a reference the copy would share.</summary>
    public static void ReportOnce()
    {
        if (reported) return;
        reported = true;

        var names = new List<string>();
        foreach (var field in typeof(Difficulty).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var kind = DifficultyRanges.Classify(field.Name);
            if (kind == DifficultyRanges.FieldClass.Unknown || kind != DifficultyRanges.FieldClass.NotSaved && SharesByReference(field.FieldType))
                names.Add(field.Name);
        }

        if (names.Count > 0)
            Log.Error(ColonyDifficultyTexts.UnknownFields(string.Join(", ", names)));
    }

    // A value type, a string and a def are copied by value or are meant to be shared; any other reference would be aliased.
    private static bool SharesByReference(Type type) =>
        !type.IsValueType && type != typeof(string) && !typeof(Def).IsAssignableFrom(type);

    /// <summary>For tests: reports again on the next call.</summary>
    public static void Reset() => reported = false;
}

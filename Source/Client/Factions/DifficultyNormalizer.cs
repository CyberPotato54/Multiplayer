#nullable enable
using System.Reflection;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// Turns the dials that arrive in a command into the dials every client keeps. The rule is "a live object equals a reloaded
/// one": a client that joins later builds each storyteller from the save, and the save keeps a custom difficulty whole but a
/// built-in one only as its def plus five Anomaly values (<c>Storyteller.SetupNonCustomDifficultyAnomalySettings</c>). So a
/// built-in difficulty is rebuilt from its def, and a custom one is taken field by field from the dials the picker offers, each
/// checked against its range; every other field stays the def's, so a modified client cannot set a dial the picker does not offer. The world-wide dials
/// are not set here: <c>ColonyDifficulty.PinWorldWideDials</c> writes them after the normaliser, in the command and after a load.
/// </summary>
public static class DifficultyNormalizer
{
    /// <summary>
    /// The normalised dials, or the dials as far as they got with <paramref name="problem"/> set to the refusal text (a value
    /// that is not finite or lies outside its range).
    /// </summary>
    /// <param name="sent">The dials of the command.</param>
    /// <param name="def">The difficulty def of the command.</param>
    /// <param name="current">The colony's storyteller now: the Anomaly playstyle is kept from it.</param>
    public static Difficulty Normalize(Difficulty sent, DifficultyDef def, Storyteller current, out string? problem)
    {
        problem = null;
        var result = DraftSync.Run(() => new Difficulty(def));

        DifficultyFieldWatch.ReportOnce();

        if (def.isCustom)
        {
            foreach (var range in DifficultyRanges.All)
            {
                if (!TakeFloat(sent, result, range.Field, out problem)) return result;
            }

            foreach (var flag in DifficultyRanges.Flags)
            {
                var field = typeof(Difficulty).GetField(flag);
                if (field != null && field.FieldType == typeof(bool))
                    field.SetValue(result, field.GetValue(sent));
            }
        }
        else if (ModsConfig.AnomalyActive)
        {
            // What a reload restores for a built-in difficulty.
            foreach (var name in AnomalyFloats)
                if (!TakeFloat(sent, result, name, out problem)) return result;
        }

        if (ModsConfig.AnomalyActive && ColonyDifficultyPolicy.AnomalyPlaystyleIsWorldWide)
            result.AnomalyPlaystyleDef = current.difficulty.AnomalyPlaystyleDef;

        return result;
    }

    // The Anomaly values a reload restores for a built-in difficulty (the playstyle is pinned separately).
    private static readonly string[] AnomalyFloats =
    {
        "anomalyThreatsInactiveFraction", "anomalyThreatsActiveFraction", "overrideAnomalyThreatsFraction", "studyEfficiencyFactor",
    };

    // Copies one float (or nullable float) dial from the command into the result after its range check. False with the
    // problem set when the value is refused.
    private static bool TakeFloat(Difficulty sent, Difficulty result, string name, out string? problem)
    {
        problem = null;
        var field = typeof(Difficulty).GetField(name);
        if (field == null) return true;

        if (field.FieldType == typeof(float))
        {
            var value = (float)field.GetValue(sent)!;
            problem = DifficultyRanges.Check(name, value);
            if (problem != null) return false;
            field.SetValue(result, DifficultyRanges.Clamp(name, value));
        }
        else if (field.FieldType == typeof(float?))
        {
            var value = (float?)field.GetValue(sent);
            if (value.HasValue)
            {
                problem = DifficultyRanges.Check(name, value.Value);
                if (problem != null) return false;
            }

            field.SetValue(result, value.HasValue ? DifficultyRanges.Clamp(name, value.Value) : (float?)null);
        }

        return true;
    }

    /// <summary>
    /// Whether every dial of the two is equal. The cached threat curve is derived from a dial and left out.
    /// </summary>
    public static bool Equal(Difficulty a, Difficulty b)
    {
        foreach (var field in typeof(Difficulty).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (field.IsStatic) continue;

            // The derived curve is not a dial. The playstyle is compared through its getter below: the raw field is null on an
            // object that was never given one and the getter reads that as the default, so a raw compare would call them different.
            if (field.Name == "anomalyPlaystyleDef" || DifficultyRanges.IsDerived(field.Name)) continue;

            if (!Equals(field.GetValue(a), field.GetValue(b))) return false;
        }

        return Equals(a.AnomalyPlaystyleDef, b.AnomalyPlaystyleDef);
    }
}

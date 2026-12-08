using System.Reflection;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// An independent copy of a <see cref="Difficulty"/>. <c>Storyteller</c>'s constructor stores the reference it is given, so a
/// storyteller made from another one's <c>difficulty</c> shares the object, and an edit of one dial changes both. Every
/// storyteller of a colony therefore holds a copy made here.
/// </summary>
public static class DifficultyCopy
{
    private const BindingFlags AllFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>A copy of <paramref name="source"/> with no field shared with it.</summary>
    public static Difficulty Of(Difficulty source, DifficultyDef def)
    {
        // A built-in difficulty is what a reload makes of it: the def's values plus the Anomaly values that the game saves for
        // a non-custom difficulty (Storyteller.SetupNonCustomDifficultyAnomalySettings). Any other edit of a live object is
        // not kept, so a copy of the live object equals the object a client that loads the save reads.
        if (def != null && !def.isCustom)
        {
            // new Difficulty(def) calls the synced CopyFrom: with sync on (the window builds its draft in the interface) the call
            // would be skipped and sent, and the copy would stay empty. So it is built with sync off (see DraftSync).
            var rebuilt = DraftSync.Run(() => new Difficulty(def));
            if (ModsConfig.AnomalyActive)
            {
                rebuilt.anomalyThreatsInactiveFraction = source.anomalyThreatsInactiveFraction;
                rebuilt.anomalyThreatsActiveFraction = source.anomalyThreatsActiveFraction;
                rebuilt.overrideAnomalyThreatsFraction = source.overrideAnomalyThreatsFraction;
                rebuilt.studyEfficiencyFactor = source.studyEfficiencyFactor;
                rebuilt.AnomalyPlaystyleDef = source.AnomalyPlaystyleDef;
            }

            return rebuilt;
        }

        return Of(source);
    }

    /// <summary>
    /// A field-by-field copy of every saved value, for a custom difficulty. It does not use the game's
    /// saver, so it is safe in the middle of a load, where the saver must not be started again. The cached threat curve is
    /// rebuilt, not shared.
    /// </summary>
    public static Difficulty Of(Difficulty source)
    {
        DifficultyFieldWatch.ReportOnce();

        var copy = new Difficulty();
        foreach (var field in typeof(Difficulty).GetFields(AllFields))
        {
            if (field.IsStatic || field.IsLiteral) continue;

            // A field the game does not save reads its initial value after a reload, so the copy keeps the initial value of
            // the new object and not the live one. The derived curve is rebuilt below.
            if (DifficultyRanges.Classify(field.Name) == DifficultyRanges.FieldClass.NotSaved) continue;

            field.SetValue(copy, field.GetValue(source));
        }

        copy.SetMinThreatPointsCurve();
        return copy;
    }
}

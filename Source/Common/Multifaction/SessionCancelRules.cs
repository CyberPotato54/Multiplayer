using System;

namespace Multiplayer.Common.Multifaction;

public enum SessionCancelEntry { Cancel, OpenOnly, Note, None }

public readonly record struct SessionCancelRow(SessionCancelEntry Entry, string Label, string? Note);

/// <summary>Which pausing dialogs get a cancel entry, under which label, and the texts around it.</summary>
public static class SessionCancelRules
{
    public const string GrowthMomentNote = "Ends when the choice is made. Open the letter.";
    public const string GravshipTravelNote = "Ends when the flight ends.";
    public const string PauseLockNote = "Set by another mod, which ends it.";

    public static SessionCancelRow For(string typeFullName)
    {
        switch (typeFullName)
        {
            case "Multiplayer.Client.MpTradeSession":
                return Cancel("Trade");
            case "Multiplayer.Client.CaravanFormingSession":
                return Cancel("Caravan forming");
            case "Multiplayer.Client.Persistent.RitualSession":
                return Cancel("Ritual");
            case "Multiplayer.Client.Persistent.PsychicRitualSession":
                return Cancel("Psychic ritual");
            case "Multiplayer.Client.TransporterLoading":
                return Cancel("Transporter loading");
            case "Multiplayer.Client.Persistent.MapPortalSession":
                return Cancel("Map portal");
            case "Multiplayer.Client.Persistent.CaravanSplittingSession":
                return new SessionCancelRow(SessionCancelEntry.OpenOnly, "Caravan splitting", null);
            case "Multiplayer.Client.Persistent.GrowthMomentSession":
                return new SessionCancelRow(SessionCancelEntry.Note, "Growth moment", GrowthMomentNote);
            case "Multiplayer.Client.Persistent.GravshipTravelSession":
                return new SessionCancelRow(SessionCancelEntry.Note, "Gravship flight", GravshipTravelNote);
            case "Multiplayer.Client.Persistent.PauseLockSession":
                return new SessionCancelRow(SessionCancelEntry.Note, "Pause lock", PauseLockNote);
            default:
                return new SessionCancelRow(SessionCancelEntry.None, ShortName(typeFullName), null);
        }
    }

    public static string MenuLabel(string sessionLabel) => "Cancel: " + sessionLabel;

    public static string ConfirmText(string sessionLabel, string? ownerName, bool ownerIsLocal)
    {
        if (ownerName == null || ownerIsLocal)
            return "Cancel \"" + sessionLabel + "\"?";

        return "Cancel \"" + sessionLabel + "\" of " + ownerName + "? " + ownerName + " can start it again.";
    }

    private static SessionCancelRow Cancel(string label) => new(SessionCancelEntry.Cancel, label, null);

    private static string ShortName(string typeFullName)
    {
        var index = typeFullName.LastIndexOfAny(new[] { '.', '+' });
        return index < 0 ? typeFullName : typeFullName.Substring(index + 1);
    }
}

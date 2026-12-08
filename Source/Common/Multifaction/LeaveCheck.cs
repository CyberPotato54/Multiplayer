using System;
using System.Collections.Generic;
using System.Globalization;

namespace Multiplayer.Common.Multifaction;

/// <summary>The ways out that can show the leave list. The menu covers its two quits and the waiting box.</summary>
[Flags]
public enum LeaveEntry
{
    None = 0,
    /// <summary>"Quit to main menu" and "Quit to OS", and the waiting box, which calls the menu's quit.</summary>
    Menu = 1,
    /// <summary>The window's close button and Alt+F4, through Application.wantsToQuit.</summary>
    CloseRequest = 2
}

public enum LeaveItemKind { Caravan, Pods, Away, Session }

/// <summary>A caravan of the leaver's colony on the world map. A null destination means it stands.</summary>
public sealed record CaravanFact(string Name, string? Destination, float DaysOfFood);

/// <summary>A group of transport pods of the leaver's colony in flight.</summary>
public sealed record PodsFact(string Destination);

/// <summary>People of the leaver's colony on a map whose parent is another faction.</summary>
public sealed record AwayFact(string MapLabel, int People);

/// <summary>An open session the leaver's colony takes part in, by its type's full name.</summary>
public sealed record SessionFact(string TypeFullName, string Where);

/// <summary>What the client read about the leaver's colony before the leave.</summary>
public sealed record LeaveFacts(
    IReadOnlyList<CaravanFact> Caravans,
    IReadOnlyList<PodsFact> Pods,
    IReadOnlyList<AwayFact> Away,
    IReadOnlyList<SessionFact> Sessions)
{
    public static readonly LeaveFacts None = new([], [], [], []);
}

public sealed record LeaveItem(LeaveItemKind Kind, string Text);

/// <summary>
/// The list of what keeps moving while the leaver is away (item 4 part 2): caravans, transport pods in flight, people on
/// a map the colony's pause does not cover, and open sessions. It holds no game type, so tests feed it facts.
/// </summary>
public static class LeaveCheck
{
    /// <summary>
    /// The step 0 switch: the ways out that show the list. Without CloseRequest the close gate starts the quit save as
    /// part 1 does, and a list opened from the menu still takes a close request as Leave anyway.
    /// </summary>
    public const LeaveEntry ShownOn = LeaveEntry.Menu | LeaveEntry.CloseRequest;

    /// <summary>The game's DaysWorthOfFoodCalculator.InfiniteDaysWorthOfFood: food that does not run out.</summary>
    public const float EnoughDays = 600f;

    private static readonly HashSet<string> ListedSessions =
    [
        "Multiplayer.Client.MpTradeSession",
        "Multiplayer.Client.CaravanFormingSession",
        "Multiplayer.Client.Persistent.CaravanSplittingSession",
        "Multiplayer.Client.Persistent.RitualSession",
        "Multiplayer.Client.Persistent.PsychicRitualSession",
        "Multiplayer.Client.TransporterLoading",
        "Multiplayer.Client.Persistent.MapPortalSession",
        "Multiplayer.Client.Persistent.GravshipTravelSession"
    ];

    /// <summary>The list shows on a standalone server, for a game that is not desynced, on the entries ShownOn names.</summary>
    public static bool Shows(LeaveEntry entry, LeaveEntry shownOn, bool standalone, bool desynced) =>
        standalone && !desynced && (shownOn & entry) != 0;

    /// <summary>Caravans, pods, people away and sessions, in that order; each kind in the order of its facts.</summary>
    public static IReadOnlyList<LeaveItem> Items(LeaveFacts facts, bool heldCaravansOn = true)
    {
        var items = new List<LeaveItem>();

        foreach (var c in facts.Caravans)
            items.Add(new LeaveItem(LeaveItemKind.Caravan, CaravanLine(c, heldCaravansOn)));

        foreach (var p in facts.Pods)
            items.Add(new LeaveItem(LeaveItemKind.Pods, PodsLine(p.Destination, HeldCaravanRule.HoldPodsInFlight && heldCaravansOn)));

        foreach (var a in facts.Away)
        {
            var who = a.People == 1
                ? $"One of your people is on {a.MapLabel}."
                : $"{a.People.ToString(CultureInfo.InvariantCulture)} of your people are on {a.MapLabel}.";
            items.Add(new LeaveItem(LeaveItemKind.Away,
                who + " This map runs with whoever plays. Your colony's pause does not cover it unless you claimed it."));
        }

        foreach (var s in facts.Sessions)
        {
            if (!ListedSessions.Contains(s.TypeFullName)) continue;
            var label = SessionCancelRules.For(s.TypeFullName).Label;
            items.Add(new LeaveItem(LeaveItemKind.Session,
                $"{label} is open ({s.Where}). It stays open while you are away."));
        }

        return items;
    }

    /// <summary>
    /// The line for a caravan. When the held caravans hook is off for this session (heldCaravansOn false) nothing waits, and
    /// the line says only that the caravan keeps going.
    /// </summary>
    private static string CaravanLine(CaravanFact c, bool heldCaravansOn)
    {
        if (!heldCaravansOn)
            return c.Destination != null
                ? $"{c.Name} travels to {c.Destination} with {Food(c.DaysOfFood)}. It keeps travelling and eating while you are away."
                : $"{c.Name} stands on the world map with {Food(c.DaysOfFood)}. It keeps eating while you are away.";

        return c.Destination != null
            ? $"{c.Name} travels to {c.Destination} with {Food(c.DaysOfFood)}. If your server holds colonies that are away, it waits with your maps. If it does not, it keeps travelling and eating."
            : $"{c.Name} stands on the world map with {Food(c.DaysOfFood)}. If your server holds colonies that are away, it waits with your maps. If it does not, it keeps eating.";
    }

    /// <summary>
    /// The line for pods in flight. When pods are held with their colony (HeldCaravanRule.HoldPodsInFlight) they wait; when
    /// they are not, the pods land while the leaver is away and the line must not say otherwise.
    /// </summary>
    public static string PodsLine(string destination, bool held) => held
        ? $"Transport pods fly to {destination}. If your server holds colonies that are away, they wait with your maps. If it does not, they land while you are away."
        : $"Transport pods fly to {destination}. They land while you are away.";

    public static string KindName(LeaveItemKind kind) => kind switch
    {
        LeaveItemKind.Caravan => "caravan",
        LeaveItemKind.Pods => "pods",
        LeaveItemKind.Away => "away",
        _ => "session"
    };

    private static string Food(float days) =>
        days >= EnoughDays ? "enough food" : days.ToString("0.0", CultureInfo.InvariantCulture) + " days of food";
}

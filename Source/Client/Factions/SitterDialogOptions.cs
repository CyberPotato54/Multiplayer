#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// D7: two dialog options hand silver or people away from the colony and are chosen through a synced click on an option of
/// a node tree (the demand of a caravan incident: "Give", the request for the AI core location of a faction: 1500 silver).
/// The game builds both as lambdas inside a method of its own, so the option cannot be named: it is found by the call its
/// lambda makes, once, when the sync handlers are registered. Both clicks (<c>NodeTreeDialogSync.SyncDialogOptionByIndex</c>
/// and <c>PersistentDialog.Click</c>) ask <see cref="Refuses"/> before the option activates, so a refused click changes
/// nothing and leaves the dialog open for the owner. A lambda that is not found logs one error naming it and is recorded in
/// <see cref="SitterGuard.MissingGuards"/>, and the guard then fails closed: a sitter's click on any option of a node tree is
/// refused until the game's lambda is found again (every client runs the same build, so every client refuses alike, and
/// only a command judged to be a sitter's is affected, so an owner loses nothing).
/// </summary>
public static class SitterDialogOptions
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
                                     BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly List<(string Name, MethodBase Lambda)> refused = new();
    private static bool resolved;
    private static bool anyMissing;

    public static void Resolve()
    {
        if (resolved) return;
        resolved = true;

        Find("IncidentWorker_CaravanDemand.ActionGive", typeof(IncidentWorker_CaravanDemand),
            typeof(IncidentWorker_CaravanDemand), "ActionGive");
        Find("FactionDialogMaker.RequestAICoreQuest", typeof(FactionDialogMaker),
            typeof(TradeUtility), nameof(TradeUtility.LaunchThingsOfType));
    }

    // The one method of a type nested in parent (a closure or the lambda holder) that calls callee.Name
    private static void Find(string name, Type parent, Type callee, string calleeName)
    {
        try
        {
            // The lambdas live in a closure type nested in the parent, or in the parent itself when they capture no local
            var found = parent.GetNestedTypes(All | BindingFlags.Public)
                .SelectMany(t => t.GetMethods(All))
                .Concat(parent.GetMethods(All).Where(m => m.Name.StartsWith("<")))
                .Where(m => m.GetMethodBody() != null &&
                            PatchProcessor.ReadMethodBody(m).Any(i =>
                                i.Value is MethodBase c && c.DeclaringType == callee && c.Name == calleeName))
                .ToList();

            if (found.Count == 1)
            {
                refused.Add((name, found[0]));
                return;
            }

            Missing(name, $"{found.Count} lambdas call {callee.Name}.{calleeName}, one was expected");
        }
        catch (Exception e)
        {
            Missing(name, e.Message);
        }
    }

    private static void Missing(string name, string why)
    {
        Log.Error($"Sitter guard {name} is not applied: {why}. A sitter's click on any option of a dialog is refused until it is.");
        anyMissing = true;
        SitterGuard.NoteMissing(name);
    }

    /// <summary>
    /// Whether the option is one a sitter may not choose and the executing command is a sitter's. With an empty sitter table
    /// it returns before it reads the option. When a lambda was not found every option counts, for a sitter.
    /// </summary>
    public static bool Refuses(DiaOption? option)
    {
        if (!SitterGuard.Active) return false;
        if (anyMissing) return SitterGuard.Refuses("Dialog option");
        if (option?.action?.Method is not { } method) return false;

        foreach (var (name, lambda) in refused)
            if (lambda.MetadataToken == method.MetadataToken && lambda.Module == method.Module)
                return SitterGuard.Refuses(name);

        return false;
    }
}

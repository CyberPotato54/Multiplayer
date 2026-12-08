using System.Reflection;
using FluentAssertions;

namespace Tests;

/// <summary>
/// v0.1.3 final check, question b: the dialog option guard fails closed where it still has a hook. The real
/// SitterDialogOptions.cs is compiled with stand-ins and run: when it finds both lambdas it refuses exactly those options,
/// and when a lambda is not found (the game changed) a sitter's click on any option of a node tree is refused, loudly.
/// </summary>
[TestFixture]
public class SitterDialogOptionsTest
{
    private const string StandIns = """
        using System;
        using System.Collections.Generic;

        namespace Verse
        {
            public class DiaOption { public Action action; }
            public static class Log
            {
                public static List<string> errors = new List<string>();
                public static void Error(string text) => errors.Add(text);
            }
        }

        namespace RimWorld
        {
            public static class TradeUtility { public static void LaunchThingsOfType() { } }

            public class IncidentWorker_CaravanDemand
            {
                public static void ActionGive() { }
                public static Verse.DiaOption MakeGive() => new Verse.DiaOption { action = () => ActionGive() };
                public static Verse.DiaOption MakeHaggle() => new Verse.DiaOption { action = () => Console.Write("") };
            }

            public class FactionDialogMaker
            {
                public static Verse.DiaOption MakeAICore() => new Verse.DiaOption { action = () => TradeUtility.LaunchThingsOfType() };
            }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class SitterGuard
            {
                public static bool Active = true;
                public static bool sitting = true;
                public static List<string> refusals = new List<string>();
                public static List<string> missing = new List<string>();
                public static bool Refuses(string what) { if (sitting) refusals.Add(what); return sitting; }
                public static void NoteMissing(string name) => missing.Add(name);
            }
        }
        """;

    // Harmony's PatchProcessor.ReadMethodBody names OpCode, which lives in System.Reflection.Primitives
    private static Assembly CompileWith(string standIns)
    {
        var framework = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        return ClientCompile.CompileText("SitterDialogOptionsUnderTest",
            [File.ReadAllText(ClientSource.File("Factions/SitterDialogOptions.cs"))], standIns,
            Path.Combine(framework, "System.Reflection.Primitives.dll"), Path.Combine(framework, "System.Console.dll"));
    }

    private const string Guard = "Multiplayer.Client.Factions.SitterGuard";

    private static T Get<T>(Assembly a, string type, string field) => (T)a.GetType(type)!.GetField(field)!.GetValue(null)!;

    private static void Set(Assembly a, string type, string field, object? value) => a.GetType(type)!.GetField(field)!.SetValue(null, value);

    private static Assembly Fresh(string standIns)
    {
        var a = CompileWith(standIns);
        a.GetType("Multiplayer.Client.Factions.SitterDialogOptions")!.GetMethod("Resolve")!.Invoke(null, null);
        return a;
    }

    private static object? Option(Assembly a, string type, string method) => a.GetType(type)!.GetMethod(method)!.Invoke(null, null);

    private static bool Refuses(Assembly a, object? option) =>
        (bool)a.GetType("Multiplayer.Client.Factions.SitterDialogOptions")!.GetMethod("Refuses")!.Invoke(null, [option])!;

    [Test]
    public void WhenBothLambdasAreFound_OnlyThoseTwoOptionsAreRefused_ForASitter()
    {
        var a = Fresh(StandIns);

        Get<List<string>>(a, "Verse.Log", "errors").Should().BeEmpty();
        Get<List<string>>(a, Guard, "missing").Should().BeEmpty();
        Refuses(a, Option(a, "RimWorld.IncidentWorker_CaravanDemand", "MakeGive")).Should().BeTrue();
        Refuses(a, Option(a, "RimWorld.FactionDialogMaker", "MakeAICore")).Should().BeTrue();
        Refuses(a, Option(a, "RimWorld.IncidentWorker_CaravanDemand", "MakeHaggle")).Should().BeFalse("any other option stays open");
        Refuses(a, null).Should().BeFalse();
    }

    [Test]
    public void WhenBothLambdasAreFound_ANonSitterIsNeverRefused()
    {
        var a = Fresh(StandIns);
        Set(a, Guard, "sitting", false);

        Refuses(a, Option(a, "RimWorld.IncidentWorker_CaravanDemand", "MakeGive")).Should().BeFalse();
    }

    // the game no longer calls ActionGive from a lambda of the demand
    private static readonly string BrokenStandIns = StandIns.Replace("action = () => ActionGive()", "action = () => Console.Write(\"x\")");

    [Test]
    public void WhenALambdaIsNotFound_ItIsLoudAndRecorded_AndASittersClickOnAnyOptionIsRefused()
    {
        var a = Fresh(BrokenStandIns);

        Get<List<string>>(a, "Verse.Log", "errors").Should().ContainSingle().Which.Should().Contain("IncidentWorker_CaravanDemand.ActionGive");
        Get<List<string>>(a, Guard, "missing").Should().ContainSingle();
        Refuses(a, Option(a, "RimWorld.IncidentWorker_CaravanDemand", "MakeHaggle")).Should().BeTrue("fail closed for a sitter");
        Refuses(a, Option(a, "RimWorld.FactionDialogMaker", "MakeAICore")).Should().BeTrue();
        Refuses(a, null).Should().BeTrue("even an option that cannot be read");
    }

    [Test]
    public void WhenALambdaIsNotFound_ANonSitterIsNotRefused_AndAnEmptyTableReadsNothing()
    {
        var a = Fresh(BrokenStandIns);

        Set(a, Guard, "sitting", false);
        Refuses(a, Option(a, "RimWorld.IncidentWorker_CaravanDemand", "MakeHaggle")).Should().BeFalse("only a sitter's click is refused");

        Set(a, Guard, "sitting", true);
        Set(a, Guard, "Active", false);
        Refuses(a, Option(a, "RimWorld.IncidentWorker_CaravanDemand", "MakeHaggle")).Should().BeFalse("no sitter, nothing to judge");
    }
}

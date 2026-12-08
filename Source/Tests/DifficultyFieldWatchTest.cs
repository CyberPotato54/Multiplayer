using System.Reflection;
using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>An unknown field of the game's Difficulty, or one that holds a shared reference, is reported once and loudly.</summary>
[TestFixture]
public class DifficultyFieldWatchTest
{
    private const string Stubs = """
        using System.Collections.Generic;
        namespace RimWorld
        {
            public class Difficulty
            {
                public float threatScale = 1f;
                public bool classicMortars;
                public int sneaky;
                public List<string> shared = new List<string>();
                public string label;
                private Verse.Def anomalyPlaystyleDef;
                private object minThreatPointsRangeCeilingCurveCached;
                public bool childShamblersAllowed = true;
            }
        }
        namespace Verse
        {
            public class Def { }
            public static class Log
            {
                public static List<string> errors = new List<string>();
                public static void Error(string text) { errors.Add(text); }
            }
        }
        """;

    private static Assembly asm = null!;

    [OneTimeSetUp]
    public void Compile()
    {
        var mscorlib = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "mscorlib.dll");
        asm = ClientCompile.Compile("DifficultyFieldWatchUnderTest", ["Factions/DifficultyFieldWatch.cs"], Stubs,
            typeof(DifficultyRanges).Assembly.Location, mscorlib);
    }

    private static List<string> Errors() => (List<string>)asm.GetType("Verse.Log")!.GetField("errors")!.GetValue(null)!;

    private static void Report() => asm.GetType("Multiplayer.Client.Factions.DifficultyFieldWatch")!.GetMethod("ReportOnce")!.Invoke(null, null);

    [SetUp]
    public void Reset()
    {
        asm.GetType("Multiplayer.Client.Factions.DifficultyFieldWatch")!.GetMethod("Reset")!.Invoke(null, null);
        Errors().Clear();
    }

    [Test]
    public void AnUnknownFieldAndAReferenceTypedFieldAreNamedInOneErrorLine()
    {
        Report();

        Errors().Should().HaveCount(1);
        Errors()[0].Should().Be(ColonyDifficultyTexts.UnknownFields("sneaky, shared, label"));
        Errors()[0].Should().NotContain("threatScale").And.NotContain("anomalyPlaystyleDef");
    }

    [Test]
    public void ItReportsOnlyOnce()
    {
        Report();
        Report();
        Errors().Should().HaveCount(1);
    }
}

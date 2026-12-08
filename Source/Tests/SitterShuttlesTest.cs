using System.Reflection;
using FluentAssertions;

namespace Tests;

/// <summary>
/// v0.1.3 final check M1: a quest shuttle can leave from the tick by itself (leaveImmediatelyWhenSatisfied, the ShipJob_WaitTime
/// timeout, sendAwayIfAllDespawned), so what a sitter loads into it can be gone with no launch command to judge. The real
/// SitterShuttles.cs is compiled with stand-ins and run: a quest shuttle is a transporter that has a CompShuttle which is not
/// the player's own shuttle (CompShuttle.IsPlayerShuttle, Odyssey), and loading into one is refused for a sitter.
/// </summary>
[TestFixture]
public class SitterShuttlesTest
{
    private const string StandIns = """
        using System;
        using System.Collections.Generic;

        namespace Verse
        {
            public class ThingComp { public Thing parent; }
            public class Thing
            {
                public List<ThingComp> comps = new List<ThingComp>();
                public T TryGetComp<T>() where T : ThingComp { foreach (var c in comps) if (c is T t) return t; return null; }
            }
            public struct LocalTargetInfo { public Thing Thing; }
            public class JobDef { }
        }

        namespace Verse.AI { public class Job { public Verse.JobDef def; public Verse.LocalTargetInfo targetA; } }

        namespace RimWorld
        {
            public class CompShuttle : Verse.ThingComp { public bool IsPlayerShuttle { get; set; } }
            public class CompTransporter : Verse.ThingComp { }
            public static class JobDefOf { public static Verse.JobDef EnterTransporter = new Verse.JobDef(); public static Verse.JobDef Wait = new Verse.JobDef(); }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class SitterGuard
            {
                public static bool Active = true;
                public static bool sitting = true;
                public static List<string> refusals = new List<string>();
                public static bool Refuses(string what) { if (sitting) refusals.Add(what); return sitting; }
            }
        }
        """;

    private Assembly asm = null!;
    private const string Guard = "Multiplayer.Client.Factions.SitterGuard";

    [OneTimeSetUp]
    public void Compile() =>
        asm = ClientCompile.Compile("SitterShuttlesUnderTest", ["Factions/SitterShuttles.cs"], StandIns);

    private object New(string type) => Activator.CreateInstance(asm.GetType(type)!)!;

    private void Set(string type, string field, object? value) => asm.GetType(type)!.GetField(field)!.SetValue(null, value);

    private List<string> Refusals => (List<string>)asm.GetType(Guard)!.GetField("refusals")!.GetValue(null)!;

    [SetUp]
    public void Fresh()
    {
        Set(Guard, "Active", true);
        Set(Guard, "sitting", true);
        Refusals.Clear();
    }

    private object Thing(params object[] comps)
    {
        var thing = New("Verse.Thing");
        var list = (System.Collections.IList)thing.GetType().GetField("comps")!.GetValue(thing)!;
        foreach (var c in comps)
        {
            c.GetType().GetField("parent")!.SetValue(c, thing);
            list.Add(c);
        }
        return thing;
    }

    private object Shuttle(bool player)
    {
        var comp = New("RimWorld.CompShuttle");
        comp.GetType().GetProperty("IsPlayerShuttle")!.SetValue(comp, player);
        return Thing(comp, New("RimWorld.CompTransporter"));
    }

    private object Pod() => Thing(New("RimWorld.CompTransporter"));

    private static object TransporterOf(object thing) =>
        ((System.Collections.IList)thing.GetType().GetField("comps")!.GetValue(thing)!).Cast<object>().Single(c => c.GetType().Name == "CompTransporter");

    private object Transporters(params object[] things)
    {
        var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(asm.GetType("RimWorld.CompTransporter")!))!;
        foreach (var t in things) list.Add(TransporterOf(t));
        return list;
    }

    private bool IsQuestShuttle(object? thing) =>
        (bool)asm.GetType("Multiplayer.Client.Factions.SitterShuttles")!.GetMethod("IsQuestShuttle")!.Invoke(null, [thing])!;

    private bool LoadingRefused(object transporters) =>
        (bool)asm.GetType("Multiplayer.Client.Factions.SitterShuttles")!.GetMethod("LoadingRefused")!.Invoke(null, [transporters])!;

    private bool BoardingRefused(object? job) =>
        (bool)asm.GetType("Multiplayer.Client.Factions.SitterShuttles")!.GetMethod("BoardingRefused")!.Invoke(null, [new[] { job }])!;

    private object Job(object? target, string def = "EnterTransporter")
    {
        var job = New("Verse.AI.Job");
        job.GetType().GetField("def")!.SetValue(job, asm.GetType("RimWorld.JobDefOf")!.GetField(def)!.GetValue(null));
        var info = Activator.CreateInstance(asm.GetType("Verse.LocalTargetInfo")!)!;
        info.GetType().GetField("Thing")!.SetValue(info, target);
        job.GetType().GetField("targetA")!.SetValue(job, info);
        return job;
    }

    [Test]
    public void AQuestShuttle_IsATransporterWithAShuttleCompThatIsNotThePlayersOwn()
    {
        IsQuestShuttle(Shuttle(player: false)).Should().BeTrue();
        IsQuestShuttle(Shuttle(player: true)).Should().BeFalse("the player's own shuttle leaves only by its launch, which is judged there");
        IsQuestShuttle(Pod()).Should().BeFalse("transport pods leave only by their launch");
        IsQuestShuttle(null).Should().BeFalse();
    }

    [Test]
    public void ASittersLoading_IntoAQuestShuttle_IsRefused()
    {
        LoadingRefused(Transporters(Shuttle(player: false))).Should().BeTrue();

        Refusals.Should().ContainSingle();
    }

    [Test]
    public void ASittersLoading_IntoPodsOrThePlayersShuttle_IsNotRefused_AndAsksNothing()
    {
        LoadingRefused(Transporters(Pod(), Pod())).Should().BeFalse();
        LoadingRefused(Transporters(Shuttle(player: true))).Should().BeFalse();

        Refusals.Should().BeEmpty();
    }

    [Test]
    public void AGroupWithAQuestShuttleAmongPods_IsRefused()
    {
        LoadingRefused(Transporters(Pod(), Shuttle(player: false))).Should().BeTrue();
    }

    [Test]
    public void ANonSitter_LoadsAQuestShuttle_AndAnEmptyTableReadsNothing()
    {
        Set(Guard, "sitting", false);
        LoadingRefused(Transporters(Shuttle(player: false))).Should().BeFalse();

        Set(Guard, "sitting", true);
        Set(Guard, "Active", false);
        LoadingRefused(null!).Should().BeFalse("with no sitter nothing is read");
    }

    [Test]
    public void ASittersBoardingOrder_ForAQuestShuttle_IsRefused_ButNotForPodsOrOtherJobs()
    {
        BoardingRefused(Job(Shuttle(player: false))).Should().BeTrue();
        BoardingRefused(Job(Pod())).Should().BeFalse();
        BoardingRefused(Job(Shuttle(player: true))).Should().BeFalse();
        BoardingRefused(Job(Shuttle(player: false), def: "Wait")).Should().BeFalse("only the order to enter a transporter loads it");
        BoardingRefused(Job(null)).Should().BeFalse();
        BoardingRefused(null).Should().BeFalse();
    }

    [Test]
    public void TheBoardingPredicate_IsPure_TheFlagOnTheRegistrationJudgesOnce()
    {
        // SyncMethod.Handle asks SitterGuard.Refuses once after the predicate says yes; a predicate that asked too would
        // write the log line and the actor's message twice.
        BoardingRefused(Job(Shuttle(player: false))).Should().BeTrue();

        Refusals.Should().BeEmpty("the predicate only reads; the refusal is judged and shown by the flag");
    }

    [Test]
    public void WithNoSitterInTheTable_TheBoardingPredicateReadsNothing()
    {
        Set(Guard, "Active", false);

        BoardingRefused(Job(Shuttle(player: false))).Should().BeFalse();
    }
}

using System.Reflection;

namespace Tests;

/// <summary>
/// The guard postfixes of Client/Guardrails (design 7.1), compiled with stand-ins for the game and client types they
/// read and run the way Harmony runs them: the postfix gets the original's result by ref and may replace it.
/// </summary>
[TestFixture]
public class GuardrailPatchTest
{
    private static readonly string[] GuardSources =
    [
        "Guardrails/UnsafeActions.cs",
        "Guardrails/GravshipRitualGuard.cs",
        "Guardrails/GravshipPilotGuard.cs",
        "Guardrails/MonoAwakenGizmoGuard.cs",
        "Guardrails/MonoAwakenOptionGuard.cs",
    ];

    private Assembly asm = null!;

    [OneTimeSetUp]
    public void CompileTheGuards() => asm = ClientCompile.Compile("GuardrailsUnderTest", GuardSources, GameStandIns);

    [SetUp]
    public void InTheInterfaceOfAMultiplayerGame() => Probe("Reset");

    [Test]
    public void OutsideTheInterface_NothingChanges()
    {
        Probe("SetInInterface", false);

        Assert.That(Ritual(gravship: true), Is.EqualTo("Launch|enabled|"));
        Assert.That(Pilot(live: true), Is.EqualTo("Pilot gravship|live"));
    }

    [Test]
    public void WithoutASession_OutsideTheInterface_NothingChanges()
    {
        Probe("SetInInterface", false);
        Probe("RemoveSession");

        Assert.That(Ritual(gravship: true), Is.EqualTo("Launch|enabled|"));
        Assert.That(Pilot(live: true), Is.EqualTo("Pilot gravship|live"));
    }

    [Test]
    public void WithTheSettingOn_NothingChanges()
    {
        Probe("SetAllowed", true);

        Assert.That(Ritual(gravship: true), Is.EqualTo("Launch|enabled|"));
        Assert.That(Ritual(gravship: true, vanillaReason: "Needs fuel"), Is.EqualTo("Launch|disabled|Needs fuel"));
        Assert.That(Pilot(live: true), Is.EqualTo("Pilot gravship|live"));
    }

    [Test]
    public void GravshipLaunchRitual_IsDisabledWithTheTooltip()
    {
        Assert.That(Ritual(gravship: true), Is.EqualTo("Launch|disabled|T:GRAV-RITUAL"));
        Assert.That(Ritual(gravship: true, vanillaReason: "Needs fuel"), Is.EqualTo("Launch|disabled|T:GRAV-RITUAL"));
    }

    [Test]
    public void AnotherRitual_IsLeftAlone()
    {
        Assert.That(Ritual(gravship: false), Is.EqualTo("Launch|enabled|"));
        Assert.That(Ritual(gravship: false, vanillaReason: "No room"), Is.EqualTo("Launch|disabled|No room"));
    }

    [Test]
    public void TheSessionsCopy_IsIgnored()
    {
        Probe("SetSessionCopy", true);

        Assert.That(Ritual(gravship: true), Is.EqualTo("Launch|disabled|T:GRAV-RITUAL"));
        Assert.That(Pilot(live: true), Is.EqualTo("Pilot gravship: T:GRAV-PILOT|dead"));
    }

    [Test]
    public void ACancel_LogsTheLine_ShowsTheTooltip_AndReturnsFalse()
    {
        var result = asm.GetType("Multiplayer.Client.Guardrails.UnsafeActions")!
            .GetMethod("Cancel", BindingFlags.Static | BindingFlags.Public)!.Invoke(null, ["GRAV-RITUAL"]);

        Assert.That(result, Is.False);
        Assert.That(Probe("Logged"), Is.EqualTo("Unsafe action GRAV-RITUAL was cancelled: the server does not allow it."));
        Assert.That(Probe("Shown"), Is.EqualTo("T:GRAV-RITUAL|RejectInput|historical=False"));
    }

    [Test]
    public void PilotOption_LosesItsAction_AndNamesTheTooltip()
    {
        Assert.That(Pilot(live: true), Is.EqualTo("Pilot gravship: T:GRAV-PILOT|dead"));
    }

    [Test]
    public void ADeadPilotOption_IsLeftAsItIs()
    {
        var options = Probe("PilotOptions", false)!;
        var args = new[] { options };
        Postfix("GravshipPilotGuard").Invoke(null, args);

        Assert.That(Probe("SameItems", options, args[0]), Is.True);
        Assert.That(Probe("DescribeOptions", args[0]), Is.EqualTo("Cannot choose navigator: Broken down|dead"));
    }

    // ---- MONO-AWAKEN ----

    private const string BaseGizmo = "Base|enabled|";
    private const string ToggleGizmo = "Toggle|enabled|";
    private const string DevGizmo = "DEV: Activate|enabled|";

    [Test]
    public void MonolithActivate_TowardVoidAwakening_IsDisabledWithTheTooltip()
    {
        Probe("SetNext", "VoidAwakened");

        Assert.That(MonolithGizmos(),
            Is.EqualTo($"{BaseGizmo};Activate...|disabled|T:MONO-AWAKEN;{ToggleGizmo};{DevGizmo}"));
    }

    [Test]
    public void MonolithActivate_AlreadyDisabledByVanilla_KeepsVanillasReason()
    {
        Probe("SetNext", "VoidAwakened");

        Assert.That(MonolithGizmos(vanillaReason: "needs 12 entities"),
            Is.EqualTo($"{BaseGizmo};Activate...|disabled|needs 12 entities;{ToggleGizmo};{DevGizmo}"));
    }

    [Test]
    public void MonolithActivate_BelowVoidAwakening_IsLeftAlone()
    {
        Probe("SetNext", "Waking");

        Assert.That(MonolithGizmos(), Is.EqualTo($"{BaseGizmo};Activate...|enabled|;{ToggleGizmo};{DevGizmo}"));
        Assert.That(MonolithOptions(), Is.EqualTo("Base option|dead;Activate the void monolith|live;Other|live"));
    }

    [Test]
    public void NoNextLevel_IsLeftAlone()
    {
        Probe("SetNext", "none");

        Assert.That(MonolithGizmos(), Is.EqualTo($"{BaseGizmo};Activate...|enabled|;{ToggleGizmo};{DevGizmo}"));
        Assert.That(MonolithOptions(), Is.EqualTo("Base option|dead;Activate the void monolith|live;Other|live"));
    }

    [Test]
    public void MonolithActivateOption_TowardVoidAwakening_LosesItsAction()
    {
        Probe("SetNext", "VoidAwakened");

        Assert.That(MonolithOptions(),
            Is.EqualTo("Base option|dead;Activate the void monolith: T:MONO-AWAKEN|dead;Other|live"));
    }

    // A248 (L6 review Minor 1): vanilla's FloatMenuOption.Label setter trims the end, so an option text that a
    // translation ends with a space reaches the menu trimmed. The guard trims its own label too and still greys it out.
    [Test]
    public void MonolithActivateOption_WithATrailingSpaceInTheTranslation_StillLosesItsAction()
    {
        Probe("SetNext", "VoidAwakened");
        Probe("SetActivateText", "activate the {0} ");

        Assert.That(MonolithOptions(),
            Is.EqualTo("Base option|dead;Activate the void monolith: T:MONO-AWAKEN|dead;Other|live"));
    }

    [Test]
    public void MonolithOtherGizmosAndOptions_AreLeftAlone()
    {
        Probe("SetNext", "VoidAwakened");

        // A Command_Toggle with the same icon, a gizmo with another icon, "DEV: Activate" without an icon, a dead
        // option and a live option with another label: only the Activate command and option change.
        var gizmos = MonolithGizmos().Split(';');
        Assert.That(gizmos, Has.Length.EqualTo(4));
        Assert.That(new[] { gizmos[0], gizmos[2], gizmos[3] }, Is.EqualTo(new[] { BaseGizmo, ToggleGizmo, DevGizmo }));
        var options = MonolithOptions().Split(';');
        Assert.That(new[] { options[0], options[2] }, Is.EqualTo(new[] { "Base option|dead", "Other|live" }));
    }

    [Test]
    public void MonolithGuards_OutsideTheInterfaceOrWithTheSettingOn_NothingChanges()
    {
        Probe("SetNext", "VoidAwakened");
        Probe("SetInInterface", false);
        Assert.That(MonolithGizmos(), Is.EqualTo($"{BaseGizmo};Activate...|enabled|;{ToggleGizmo};{DevGizmo}"));
        Assert.That(MonolithOptions(), Is.EqualTo("Base option|dead;Activate the void monolith|live;Other|live"));

        Probe("SetInInterface", true);
        Probe("SetAllowed", true);
        Assert.That(MonolithGizmos(), Is.EqualTo($"{BaseGizmo};Activate...|enabled|;{ToggleGizmo};{DevGizmo}"));
        Assert.That(MonolithOptions(), Is.EqualTo("Base option|dead;Activate the void monolith|live;Other|live"));
    }

    [TestCase("Guardrails/MonoAwakenGizmoGuard.cs", "MonoAwakenGizmoGuard")]
    [TestCase("Guardrails/MonoAwakenOptionGuard.cs", "MonoAwakenOptionGuard")]
    public void MonolithGuards_RunLast(string file, string type)
    {
        var guard = ClientSource.Root(file).DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == type);
        var attributes = guard.AttributeLists.SelectMany(l => l.Attributes).Select(a => a.ToString()).ToList();

        Assert.That(attributes, Does.Contain("HarmonyPriority(Priority.Last)"));
    }

    // ---- Driving the compiled guards ----

    private string MonolithGizmos(string? vanillaReason = null)
    {
        var monolith = Probe("NewMonolith");
        var args = new[] { monolith, Probe("MonolithGizmos", monolith, vanillaReason) };
        Postfix("MonoAwakenGizmoGuard").Invoke(null, args);
        return (string)Probe("DescribeGizmos", args[1])!;
    }

    private string MonolithOptions()
    {
        var monolith = Probe("NewMonolith");
        var args = new[] { monolith, Probe("MonolithOptions", monolith) };
        Postfix("MonoAwakenOptionGuard").Invoke(null, args);
        return (string)Probe("DescribeOptions", args[1])!;
    }

    private string Ritual(bool gravship, string? vanillaReason = null)
    {
        var ritual = Probe("NewRitual", gravship);
        var args = new[] { ritual, Probe("RitualGizmos", vanillaReason) };
        Postfix("GravshipRitualGuard").Invoke(null, args);
        return (string)Probe("DescribeGizmos", args[1])!;
    }

    private string Pilot(bool live)
    {
        var args = new[] { Probe("PilotOptions", live) };
        Postfix("GravshipPilotGuard").Invoke(null, args);
        return (string)Probe("DescribeOptions", args[0])!;
    }

    private MethodInfo Postfix(string guard) =>
        asm.GetType("Multiplayer.Client.Guardrails." + guard)!
            .GetMethod("Postfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

    private object? Probe(string method, params object?[] args) =>
        asm.GetType("Probe.Game")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

    // Stand-ins for the game and client types the guards read, with the members they use, and a probe. Gizmo.Disable,
    // Disabled and disabledReason are vanilla's (Verse/Gizmo.cs:19-29, :87-91); FloatMenuOption.Label trims the end as
    // vanilla's setter does (Verse/FloatMenuOption.cs:105-118). The table stand-in returns "T:" + id.
    private const string GameStandIns =
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace Verse
        {
            public static class Log
            {
                public static string Last;
                public static void Message(string text) => Last = text;
            }

            public class MessageTypeDef { public string defName; }

            public static class Messages
            {
                public static string Last;
                public static void Message(string text, MessageTypeDef def, bool historical = true) =>
                    Last = text + "|" + def.defName + "|historical=" + historical;
            }

            public class Texture { }
            public class Texture2D : Texture { }

            public abstract class Gizmo
            {
                protected bool disabled;
                public string disabledReason;
                public virtual bool Disabled { get => disabled; set => disabled = value; }
                public void Disable(string reason = null) { disabled = true; disabledReason = reason; }
            }

            public class Command : Gizmo
            {
                public string defaultLabel;
                public Texture icon;
            }

            public class Command_Action : Command
            {
                public Action action;
            }

            public class Command_Toggle : Command { }

            public static class Find
            {
                public static RimWorld.GameComponent_Anomaly Anomaly;
            }

            public static class TextStandIns
            {
                public static string CapitalizeFirst(this string s) =>
                    string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

                public static string Formatted(this string s, object arg) => string.Format(s, arg);
            }

            public class FloatMenuOption
            {
                private string labelInt;
                public Action action;
                public string Label { get => labelInt; set => labelInt = value.TrimEnd(); }
                public FloatMenuOption(string label, Action action) { Label = label; this.action = action; }
            }
        }

        namespace RimWorld
        {
            using Verse;

            public static class MessageTypeDefOf
            {
                public static MessageTypeDef RejectInput = new MessageTypeDef { defName = "RejectInput" };
            }

            public class Precept_Ritual
            {
                public IEnumerable<Gizmo> GetGizmoFor(int target) => Enumerable.Empty<Gizmo>();
            }

            public class Precept_GravshipLaunch : Precept_Ritual { }

            public class CompPilotConsole
            {
                public IEnumerable<FloatMenuOption> CompFloatMenuOptions(object selPawn) => Enumerable.Empty<FloatMenuOption>();
            }

            public class MonolithLevelDef
            {
                public string defName;
                public string activateGizmoText;
                public string activateFloatMenuText;
            }

            public static class MonolithLevelDefOf
            {
                public static MonolithLevelDef VoidAwakened;
            }

            public class GameComponent_Anomaly
            {
                public MonolithLevelDef LevelDef;
                public MonolithLevelDef NextLevelDef;
            }

            // Vanilla's UIIcon returns one cached texture per level (Building_VoidMonolith.cs:125-134).
            public class Building_VoidMonolith
            {
                public string Label = "void monolith";
                public Texture2D UIIcon { get; } = new Texture2D();
                public IEnumerable<Gizmo> GetGizmos() => Enumerable.Empty<Gizmo>();
                public IEnumerable<FloatMenuOption> GetFloatMenuOptions(object selPawn) => Enumerable.Empty<FloatMenuOption>();
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static bool InInterface;
                public static MultiplayerSession session;
                public static MultiplayerGameComp GameComp;
            }

            public class MultiplayerGameComp
            {
                public bool unsafeActionsAllowed;
            }

            public class MultiplayerSession
            {
                public bool allowUnsafeActions;
            }
        }

        namespace Multiplayer.Common
        {
            public static class UnsafeActionTable
            {
                public static string TooltipOf(string id) => "T:" + id;
            }
        }

        namespace Probe
        {
            using Verse;
            using RimWorld;
            using MP = global::Multiplayer.Client.Multiplayer;

            public static class Game
            {
                private static readonly MonolithLevelDef Waking = new MonolithLevelDef
                {
                    defName = "Waking", activateGizmoText = "activate", activateFloatMenuText = "activate the {0}"
                };

                private static readonly MonolithLevelDef Embraced = new MonolithLevelDef { defName = "Embraced" };
                private static readonly MonolithLevelDef Awakened = new MonolithLevelDef { defName = "VoidAwakened" };

                public static void Reset()
                {
                    MP.InInterface = true;
                    MP.session = new global::Multiplayer.Client.MultiplayerSession();
                    MP.GameComp = new global::Multiplayer.Client.MultiplayerGameComp();
                    Log.Last = null;
                    Messages.Last = null;
                    Waking.activateFloatMenuText = "activate the {0}";
                    Find.Anomaly = new GameComponent_Anomaly { LevelDef = Waking };
                    MonolithLevelDefOf.VoidAwakened = Awakened;
                }

                // "VoidAwakened": the next level is void awakening. "Waking": another level is next. "none": no next
                // level and no VoidAwakened def, as without the Anomaly DLC.
                public static void SetNext(string next)
                {
                    Find.Anomaly.NextLevelDef = next switch
                    {
                        "VoidAwakened" => Awakened,
                        "Waking" => Embraced,
                        _ => null,
                    };
                    MonolithLevelDefOf.VoidAwakened = next == "none" ? null : Awakened;
                }

                // The level's translated option text, as a translation may give it (A248: a trailing space).
                public static void SetActivateText(string text) => Waking.activateFloatMenuText = text;

                public static Building_VoidMonolith NewMonolith() => new Building_VoidMonolith();

                // Vanilla's order (Building_VoidMonolith.cs:634-695): base and quest gizmos, Activate, dev gizmos. The
                // toggle carries the Activate icon to show that the type is part of the rule.
                public static IEnumerable<Gizmo> MonolithGizmos(Building_VoidMonolith monolith, string vanillaReason)
                {
                    var activate = new Command_Action
                    {
                        defaultLabel = Find.Anomaly.LevelDef.activateGizmoText.CapitalizeFirst() + "...",
                        icon = monolith.UIIcon,
                        action = () => { },
                    };
                    if (vanillaReason != null) activate.Disable(vanillaReason);
                    return Yield<Gizmo>(
                        new Command_Action { defaultLabel = "Base", icon = new Texture2D(), action = () => { } },
                        activate,
                        new Command_Toggle { defaultLabel = "Toggle", icon = monolith.UIIcon },
                        new Command_Action { defaultLabel = "DEV: Activate", action = () => { } });
                }

                public static IEnumerable<FloatMenuOption> MonolithOptions(Building_VoidMonolith monolith) =>
                    Yield(
                        new FloatMenuOption("Base option", null),
                        new FloatMenuOption(Find.Anomaly.LevelDef.activateFloatMenuText.Formatted(monolith.Label).CapitalizeFirst(),
                            () => { }),
                        new FloatMenuOption("Other", () => { }));

                public static void SetInInterface(bool value) => MP.InInterface = value;
                public static void SetAllowed(bool value) => MP.GameComp.unsafeActionsAllowed = value;
                public static void SetSessionCopy(bool value) => MP.session.allowUnsafeActions = value;
                public static string Logged() => Log.Last;
                public static string Shown() => Messages.Last;
                public static void RemoveSession() => MP.session = null;

                public static Precept_Ritual NewRitual(bool gravship) =>
                    gravship ? new Precept_GravshipLaunch() : new Precept_Ritual();

                public static IEnumerable<Gizmo> RitualGizmos(string vanillaReason)
                {
                    var command = new Command_Action { defaultLabel = "Launch", action = () => { } };
                    if (vanillaReason != null) command.Disable(vanillaReason);
                    return Yield(command);
                }

                // An iterator, as the game's methods are: the guard must not need a list.
                private static IEnumerable<T> Yield<T>(params T[] items)
                {
                    foreach (var item in items) yield return item;
                }

                public static string DescribeGizmos(IEnumerable<Gizmo> gizmos) =>
                    string.Join(";", gizmos.Select(g =>
                        ((Command)g).defaultLabel + "|" + (g.Disabled ? "disabled" : "enabled") + "|" + g.disabledReason));

                public static IEnumerable<FloatMenuOption> PilotOptions(bool live) =>
                    live
                        ? Yield(new FloatMenuOption("Pilot gravship", () => { }))
                        : Yield(new FloatMenuOption("Cannot choose navigator: Broken down", null));

                public static string DescribeOptions(IEnumerable<FloatMenuOption> options) =>
                    string.Join(";", options.Select(o => o.Label + "|" + (o.action != null ? "live" : "dead")));

                // The options are made once per PilotOptions call, so every pass yields the same objects.
                public static bool SameItems(IEnumerable<FloatMenuOption> before, IEnumerable<FloatMenuOption> after) =>
                    ReferenceEquals(before, after) || before.SequenceEqual(after);
            }
        }
        """;
}

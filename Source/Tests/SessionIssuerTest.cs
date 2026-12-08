using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// v0.1.2: synced session commands only act for the session's owner faction (Persistent/SessionIssuer.cs). The client
/// cannot be referenced from this project, so the fixture compiles SessionIssuer.cs and MpTransferableReference.cs with
/// small stand-ins. <see cref="IssuerArea"/> compiles the real members of one session class the same way for the
/// area fixtures.
/// </summary>
[TestFixture]
public class SessionIssuerTest
{
    private Assembly asm = null!;

    [OneTimeSetUp]
    public void CompileTheHelper() =>
        asm = ClientCompile.Compile("SessionIssuerUnderTest",
            ["Persistent/SessionIssuer.cs", "Persistent/MpTransferableReference.cs"],
            IssuerArea.StandIns("") + """
                namespace Probe
                {
                    public class OwnedSession : global::Multiplayer.API.Session,
                        global::Multiplayer.Client.Persistent.IIssuerOwnedSession, global::Multiplayer.API.ISessionWithTransferables
                    {
                        public RimWorld.Faction owner;
                        public RimWorld.Faction IssuerOwner => owner;
                    }

                    public class PlainSession : global::Multiplayer.API.Session, global::Multiplayer.API.ISessionWithTransferables { }

                    public static class Sender
                    {
                        public static RimWorld.Faction Executing() =>
                            global::Multiplayer.Client.Persistent.SessionIssuer.ExecutingFaction;
                    }

                    public static class Refs
                    {
                        public static object To(global::Multiplayer.API.ISessionWithTransferables session) =>
                            new global::Multiplayer.Client.Persistent.MpTransferableReference(session, new RimWorld.Transferable());
                    }
                }
                """);

    [SetUp]
    public void Fresh() => IssuerArea.Reset(asm);

    private object Owned(object? owner)
    {
        var session = Activator.CreateInstance(asm.GetType("Probe.OwnedSession")!)!;
        session.GetType().GetField("owner")!.SetValue(session, owner);
        session.GetType().GetField("SessionId")!.SetValue(session, 7);
        return session;
    }

    private bool Allows(object session) => (bool)IssuerArea.Static(asm, IssuerArea.Helper, "Allows", session)!;

    [Test]
    public void TheOwnersCommand_Passes()
    {
        IssuerArea.Multifaction(asm, IssuerArea.A(asm));

        Assert.That(Allows(Owned(IssuerArea.A(asm))), Is.True);
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    [Test]
    public void AnotherFactionsCommand_IsRefusedAndLogsOnce()
    {
        IssuerArea.Multifaction(asm, IssuerArea.B(asm));

        Assert.That(Allows(Owned(IssuerArea.A(asm))), Is.False);
        var warnings = IssuerArea.Warnings(asm);
        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(warnings[0], Is.EqualTo("OwnedSession 7: refused a command from faction 12, the owner's faction is 11."));
    }

    [Test]
    public void ASessionWithoutAnOwner_RefusesEveryFactionInMultifaction()
    {
        IssuerArea.Multifaction(asm, IssuerArea.A(asm));

        Assert.That(Allows(Owned(null)), Is.False);
        Assert.That(IssuerArea.Warnings(asm), Has.Count.EqualTo(1));
    }

    [Test]
    public void WithoutMultifaction_EveryCommandPasses()
    {
        IssuerArea.SetIssuer(asm, IssuerArea.B(asm));

        Assert.That(Allows(Owned(IssuerArea.A(asm))), Is.True);
        Assert.That(Allows(Owned(null)), Is.True);
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    // ExecutingFaction is the faction the owner checks judge by: the command's own id, not Faction.OfPlayer
    [Test]
    public void ExecutingFaction_IsTheCommandsFactionAndNeverTheAmbientOne()
    {
        Assert.That(IssuerArea.Static(asm, "Probe.Sender", "Executing"), Is.Null, "no command executing");

        IssuerArea.SetIssuer(asm, IssuerArea.B(asm));
        Assert.That(IssuerArea.Static(asm, "Probe.Sender", "Executing"), Is.SameAs(IssuerArea.B(asm)), "OfPlayer is A here");

        IssuerArea.SetExecuting(asm, 99, IssuerArea.A(asm));
        Assert.That(IssuerArea.Static(asm, "Probe.Sender", "Executing"), Is.Null, "an id that names no faction");
    }

    [Test]
    public void WithoutAClient_EveryCommandPasses()
    {
        IssuerArea.Multifaction(asm, IssuerArea.B(asm));
        IssuerArea.SetClient(asm, null);

        Assert.That(Allows(Owned(IssuerArea.A(asm))), Is.True);
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    // The command's faction id is what counts. Faction.OfPlayer is set to a faction that would pass, so these fail if the
    // check reads the ambient faction. -1 is ScheduledCommand.NoFaction, 99 names no faction, 13 is a raider faction.
    [TestCase(-1, "no faction")]
    [TestCase(99, "an unknown id")]
    [TestCase(13, "a non-player faction")]
    public void ACommandWithoutAPlayerFaction_IsRefusedEvenWhenTheAmbientFactionIsTheOwner(int id, string why)
    {
        IssuerArea.Static(asm, "Probe.Issuer", "SetMultifaction", true);
        IssuerArea.SetExecuting(asm, id, IssuerArea.A(asm));

        Assert.That(Allows(Owned(IssuerArea.A(asm))), Is.False, why);
        var warnings = IssuerArea.Warnings(asm);
        Assert.That(warnings, Has.Count.EqualTo(1), why);
        Assert.That(warnings[0], Is.EqualTo($"OwnedSession 7: refused a command from faction {id}, the owner's faction is 11."));
    }

    [Test]
    public void ANonPlayerFaction_IsRefusedEvenAsTheOwner()
    {
        IssuerArea.Static(asm, "Probe.Issuer", "SetMultifaction", true);
        IssuerArea.SetExecuting(asm, 13, IssuerArea.Raiders(asm));

        Assert.That(Allows(Owned(IssuerArea.Raiders(asm))), Is.False);
        Assert.That(IssuerArea.Warnings(asm), Has.Count.EqualTo(1));
    }

    [Test]
    public void TheOwnersCommand_PassesWhenTheAmbientFactionIsAnother()
    {
        IssuerArea.Static(asm, "Probe.Issuer", "SetMultifaction", true);
        IssuerArea.SetExecuting(asm, 11, IssuerArea.B(asm));

        Assert.That(Allows(Owned(IssuerArea.A(asm))), Is.True);
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    [Test]
    public void WhileNoCommandExecutes_TheCheckPasses()
    {
        IssuerArea.Static(asm, "Probe.Issuer", "SetMultifaction", true);
        IssuerArea.SetTicking(asm, IssuerArea.B(asm));

        Assert.That(Allows(Owned(IssuerArea.A(asm))), Is.True);
        Assert.That(Allows(Owned(null)), Is.True);
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    [Test]
    public void ANestedCommand_PutsTheOuterFactionBack()
    {
        object? Executing() => asm.GetType(IssuerArea.Helper)!.GetField("executingFactionId")!.GetValue(null);

        var outer = IssuerArea.Static(asm, IssuerArea.Helper, "EnterCommand", 11);
        var inner = IssuerArea.Static(asm, IssuerArea.Helper, "EnterCommand", 12);
        Assert.That(Executing(), Is.EqualTo(12));
        IssuerArea.Static(asm, IssuerArea.Helper, "LeaveCommand", inner);
        Assert.That(Executing(), Is.EqualTo(11));
        IssuerArea.Static(asm, IssuerArea.Helper, "LeaveCommand", outer);
        Assert.That(Executing(), Is.Null);
    }

    // The executing player id (D7) is entered and left like the faction id, so a nested command restores the outer author
    [Test]
    public void ANestedCommand_PutsTheOuterPlayerBack()
    {
        object? Executing() => asm.GetType(IssuerArea.Helper)!.GetField("executingPlayerId")!.GetValue(null);

        var outer = IssuerArea.Static(asm, IssuerArea.Helper, "EnterPlayer", 3);
        var inner = IssuerArea.Static(asm, IssuerArea.Helper, "EnterPlayer", 8);
        Assert.That(Executing(), Is.EqualTo(8));
        IssuerArea.Static(asm, IssuerArea.Helper, "LeavePlayer", inner);
        Assert.That(Executing(), Is.EqualTo(3));
        IssuerArea.Static(asm, IssuerArea.Helper, "LeavePlayer", outer);
        Assert.That(Executing(), Is.Null);
    }

    [Test]
    public void ThePlayerIdAndTheFactionId_AreIndependent_SoOneLeaveDoesNotClearTheOther()
    {
        object? Faction() => asm.GetType(IssuerArea.Helper)!.GetField("executingFactionId")!.GetValue(null);
        object? Player() => asm.GetType(IssuerArea.Helper)!.GetField("executingPlayerId")!.GetValue(null);

        var f = IssuerArea.Static(asm, IssuerArea.Helper, "EnterCommand", 11);
        var p = IssuerArea.Static(asm, IssuerArea.Helper, "EnterPlayer", 4);
        IssuerArea.Static(asm, IssuerArea.Helper, "LeavePlayer", p);
        Assert.That(Faction(), Is.EqualTo(11));
        Assert.That(Player(), Is.Null);
        IssuerArea.Static(asm, IssuerArea.Helper, "LeaveCommand", f);
        Assert.That(Faction(), Is.Null);
    }

    // ---- The synced transferable count (SyncFields.SyncTradeableCount) ----

    private bool RefusesCount(object session)
    {
        var reference = IssuerArea.Static(asm, "Probe.Refs", "To", session)!;
        return (bool)IssuerArea.Static(asm, "Multiplayer.Client.Persistent.MpTransferableReference", "RefusesCountChange",
            reference, 3)!;
    }

    [Test]
    public void ACountChange_ForAnOwnedSession_OnlyPassesForTheOwner()
    {
        IssuerArea.Multifaction(asm, IssuerArea.A(asm));
        Assert.That(RefusesCount(Owned(IssuerArea.A(asm))), Is.False);
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);

        IssuerArea.SetIssuer(asm, IssuerArea.B(asm));
        Assert.That(RefusesCount(Owned(IssuerArea.A(asm))), Is.True);
        Assert.That(IssuerArea.Warnings(asm), Has.Count.EqualTo(1));
    }

    [Test]
    public void ACountChange_ForASessionWithoutAnOwnerType_PassesForEveryone()
    {
        IssuerArea.Multifaction(asm, IssuerArea.B(asm));

        Assert.That(RefusesCount(Activator.CreateInstance(asm.GetType("Probe.PlainSession")!)!), Is.False);
        Assert.That(IssuerArea.Warnings(asm), Is.Empty);
    }

    [Test]
    public void ACountChange_WithoutMultifaction_Passes()
    {
        IssuerArea.SetIssuer(asm, IssuerArea.B(asm));

        Assert.That(RefusesCount(Owned(IssuerArea.A(asm))), Is.False);
    }

    // ---- Wiring ----

    [Test]
    public void TheTransferableCount_HasTheOwnerCheckAsItsCancel()
    {
        var init = ClientSource.Method("Syncing/Game/SyncFields.cs", "SyncFields", "Init");
        var registration = init.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Single(a => a.Left.ToString() == "SyncTradeableCount");
        Assert.That(IssuerArea.Squash(registration.Right.ToString()),
            Does.Contain(".CancelIf(MpTransferableReference.RefusesCountChange)"));
    }

    // Every session class with synced transferables is owned or listed here with its reason. A later v0.1.2 task removes its
    // entry when it declares the owner, so a class cannot stay open by omission.
    private static readonly Dictionary<string, string> OpenTransferables = new()
    {
        ["MapPortalSession"] = "its window is open to every player; left out by ruling",
    };

    [Test]
    public void EverySessionWithTransferables_IsOwnedOrListedWithAReason()
    {
        var clientDir = Path.GetDirectoryName(Path.GetDirectoryName(ClientSource.File("Persistent/SessionIssuer.cs")))!;
        var owned = new List<string>();
        var open = new List<string>();
        foreach (var file in Directory.EnumerateFiles(clientDir, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(clientDir, file).Replace('\\', '/');
            if (relative.StartsWith("obj/") || relative.StartsWith("bin/")) continue;
            var root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
            foreach (var type in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                var bases = type.BaseList?.Types.Select(t => t.ToString()).ToList() ?? [];
                if (!bases.Contains("ISessionWithTransferables")) continue;
                (bases.Contains("IIssuerOwnedSession") ? owned : open).Add(type.Identifier.Text);
            }
        }

        Assert.That(open, Is.EquivalentTo(OpenTransferables.Keys), "open sessions are exactly the listed ones; owned: " + string.Join(",", owned));
        Assert.That(owned, Does.Contain("CaravanFormingSession"));
        Assert.That(OpenTransferables.Values, Has.All.Not.Empty);
    }

    // The previous id is taken before the try and the command's id is entered as the first statement inside it, so the
    // finally restores it even when the setup between the two (PreContext, the faction push, the player data lookup)
    // throws. The handler (SyncUtil.HandleCmd) runs the sync field's cancel and a synced method's cancel, so they read
    // the command's own id.
    [TestCase("AsyncTime/AsyncTimeComp.cs", "AsyncTimeComp")]
    [TestCase("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp")]
    public void ExecuteCmd_RecordsTheCommandsFactionAroundTheHandler(string file, string cls)
    {
        var method = ClientSource.Method(file, cls, "ExecuteCmd");
        var statements = method.Body!.Statements.Select(s => IssuerArea.Squash(s.ToString())).ToList();
        var tryStatement = method.Body.Statements.OfType<TryStatementSyntax>().Single();
        var capture = statements.FindIndex(s => s == "varpreviousIssuer=SessionIssuer.executingFactionId;");
        Assert.That(capture, Is.GreaterThan(0));
        Assert.That(statements.FindIndex(s => s.StartsWith("try{")), Is.GreaterThan(capture));
        Assert.That(statements.Where(s => !s.StartsWith("try{") && s.Contains("SessionIssuer.EnterCommand")), Is.Empty,
            "the enter is inside the try, not before it");
        Assert.That(IssuerArea.Squash(tryStatement.Block.Statements[0].ToString()),
            Is.EqualTo("SessionIssuer.EnterCommand(cmd.factionId);"));
        Assert.That(IssuerArea.Squash(tryStatement.Finally!.ToString()), Does.Contain("SessionIssuer.LeaveCommand(previousIssuer);"));
        Assert.That(IssuerArea.Squash(tryStatement.Block.ToString()), Does.Contain("SyncUtil.HandleCmd(data)"));
    }

    // EntryPointsTouching sees synced methods and registrations only. A session is also opened inside a command by a
    // constructor patch (vanilla's dialog constructor runs inside a synced method, for example Command_LoadToTransporter.ProcessInput).
    // The patches that open a session in a command are listed here with the guard each one needs, so a new one cannot be
    // added unseen: a new entry fails this test until it is checked or listed with a reason.
    [Test]
    public void ConstructorPatchesThatOpenASessionInACommand_AreExactlyTheKnownOnes()
    {
        var clientDir = Path.GetDirectoryName(Path.GetDirectoryName(ClientSource.File("Persistent/SessionIssuer.cs")))!;
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(clientDir, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(clientDir, file).Replace('\\', '/');
            if (relative.StartsWith("obj/") || relative.StartsWith("bin/")) continue;
            var root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
            foreach (var cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                var text = cls.ToString();
                if (text.Contains("MethodType.Constructor") && text.Contains("ExecutingCmds") &&
                    System.Text.RegularExpressions.Regex.IsMatch(text, @"Create\w*Session|TryCreate|AddSession"))
                    found.Add($"{relative}: {cls.Identifier.Text}");
            }
        }

        Assert.That(found, Is.EquivalentTo(new[]
        {
            // owner check on the sender (StartFormingCaravan, CaravanFormingMapRule)
            "Persistent/CaravanFormingPatches.cs: DialogFormCaravanCtorPatch",
            // v0.1.2: TransporterLoadingOpenRule on the pods the command names
            "Persistent/TransporterLoadingPatches.cs: DialogLoadTransportersCtorPatch",
            // v0.1.2: the negotiator must be of the sender's faction (MayOpenFor)
            "Persistent/Trading.cs: DialogTradeCtorPatch",
        }));
    }

    [Test]
    public void SyncFieldHandle_ChecksTheCancelBeforeItAppliesTheValue()
    {
        var handle = ClientSource.Method("Syncing/Handler/SyncField.cs", "SyncField", "Handle");
        var statements = handle.Body!.Statements.Select(s => IssuerArea.Squash(s.ToString())).ToList();

        var cancel = statements.FindIndex(s => s == "if(cancelIf!=null&&cancelIf(target,value))return;");
        var pre = statements.FindIndex(s => s == "preApply?.Invoke(target,value);");
        var set = statements.FindIndex(s => s.StartsWith("MpReflection.SetValue("));
        Assert.That(cancel, Is.GreaterThan(0), string.Join("\n", statements));
        Assert.That(pre, Is.GreaterThan(cancel));
        Assert.That(set, Is.GreaterThan(pre));
    }
}

/// <summary>
/// Shared stand-ins and drivers for the session owner checks. <see cref="Compile"/> builds a stub of one session class
/// out of its real members (taken from the client source without their attributes) plus the fields they use, and
/// compiles it with SessionIssuer.cs, so a test runs the client's own check and body.
/// </summary>
internal static class IssuerArea
{
    public const string Helper = "Multiplayer.Client.Persistent.SessionIssuer";

    // Extra stand-ins go after the common ones, in their own namespaces.
    public static string StandIns(string extra) =>
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace Multiplayer.API
        {
            public abstract class Session
            {
                public int SessionId;
                public virtual Verse.Map Map => null;
            }

            public interface ISessionWithTransferables { }

            [AttributeUsage(AttributeTargets.Method)]
            public class SyncMethodAttribute : Attribute { public bool debugOnly; }
        }

        namespace Verse
        {
            public partial class Map { }

            public static class Find
            {
                public static RimWorld.FactionManager FactionManager = new RimWorld.FactionManager();
            }

            public static class Log
            {
                public static List<string> warnings = new List<string>();
                public static void Warning(string text) => warnings.Add(text);
            }
        }

        namespace RimWorld
        {
            public class Faction
            {
                public int loadID;
                public bool isPlayer = true;
                public bool IsPlayer => isPlayer;
                public static Faction ofPlayer;
                public static Faction OfPlayer => ofPlayer;
            }

            public class FactionManager
            {
                public List<Faction> AllFactionsListForReading = new List<Faction>();
            }

            public class Transferable
            {
                public int CountToTransfer { get; set; }
            }
        }

        namespace RimWorld.Planet
        {
            public class Caravan { public RimWorld.Faction Faction; }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client = new object();
                public static MultiplayerGame game = new MultiplayerGame();
            }

            public class MultiplayerGame { public MultiplayerGameComp gameComp = new MultiplayerGameComp(); }

            public class MultiplayerGameComp { public bool multifaction; }
        }

        namespace Probe
        {
            using Mp = global::Multiplayer.Client.Multiplayer;

            public static class Issuer
            {
                public static RimWorld.Faction A = new RimWorld.Faction { loadID = 11 };
                public static RimWorld.Faction B = new RimWorld.Faction { loadID = 12 };
                public static RimWorld.Faction Raiders = new RimWorld.Faction { loadID = 13, isPlayer = false };

                public static void Reset()
                {
                    Mp.Client = new object();
                    Mp.game = new global::Multiplayer.Client.MultiplayerGame();
                    RimWorld.Faction.ofPlayer = A;
                    Verse.Find.FactionManager = new RimWorld.FactionManager();
                    Verse.Find.FactionManager.AllFactionsListForReading.AddRange(new[] { A, B, Raiders });
                    global::Multiplayer.Client.Persistent.SessionIssuer.executingFactionId = null;
                    Verse.Log.warnings.Clear();
                }

                public static void SetClient(object client) => Mp.Client = client;
                public static void SetMultifaction(bool on) => Mp.game.gameComp.multifaction = on;

                // A command from this faction is executing. Faction.OfPlayer is set to the other player faction, so a
                // check that read the ambient faction instead of the command's would get every answer wrong.
                public static void SetIssuer(RimWorld.Faction faction) => SetExecuting(faction.loadID, faction == A ? B : A);

                // A command with this raw faction id is executing, whatever the ambient faction is
                public static void SetExecuting(int factionId, RimWorld.Faction ambient)
                {
                    global::Multiplayer.Client.Persistent.SessionIssuer.executingFactionId = factionId;
                    RimWorld.Faction.ofPlayer = ambient;
                }

                // No command is executing (the simulation); Faction.OfPlayer is the ticking context
                public static void SetTicking(RimWorld.Faction ambient)
                {
                    global::Multiplayer.Client.Persistent.SessionIssuer.executingFactionId = null;
                    RimWorld.Faction.ofPlayer = ambient;
                }
                public static List<string> Warnings() => Verse.Log.warnings;
            }
        }

        """ + extra;

    /// <summary>
    /// Compiles SessionIssuer.cs and a stub of <paramref name="cls"/> in <paramref name="ns"/> that implements
    /// IIssuerOwnedSession and holds <paramref name="fields"/> and the real <paramref name="members"/> of the class in
    /// <paramref name="file"/>.
    /// </summary>
    public static Assembly Compile(string file, string ns, string cls, string fields, string extraStandIns,
        params string[] members)
    {
        var type = ClientSource.Root(file).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(t => t.Identifier.Text == cls);
        var texts = members.Select(name =>
        {
            var member = type.Members.Single(m => NameOf(m) == name);
            return member is MethodDeclarationSyntax method
                ? method.WithAttributeLists(default).ToFullString()
                : member.ToFullString();
        });

        var stub = $$"""

            namespace {{ns}}
            {
                using System;
                using System.Collections.Generic;
                using System.Linq;
                using global::Multiplayer.Client.Persistent;
                using global::RimWorld;
                using global::RimWorld.Planet;
                using global::Verse;

                public class {{cls}} : global::Multiplayer.API.Session, IIssuerOwnedSession
                {
                    {{fields}}

                    {{string.Join("\n", texts)}}
                }
            }
            """;

        return ClientCompile.Compile("Issuer" + cls, ["Persistent/SessionIssuer.cs"], StandIns(extraStandIns) + stub);
    }

    private static string NameOf(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax m => m.Identifier.Text,
        PropertyDeclarationSyntax p => p.Identifier.Text,
        _ => ""
    };

    public static void Reset(Assembly asm) => Static(asm, "Probe.Issuer", "Reset");
    public static object A(Assembly asm) => asm.GetType("Probe.Issuer")!.GetField("A")!.GetValue(null)!;
    public static object B(Assembly asm) => asm.GetType("Probe.Issuer")!.GetField("B")!.GetValue(null)!;
    public static void SetClient(Assembly asm, object? client) => Static(asm, "Probe.Issuer", "SetClient", client);
    public static void SetIssuer(Assembly asm, object faction) => Static(asm, "Probe.Issuer", "SetIssuer", faction);
    public static void SetExecuting(Assembly asm, int factionId, object ambient) =>
        Static(asm, "Probe.Issuer", "SetExecuting", factionId, ambient);
    public static void SetTicking(Assembly asm, object ambient) => Static(asm, "Probe.Issuer", "SetTicking", ambient);
    public static object Raiders(Assembly asm) => asm.GetType("Probe.Issuer")!.GetField("Raiders")!.GetValue(null)!;

    public static void Multifaction(Assembly asm, object issuer)
    {
        Static(asm, "Probe.Issuer", "SetMultifaction", true);
        SetIssuer(asm, issuer);
    }

    public static List<string> Warnings(Assembly asm) =>
        ((System.Collections.IEnumerable)Static(asm, "Probe.Issuer", "Warnings")!).Cast<string>().ToList();

    public static object? Static(Assembly asm, string type, string method, params object?[] args)
    {
        var info = asm.GetType(type)!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(m => m.Name == method && m.GetParameters().Length == args.Length)
            .FirstOrDefault(m => m.GetParameters().Zip(args).All(p => p.Second == null || p.First.ParameterType.IsInstanceOfType(p.Second)));
        if (info == null) return null;
        return Unwrap(() => info.Invoke(null, args));
    }

    public static object? Call(object target, string method, params object?[] args)
    {
        var info = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.That(info, Is.Not.Null, $"{target.GetType().Name}.{method}");
        return Unwrap(() => info!.Invoke(target, args));
    }

    public static object? Get(object target, string field) =>
        target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(target);

    public static void Set(object target, string field, object? value) =>
        target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(target, value);

    public static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static object? Unwrap(Func<object?> call)
    {
        try
        {
            return call();
        }
        catch (TargetInvocationException e) when (e.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
    }

    // ---- Wiring: the synced entry points of one session ----

    /// <summary>
    /// Every [SyncMethod] of <paramref name="cls"/> in <paramref name="file"/> is listed in <paramref name="checkedMethods"/>
    /// or <paramref name="exempt"/>, each checked one starts with <c>if (!SessionIssuer.Allows(this)) return;</c>, and the
    /// class's IssuerOwner is <paramref name="owner"/>.
    /// </summary>
    public static void AssertSessionWiring(string file, string cls, string owner, string[] checkedMethods,
        IDictionary<string, string> exempt)
    {
        var type = ClientSource.Root(file).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(t => t.Identifier.Text == cls);

        Assert.That(type.BaseList?.Types.Select(t => t.ToString()), Does.Contain("IIssuerOwnedSession"), cls);
        var ownerProperty = type.Members.OfType<PropertyDeclarationSyntax>().Single(p => p.Identifier.Text == "IssuerOwner");
        Assert.That(ownerProperty.ExpressionBody?.Expression.ToString(), Is.EqualTo(owner), $"{cls}.IssuerOwner");

        var synced = type.Members.OfType<MethodDeclarationSyntax>().Where(IsSynced).ToList();
        Assert.That(synced.Select(m => m.Identifier.Text), Is.EquivalentTo(checkedMethods.Concat(exempt.Keys)),
            $"every synced method of {cls} is checked or exempt with a reason");

        foreach (var method in synced.Where(m => checkedMethods.Contains(m.Identifier.Text)))
            Assert.That(FirstStatement(method), Is.EqualTo("if(!SessionIssuer.Allows(this))return;"),
                $"{cls}.{method.Identifier.Text} starts with the owner check");

        foreach (var (name, reason) in exempt)
            Assert.That(reason, Is.Not.Empty, $"{cls}.{name} has a reason");
    }

    public static bool IsSynced(MethodDeclarationSyntax method) =>
        method.AttributeLists.SelectMany(l => l.Attributes).Any(a => a.Name.ToString() is "SyncMethod" or "SyncField");

    public static string FirstStatement(MethodDeclarationSyntax method) =>
        method.Body?.Statements.FirstOrDefault() is { } first ? Squash(first.ToString()) : "";

    /// <summary>
    /// Every client file: the synced methods whose declaring type is <paramref name="cls"/> or that take it as a
    /// parameter, and the registrations naming typeof(cls), as "file: Type.Method". The caller compares them with its
    /// known entry points.
    /// </summary>
    public static List<string> EntryPointsTouching(string cls)
    {
        var clientDir = Path.GetDirectoryName(Path.GetDirectoryName(ClientSource.File("Persistent/SessionIssuer.cs")))!;
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(clientDir, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(clientDir, file).Replace('\\', '/');
            if (relative.StartsWith("obj/") || relative.StartsWith("bin/")) continue;
            var root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();

            foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(IsSynced))
            {
                var declaring = method.Ancestors().OfType<TypeDeclarationSyntax>().First().Identifier.Text;
                if (declaring == cls || method.ParameterList.Parameters.Any(p => p.Type?.ToString() == cls))
                    found.Add($"{relative}: {declaring}.{method.Identifier.Text}");
            }

            foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var callee = call.Expression.ToString();
                if ((callee.StartsWith("SyncMethod.") || callee.StartsWith("SyncDelegate.") || callee.StartsWith("Sync.")) &&
                    call.ArgumentList.Arguments.Any(a => a.ToString() == $"typeof({cls})"))
                    found.Add($"{relative}: {call}");
            }
        }

        return found;
    }
}

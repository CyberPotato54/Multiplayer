using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// IDEO-2 (v0.1.3 DLC small items): the Accept button of a quest that founds a new colony is greyed with the guard's
/// tooltip while the server does not allow unsafe actions. The guard class is compiled from the client file next to
/// stand-ins and driven by reflection; GuardrailTableTest covers the shape every guard shares.
/// </summary>
[TestFixture]
public class ArchonexusAcceptGuardTest
{
    private const string File = "Guardrails/ArchonexusAcceptGuard.cs";

    private const string Stubs = """
        public struct AcceptanceReport
        {
            private string reason; private bool accepted;
            public string Reason { get { return reason; } }
            public bool Accepted { get { return accepted; } }
            public AcceptanceReport(string text) { accepted = false; reason = text; }
            public static AcceptanceReport WasAccepted { get { var r = new AcceptanceReport(""); r.accepted = true; return r; } }
        }
        public class QuestPart { }
        public class QuestPart_NewColony : QuestPart { }
        public class QuestPart_Other : QuestPart { }
        public class Quest { public List<QuestPart> PartsListForReading = new List<QuestPart>(); }
        public static class Multiplayer { public static bool InInterface = true; }
        public static class UnsafeActions { public static bool Allowed; }
        public static class ArchonexusPair { public static bool Whole = true; }
        public static class UnsafeActionTable { public static string TooltipOf(string id) { return "T:" + id; } }
        public static class Driver
        {
            public static Quest NewQuest(bool foundsAColony) { var q = new Quest(); q.PartsListForReading.Add(new QuestPart_Other()); if (foundsAColony) q.PartsListForReading.Add(new QuestPart_NewColony()); return q; }
            public static string Run(Quest quest, AcceptanceReport vanilla)
            {
                var args = new object[] { quest, vanilla };
                typeof(ArchonexusAcceptGuard).GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
                var r = (AcceptanceReport)args[1];
                return (r.Accepted ? "accepted" : "refused") + "|" + r.Reason;
            }
            public static AcceptanceReport Accepted() { return AcceptanceReport.WasAccepted; }
            public static AcceptanceReport Refused(string reason) { return new AcceptanceReport(reason); }
        }
        """;

    private static AnomalyStubCode Code() => AnomalyStubCode.Classes(Stubs, File, "ArchonexusAcceptGuard");

    private static string Run(AnomalyStubCode code, bool foundsAColony, string? vanillaReason = null) =>
        (string)code.Call("Driver", "Run", code.Call("Driver", "NewQuest", foundsAColony),
            vanillaReason == null ? code.Call("Driver", "Accepted") : code.Call("Driver", "Refused", vanillaReason))!;

    [Test]
    public void AColonyQuest_IsRefusedWithTheTooltip_InTheInterface() =>
        Assert.That(Run(Code(), foundsAColony: true), Is.EqualTo("refused|T:ARCHON-MOVE"));

    [Test]
    public void AnotherQuest_IsLeftAlone() =>
        Assert.That(Run(Code(), foundsAColony: false), Is.EqualTo("accepted|"));

    [Test]
    public void AReasonThatVanillaGave_Stays() =>
        Assert.That(Run(Code(), foundsAColony: true, vanillaReason: "needs wealth"), Is.EqualTo("refused|needs wealth"));

    [Test]
    public void WithTheFlagOn_NothingChanges()
    {
        var code = Code();
        code.Set("UnsafeActions", "Allowed", true);
        Assert.That(Run(code, foundsAColony: true), Is.EqualTo("accepted|"));
    }

    [Test]
    public void OutsideTheInterface_NothingChanges()
    {
        var code = Code();
        code.Set("Multiplayer", "InInterface", false);
        Assert.That(Run(code, foundsAColony: true), Is.EqualTo("accepted|"));
    }

    [Test]
    public void ThePatch_TargetsCanAcceptQuest_AndHoldsItsTableId()
    {
        var guard = ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "ArchonexusAcceptGuard");
        var attribute = string.Concat(guard.AttributeLists.ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(attribute, Is.EqualTo("[HarmonyPatch(typeof(QuestUtility),nameof(QuestUtility.CanAcceptQuest))]"));
        Assert.That(guard.ToString(), Does.Contain("QuestPart_NewColony").And.Contain("UnsafeActions.Allowed"));
    }
}

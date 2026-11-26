using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Speed propagation (addendum 3.5, Task 21): a linked group keeps one speed only while every writer of a tickable's
// speed is known. This reads every file under Source/Client and Source/HarnessDriver with Roslyn and counts, per file,
// the assignments to timeSpeedInt or DesiredTimeSpeed (object initializers, lambdas, the elements of a deconstruction
// and ++ or -- included), the calls of SetTimeEverywhere and the calls of SetSpeedNoPropagation. A new writer fails
// here until it is checked and listed.
[TestFixture]
public class SpeedWriterAuditTest
{
    private sealed record Counts(int Assignments, int SetTimeEverywhere, int SetSpeedNoPropagation)
    {
        public override string ToString() =>
            $"{Assignments} assignments, {SetTimeEverywhere} SetTimeEverywhere calls, " +
            $"{SetSpeedNoPropagation} SetSpeedNoPropagation calls";
    }

    // Paths relative to Source/.
    private static readonly Dictionary<string, Counts> Known = new()
    {
        // The setter's field write and SetSpeedNoPropagation's own; calls: the setter's propagation loop and the
        // MapTimeSpeed handler's writes. Inside a map command the setter's propagation and field write take the
        // result of VisitLinkRules.ApplySetterWrite (ruling A150).
        ["Client/AsyncTime/AsyncTimeComp.cs"] = new(2, 0, 2),
        // The letter pause. With async time on it writes through the map's setter, which records it as a request
        // when it runs inside a map command and its map lies in an edge of the record (ruling A150, the Task 21
        // round 3 review).
        ["Client/AsyncTime/AsyncTimePatches.cs"] = new(1, 1, 0),
        // The world's setter, SetTimeEverywhere's map and world writes, HandleTimeSpeed and HandleTimeVote's world
        // tickable write (a vote for a map goes to VisitLinkVotes, Task 22); calls in ExecuteCmd, HandleTimeSpeed and
        // HandleTimeVote.
        ["Client/AsyncTime/AsyncWorldTimeComp.cs"] = new(5, 3, 0),
        // The census's WriteSpeed.
        ["Client/AsyncTime/VisitLinkCensus.cs"] = new(0, 0, 1),
        // OnVote's group write and AfterCensus's split under LowestWins (Task 22).
        ["Client/AsyncTime/VisitLinkVotes.cs"] = new(0, 0, 2),
        // The replay bench helper.
        ["Client/MultiplayerStatic.cs"] = new(1, 0, 0),
        // The host's pause at hosting.
        ["Client/Networking/HostUtil.cs"] = new(2, 0, 0),
        // The gravship landing.
        ["Client/Patches/GravshipTravelSessionPatches.cs"] = new(1, 0, 0),
        // A new map's speed, in an object initializer.
        ["Client/Patches/MapSetup.cs"] = new(1, 0, 0),
        // SetAllSpeeds, for the replay verb only.
        ["HarnessDriver/Mp.cs"] = new(1, 0, 0),
    };

    private static readonly string[] SpeedNames = ["timeSpeedInt", "DesiredTimeSpeed"];

    [Test]
    public void EverySpeedWriter_IsKnown()
    {
        var source = SourceDir();
        var found = new Dictionary<string, Counts>();
        foreach (var project in new[] { "Client", "HarnessDriver" })
        {
            var dir = Path.Combine(source, project);
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(source, file).Replace(Path.DirectorySeparatorChar, '/');
                var inProject = rel[(project.Length + 1)..];
                if (inProject.StartsWith("bin/", StringComparison.Ordinal) ||
                    inProject.StartsWith("obj/", StringComparison.Ordinal))
                    continue;

                var counts = Count(CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot());
                if (counts != new Counts(0, 0, 0)) found[rel] = counts;
            }
        }

        var problems = new List<string>();
        foreach (var (file, counts) in found.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!Known.TryGetValue(file, out var expected))
                problems.Add($"{file}: not listed, has {counts}");
            else if (counts != expected)
                problems.Add($"{file}: has {counts}, the table says {expected}");
        }

        foreach (var (file, expected) in Known.OrderBy(p => p.Key, StringComparer.Ordinal))
            if (!found.ContainsKey(file))
                problems.Add($"{file}: has none, the table says {expected}");

        Assert.That(problems, Is.Empty, string.Join("\n", problems));
    }

    // The counter itself, on small snippets.
    [Test]
    public void Count_SeesEveryFormOfAWrite()
    {
        Counts Of(string code) => Count(CSharpSyntaxTree.ParseText(code).GetRoot());

        Assert.That(Of("class A { void M() { DesiredTimeSpeed = TimeSpeed.Normal; } }"),
            Is.EqualTo(new Counts(1, 0, 0)));
        Assert.That(Of("class A { void M() { x.y.DesiredTimeSpeed = s; this.timeSpeedInt = s; } }"),
            Is.EqualTo(new Counts(2, 0, 0)));
        Assert.That(Of("class A { object M() => new C { DesiredTimeSpeed = s }; }"), Is.EqualTo(new Counts(1, 0, 0)));
        Assert.That(Of("class A { void M() { l.Do(t => t.DesiredTimeSpeed = s); } }"), Is.EqualTo(new Counts(1, 0, 0)));
        Assert.That(Of("class A { TimeSpeed P { set => timeSpeedInt = value; } }"), Is.EqualTo(new Counts(1, 0, 0)));
        Assert.That(Of("class A { void M() { SetTimeEverywhere(s); w.SetTimeEverywhere(s); } }"),
            Is.EqualTo(new Counts(0, 2, 0)));
        Assert.That(Of("class A { void M() { SetSpeedNoPropagation(s); m?.AsyncTime()?.SetSpeedNoPropagation(s); } }"),
            Is.EqualTo(new Counts(0, 0, 2)));

        // A deconstruction writes each speed name on its left, nested tuples and parentheses included, and ++ and --
        // write their operand: each counts as an assignment.
        Assert.That(Of("class A { void M() { (m.AsyncTime().DesiredTimeSpeed, x) = (s, 1); } }"),
            Is.EqualTo(new Counts(1, 0, 0)));
        Assert.That(Of("class A { void M() { ((timeSpeedInt, y), (DesiredTimeSpeed)) = ((s, 1), s); } }"),
            Is.EqualTo(new Counts(2, 0, 0)));
        Assert.That(Of("class A { void M() { timeSpeedInt++; --x.DesiredTimeSpeed; this.timeSpeedInt--; ++count; } }"),
            Is.EqualTo(new Counts(3, 0, 0)));
        Assert.That(Of("class A { void M() { ++timeSpeedInt; DesiredTimeSpeed--; } }"),
            Is.EqualTo(new Counts(2, 0, 0)));

        // Reads, a ref argument, the declarations and other names are no writes.
        Assert.That(Of("""
            class A
            {
                TimeSpeed timeSpeedInt;
                TimeSpeed DesiredTimeSpeed { get => timeSpeedInt; }
                void SetTimeEverywhere(TimeSpeed s) { }
                void M()
                {
                    var s = DesiredTimeSpeed;
                    Scribe_Values.Look(ref timeSpeedInt, "timeSpeed");
                    Find.TickManager.curTimeSpeed = DesiredTimeSpeed;
                    var f = SetTimeEverywhere;
                    s = timeSpeedInt;
                    (s, t) = (DesiredTimeSpeed, timeSpeedInt);
                    var u = (DesiredTimeSpeed, s);
                    var n = -timeSpeedInt;
                    var b = !DesiredTimeSpeed;
                }
            }
            """), Is.EqualTo(new Counts(0, 0, 0)));
    }

    private static Counts Count(SyntaxNode root)
    {
        var nodes = root.DescendantNodes().ToList();
        var assignments = nodes.OfType<AssignmentExpressionSyntax>().SelectMany(a => Targets(a.Left))
            .Count(IsSpeedName);
        var steps = nodes.OfType<PrefixUnaryExpressionSyntax>().Where(u => IsStep(u.Kind())).Select(u => u.Operand)
            .Concat(nodes.OfType<PostfixUnaryExpressionSyntax>().Where(u => IsStep(u.Kind())).Select(u => u.Operand))
            .Count(IsSpeedName);
        var invocations = nodes.OfType<InvocationExpressionSyntax>().Select(i => NameOf(i.Expression)).ToList();
        return new Counts(assignments + steps, invocations.Count(n => n == "SetTimeEverywhere"),
            invocations.Count(n => n == "SetSpeedNoPropagation"));
    }

    private static bool IsStep(SyntaxKind kind) => kind is SyntaxKind.PreIncrementExpression or
        SyntaxKind.PreDecrementExpression or SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression;

    private static bool IsSpeedName(ExpressionSyntax expression) =>
        NameOf(expression) is { } name && SpeedNames.Contains(name);

    // What the left side of an assignment writes: itself, or each element of a deconstruction, nested tuples and
    // parentheses included.
    private static IEnumerable<ExpressionSyntax> Targets(ExpressionSyntax left) => left switch
    {
        TupleExpressionSyntax tuple => tuple.Arguments.SelectMany(a => Targets(a.Expression)),
        ParenthesizedExpressionSyntax inner => Targets(inner.Expression),
        _ => [left],
    };

    // The last name of a simple name, a member access (a.b) or a member binding (a?.b).
    private static string? NameOf(ExpressionSyntax expression) => expression switch
    {
        SimpleNameSyntax name => name.Identifier.Text,
        MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier.Text,
        _ => null,
    };

    private static string SourceDir()
    {
        var start = TestContext.CurrentContext.TestDirectory;
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
        {
            var source = Path.Combine(dir.FullName, "Source");
            if (Directory.Exists(Path.Combine(source, "Client")) &&
                Directory.Exists(Path.Combine(source, "HarnessDriver")))
                return source;
        }

        Assert.Fail($"Source/Client and Source/HarnessDriver not found above {start}");
        return null!;
    }
}

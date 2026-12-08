using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// The draft of the colony difficulty window is built with sync off. The stand-in below behaves like the mod's interception of a
/// synced method: while "sync is on" (in the interface and not suppressed) the call records a command and skips its body.
/// What the stand-ins cannot prove: that the real <c>Multiplayer.dontSync</c> is the flag the real interception reads, and that
/// the real <c>Difficulty.CopyFrom</c> is registered; the wiring tests below pin that the client code goes through the rule.
/// </summary>
[TestFixture]
public class SyncSuppressionTest
{
    private sealed class Flag
    {
        public bool InInterface = true;
        public bool DontSync;
        public bool ShouldSync => InInterface && !DontSync;
        public readonly List<string> Sent = new();
    }

    private sealed class FakeDifficulty
    {
        public float Threat;
        public bool BigThreats;

        // new Difficulty(def) calls CopyFrom(def), a synced method.
        public FakeDifficulty(Flag flag, (float, bool) def) => CopyFrom(flag, def);

        private void CopyFrom(Flag flag, (float, bool) def)
        {
            if (flag.ShouldSync)
            {
                flag.Sent.Add("Difficulty.CopyFrom");
                return;
            }

            Threat = def.Item1;
            BigThreats = def.Item2;
        }
    }

    private static T Build<T>(Flag f, Func<T> build) => SyncSuppression.Run(() => f.DontSync, v => f.DontSync = v, build);

    [Test]
    public void WithoutTheRuleTheStandInShowsTheFault()
    {
        var flag = new Flag();
        var draft = new FakeDifficulty(flag, (1.5f, true));
        draft.Threat.Should().Be(0f);
        flag.Sent.Should().ContainSingle();
    }

    [Test]
    public void TheDraftIsWholeAndNothingIsSent()
    {
        var flag = new Flag();
        var draft = Build(flag, () => new FakeDifficulty(flag, (1.5f, true)));
        draft.Threat.Should().Be(1.5f);
        draft.BigThreats.Should().BeTrue();
        flag.Sent.Should().BeEmpty();
    }

    [Test]
    public void TheFlagIsRaisedDuringTheBuildAndRestored([Values(false, true)] bool before)
    {
        var flag = new Flag { DontSync = before };
        var seen = false;
        Build(flag, () => seen = flag.DontSync);
        seen.Should().BeTrue();
        flag.DontSync.Should().Be(before);
    }

    [Test]
    public void TheFlagIsRestoredWhenTheBuildThrows([Values(false, true)] bool before)
    {
        var flag = new Flag { DontSync = before };
        var act = () => Build<int>(flag, () => throw new InvalidOperationException("x"));
        act.Should().Throw<InvalidOperationException>();
        flag.DontSync.Should().Be(before);
    }

    [Test]
    public void ABuildOutsideTheInterfaceIsUnchanged()
    {
        var flag = new Flag { InInterface = false };
        var draft = Build(flag, () => new FakeDifficulty(flag, (2f, false)));
        draft.Threat.Should().Be(2f);
        flag.Sent.Should().BeEmpty();
    }

    // The client code goes through the rule: the one place that builds a difficulty from a def, the one that rebuilds it, and the
    // window's own draft.
    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void EveryBuildFromADefInTheClientRunsInsideTheRule()
    {
        var client = Path.GetDirectoryName(ClientSource.File("Multiplayer.cs"))!;
        var found = 0;
        foreach (var path in Directory.EnumerateFiles(client, "*.cs", SearchOption.AllDirectories))
        {
            var root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
            foreach (var n in root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
            {
                if (n.Type.ToString() != "Difficulty" || n.ArgumentList is not { Arguments.Count: > 0 }) continue;
                found++;
                var inside = n.Ancestors().OfType<LambdaExpressionSyntax>()
                    .Any(l => l.Ancestors().OfType<InvocationExpressionSyntax>().Any(i => i.Expression.ToString() == "DraftSync.Run"));
                inside.Should().BeTrue($"{path}: {n}");
            }
        }

        found.Should().BeGreaterThan(1);
    }

    [Test]
    public void TheClientWrapperUsesTheRealFlagAndTheWindowBuildsItsDraftThroughIt()
    {
        var run = Squash(ClientSource.Method("Factions/DraftSync.cs", "DraftSync", "Run").ToString());
        run.Should().Contain("SyncSuppression.Run(()=>Multiplayer.dontSync,v=>Multiplayer.dontSync=v,build)");
        var reset = Squash(ClientSource.Method("Factions/ColonyDifficultyWindow.cs", "ColonyDifficultyWindow", "ResetDraft").ToString());
        reset.Should().Contain("DraftSync.Run(()=>DifficultyCopy.Of(");
    }
}

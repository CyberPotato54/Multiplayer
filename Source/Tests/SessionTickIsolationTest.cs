using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Tests;

/// <summary>
/// BIO-1 (design-dlc-pack 4.1). SessionManager.TickSessions runs inside the map tick before the storyteller, the quests
/// and MapPostTick (AsyncTime/AsyncTimeComp.cs), and inside the world tick. One session that throws must not skip the
/// other sessions or the rest of that tick. The fixture compiles the client's TickSessions method alone into a stub
/// SessionManager and runs it.
/// </summary>
[TestFixture]
public class SessionTickIsolationTest
{
    private const string Stubs = """
        using System;
        using System.Collections.Generic;

        public interface ITickingSession { void Tick(); }

        public class Ticker : ITickingSession
        {
            public int ticks;
            public Action onTick;

            public void Tick()
            {
                ticks++;
                onTick?.Invoke();
            }
        }

        public static class Log
        {
            public static List<string> errors = new List<string>();
            private static HashSet<int> keys = new HashSet<int>();

            public static void ErrorOnce(string text, int key)
            {
                if (keys.Add(key)) errors.Add(text);
            }
        }
        """;

    private sealed class Compiled(Assembly assembly)
    {
        public readonly object Manager = Activator.CreateInstance(assembly.GetType("SessionManager")!)!;

        public System.Collections.IList Sessions =>
            (System.Collections.IList)Manager.GetType().GetField("tickingSessions")!.GetValue(Manager)!;

        public List<string> Errors =>
            (List<string>)assembly.GetType("Log")!.GetField("errors")!.GetValue(null)!;

        public object NewTicker(Action? onTick = null)
        {
            var ticker = Activator.CreateInstance(assembly.GetType("Ticker")!)!;
            assembly.GetType("Ticker")!.GetField("onTick")!.SetValue(ticker, onTick);
            Sessions.Add(ticker);
            return ticker;
        }

        public int Ticks(object ticker) => (int)ticker.GetType().GetField("ticks")!.GetValue(ticker)!;

        public void TickSessions()
        {
            try
            {
                Manager.GetType().GetMethod("TickSessions")!.Invoke(Manager, null);
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            }
        }
    }

    private static Compiled Compile()
    {
        var method = ClientSource.Method("Persistent/SessionManager.cs", "SessionManager", "TickSessions")
            .WithAttributeLists(default).ToFullString();
        var source = Stubs + "\npublic class SessionManager\n{\n" +
                     "    public List<ITickingSession> tickingSessions = new List<ITickingSession>();\n" + method + "\n}\n";

        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location)).ToList();
        var compilation = CSharpCompilation.Create("SessionTickStub" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Disable));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True,
            string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) + "\n" + source);
        stream.Position = 0;
        return new Compiled(new AssemblyLoadContext(null, true).LoadFromStream(stream));
    }

    [Test]
    public void TickSessions_AThrowingSession_DoesNotStopTheOthers()
    {
        var code = Compile();
        var first = code.NewTicker();
        var throwing = code.NewTicker(() => throw new InvalidOperationException("broken session"));
        var last = code.NewTicker();

        Assert.DoesNotThrow(code.TickSessions);

        Assert.That(code.Ticks(first), Is.EqualTo(1));
        Assert.That(code.Ticks(throwing), Is.EqualTo(1));
        Assert.That(code.Ticks(last), Is.EqualTo(1));
    }

    [Test]
    public void TickSessions_AThrowingSession_IsLoggedOncePerSession()
    {
        var code = Compile();
        code.NewTicker(() => throw new InvalidOperationException("broken session"));

        Assert.DoesNotThrow(code.TickSessions);
        Assert.DoesNotThrow(code.TickSessions);

        Assert.That(code.Errors, Has.Count.EqualTo(1));
        Assert.That(code.Errors[0], Does.Contain("Exception ticking session").And.Contain("broken session"));
    }

    [Test]
    public void TickSessions_ASessionThatRemovesTwo_SkipsTheMissingIndex()
    {
        var code = Compile();
        var first = code.NewTicker();
        object? second = null;
        // TickSessions runs from the end, so the second session ticks first and removes itself and the first.
        second = code.NewTicker(() =>
        {
            code.Sessions.Remove(second);
            code.Sessions.Remove(first);
        });

        Assert.DoesNotThrow(code.TickSessions);
        Assert.That(code.Sessions, Is.Empty);
        Assert.That(code.Ticks(first), Is.EqualTo(0), "a removed session is not ticked");
    }
}

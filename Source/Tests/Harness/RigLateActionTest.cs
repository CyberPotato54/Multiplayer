using System.Text.Json;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;

namespace Tests.Harness;

/// <summary>
/// Review C1 of fix/v013-harness-canact: the rig sends a start-shifted `faction add` only after both roles play, always more
/// than 1,200 timers past its tick on a healthy rig A (+1,211 to +2,892 measured), so only a console `joinpoint` is judged
/// late (healthy max +573, true late from +2,781).
/// </summary>
[TestFixture]
public class RigLateActionTest
{
    private RigFixture f = null!;

    [SetUp]
    public void SetUp()
    {
        f = new RigFixture();
        f.Plays("a");
        f.Plays("b");
        var step = 0;
        f.Each(TimeSpan.FromSeconds(10), () => f.BothPlay, () =>
        {
            if (step++ == 0)
            {
                f.ServerClock = 18000;
                f.Block = Recordings.CleanBlock;
                f.Write("a", "beat");
                f.Write("b", "beat");
            }
            else if (step == 3)
            {
                f.Write("a", "mark name=end timer=18000");
                f.Write("b", "mark name=end timer=18000");
            }
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");
    }

    [TearDown]
    public void TearDown() => f.Dispose();

    private string Result()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(f.RunDir, "verdict.json")));
        return doc.RootElement.GetProperty("result").GetString() + " " + doc.RootElement.GetProperty("reason").GetString();
    }

    private void SentAt(string command, int lateBy)
    {
        f.EditPlan = p => p with { Actions = [new ConsoleAt(18000 - lateBy, command)] };
        f.Run(new RunRequest("pair-run", "plain", 18000, 3, StandaloneDesyncCheck.Report, LaunchMode.Batch,
            LaunchMode.Batch, false));
        f.Out.ToString().Should().Contain($"console {command} for tick {18000 - lateBy} at clock 18000");
    }

    [Test]
    public void AStartShiftedFactionAdd_SentTwoThousandTimersLate_StaysPass()
    {
        SentAt("faction add HarnessA 16", 2000);

        Result().Should().StartWith("pass");
    }

    [Test]
    public void AJoinPoint_SentTwoThousandFiveHundredTimersLate_IsInconclusiveLateStart()
    {
        SentAt("joinpoint", 2500);

        Result().Should().Be("inconclusive late-start");
    }

    [Test]
    public void AJoinPoint_SentAtTheHealthyMaximum_StaysPass()
    {
        SentAt("joinpoint", 573);

        Result().Should().StartWith("pass");
    }
}

using Multiplayer.Common;
using Multiplayer.Common.Multifaction;

namespace Tests;

// A client's sync windows, modelled from the client code around the calls it makes into SyncOpinionPolicy. The tests
// cannot run the client; SyncWindowWiringTest checks that the client still has the shape modelled here.
//
// An entry is what a tick or a command adds to the window in building (SyncCoordinator.TryAdd...RandomState). The first
// entry opens a window that begins at the current timer value (SyncCoordinator.OpinionInBuilding).
public sealed class ClientWindowModel(int timer, bool census, bool running = true)
{
    public sealed record Window(int Start, List<string> Entries)
    {
        public override string ToString() => $"{Start}:[{string.Join(" ", Entries)}]";
    }

    public int Timer { get; private set; } = timer;

    // Whether the tickables tick. A fully paused game adds no tick entries.
    public bool Running { get; set; } = running;

    // The windows the client finished, in order: it sends each (when not catching up) and checks it.
    public List<Window> Finished { get; } = [];

    public IEnumerable<int> Starts => Finished.Select(w => w.Start);

    private Window? open;

    private void Entry(string entry)
    {
        open ??= new Window(Timer, []);
        open.Entries.Add(entry);
    }

    private void Finish()
    {
        Finished.Add(open!);
        open = null;
    }

    // TickPatch.RunCmds at this timer value: the command's random state joins the window.
    public void Command(string name) => Entry($"{name}@{Timer}");

    // TickPatch.DoTick: the tickables, then ConstantTicker.Tick (the boundary check), then the visit link census, then
    // the timer moves on.
    public void DoTick()
    {
        if (Running) Entry($"tick@{Timer}");

        if (open != null && SyncOpinionPolicy.ClosesAtBoundary(open.Start, Timer))
            Finish();

        if (census && Timer % VisitLinkRules.CensusInterval == 0)
            Entry($"census@{Timer}");

        Timer++;
    }

    public void DoTicksUntil(int timerValue)
    {
        while (Timer < timerValue) DoTick();
    }

    // The CreateJoinPoint command at this timer value, on a client that runs it: the command's random state, then
    // AsyncWorldTimeComp.CreateJoinPointAndUpload, which asks the policy about the window in building and reloads.
    public void JoinPoint()
    {
        Command("joinpoint");

        if (open != null && SyncOpinionPolicy.ClosesBeforeJoinPoint(open.Start, Timer))
            Finish();

        Load();
    }

    // A load at this timer value, on a client that reloads at a join point and on a player who joins from it: the new
    // SyncCoordinator has no window in building, and LoadPatch.TickAfterLoad ticks every running tickable once.
    public void Load()
    {
        open = null;
        if (Running) Entry($"afterload@{Timer}");
    }

    // A player who joins from the join point of this timer value.
    public static ClientWindowModel Joiner(int joinPointTimer, bool census, bool running = true)
    {
        var joiner = new ClientWindowModel(joinPointTimer, census, running);
        joiner.Load();
        return joiner;
    }
}

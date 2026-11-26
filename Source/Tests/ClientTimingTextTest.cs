using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ClientTimingTextTest
{
    private static PhaseTimes Make(params (string, double)[] phases)
    {
        var t = new PhaseTimes();
        foreach (var (name, ms) in phases) t.Add(name, ms);
        return t;
    }

    [Test]
    public void Autosave_Line()
    {
        var t = Make(("save", 1200.4), ("encode", 300.6), ("file", 80), ("request", 0.2), ("snapshots", 450));
        Assert.That(ClientTimingText.Phases("autosave", 3600, null, t, 52428800, 1073741824, 1153433600),
            Is.EqualTo("MpTiming autosave at timer 3600: save 1200 ms, encode 301 ms, file 80 ms, request 0 ms, " +
                       "snapshots 450 ms; total 2031 ms; world bytes 52428800; heap 1024 to 1100 MiB."));
    }

    [Test]
    public void JoinPoint_LineWithTheRole()
    {
        var t = Make(("save", 1500), ("load", 6200.5), ("restore", 40), ("snapshot", 900), ("drawers", 2100));
        Assert.That(ClientTimingText.Phases("join point", 3690, "issuer", t, 52428800, 1153433600, 1258291200),
            Is.EqualTo("MpTiming join point at timer 3690 (issuer): save 1500 ms, load 6201 ms, restore 40 ms, " +
                       "snapshot 900 ms, drawers 2100 ms; total 10741 ms; world bytes 52428800; heap 1100 to 1200 MiB."));
    }

    [Test]
    public void Upload_Line()
    {
        Assert.That(ClientTimingText.Upload(3690, 52428800, 7340032, 1830.2),
            Is.EqualTo("MpTiming join point upload for timer 3690: bytes 52428800 compressed to 7340032 in 1830 ms " +
                       "on a pool thread."));
    }
}

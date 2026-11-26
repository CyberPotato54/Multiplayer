using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Tomlyn;
using static Tests.SyncOpinions;

namespace Tests;

// The evidence folder (Task 16). The store is used directly; no server is needed.
[TestFixture]
public class EvidenceStoreTest
{
    private static readonly DateTime Now = new(2026, 11, 14, 20, 33, 22, DateTimeKind.Utc);

    private TempDataDir dir = null!;
    private EvidenceStore store = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        store = new EvidenceStore(dir.Path);
    }

    [TearDown]
    public void TearDown() => dir.Dispose();

    private static string Id(int seq) => GenerationId.Format(seq, Now.AddMinutes(seq));

    private static DesyncEvidence Evidence(int seq, string player = "anna", bool commands = true,
        long commandBytes = 14) =>
        new(Id(seq), Now.AddMinutes(seq), 1230450, 1230512, "Wrong random state on map 3", "dylan", player,
            "Report", "0.11.5+f1e2b37", "000137-20261114T203015Z", "aa", "bb", Opinion(30), Opinion(30, world: 2),
            commands ? [(0, [[1, 2, 3], [4]]), (-1, [[9, 9]])] : null, commandBytes);

    private string Path(params string[] parts) => System.IO.Path.Combine([store.Dir, .. parts]);

    // Makes an incident of about the wanted size by adding a trace file to it.
    private void Add(int seq, string player, int extraBytes = 0)
    {
        var e = Evidence(seq, player);
        store.Write(e);
        if (extraBytes > 0)
            File.WriteAllBytes(Path(e.Incident, "traces.gz"), new byte[extraBytes]);
    }

    [Test]
    public void Write_MakesTheFilesAndTheCommitFile()
    {
        var info = store.Write(Evidence(7));

        var id = Id(7);
        Assert.That(Directory.Exists(Path(id + ".tmp")), Is.False);
        var names = Directory.GetFiles(Path(id)).Select(System.IO.Path.GetFileName).OrderBy(n => n).ToList();
        Assert.That(names, Is.EqualTo(new[]
            { "commands.bin", "incident.toml", "player.opinion.bin", "reference.opinion.bin", "summary.txt" }));

        var toml = Toml.ToModel(File.ReadAllText(Path(id, "incident.toml")));
        Assert.That(toml["format"], Is.EqualTo(1L));
        Assert.That(toml["id"], Is.EqualTo(id));
        Assert.That(toml["kind"], Is.EqualTo("detected"));
        Assert.That(toml["createdUtc"], Is.EqualTo("2026-11-14T20:40:22Z"));
        Assert.That(toml["tick"], Is.EqualTo(1230450L));
        Assert.That(toml["gameTick"], Is.EqualTo(1230512L));
        Assert.That(toml["mismatch"], Is.EqualTo("Wrong random state on map 3"));
        Assert.That(toml["reference"], Is.EqualTo("dylan"));
        Assert.That(toml["player"], Is.EqualTo("anna"));
        Assert.That(toml["mode"], Is.EqualTo("Report"));
        Assert.That(toml["serverVersion"], Is.EqualTo("0.11.5+f1e2b37"));
        Assert.That(toml["generation"], Is.EqualTo("000137-20261114T203015Z"));
        Assert.That(toml["worldSha256"], Is.EqualTo("aa"));
        Assert.That(toml["modsHash"], Is.EqualTo("bb"));
        Assert.That(toml["commands"], Is.EqualTo("included"));

        var listed = (Tomlyn.Model.TomlTableArray)toml["file"];
        Assert.That(listed.Select(t => (string)t["path"]),
            Is.EqualTo(new[] { "reference.opinion.bin", "player.opinion.bin", "summary.txt", "commands.bin" }));
        foreach (var f in listed)
            Assert.That((long)f["bytes"], Is.EqualTo(new FileInfo(Path(id, (string)f["path"])).Length));
        Assert.That((long)toml["bytes"], Is.EqualTo(listed.Sum(f => (long)f["bytes"])));

        Assert.That(info.Id, Is.EqualTo(id));
        Assert.That(info.Seq, Is.EqualTo(7));
        Assert.That(info.Player, Is.EqualTo("anna"));
        Assert.That(info.Bytes, Is.EqualTo(Directory.GetFiles(Path(id)).Sum(f => new FileInfo(f).Length)));
    }

    [Test]
    public void Opinions_ReadBackEqual()
    {
        var e = Evidence(1);
        store.Write(e);

        var binder = BinderOf.Identity<SyncOpinion>();
        foreach (var (file, opinion) in new[]
                     { ("reference.opinion.bin", e.ReferenceOpinion), ("player.opinion.bin", e.PlayerOpinion) })
        {
            var bytes = File.ReadAllBytes(Path(e.Incident, file));
            Assert.That(bytes, Is.EqualTo(binder.Serialize(opinion)));
            Assert.That(binder.Serialize(binder.Deserialize(bytes)), Is.EqualTo(bytes));
        }
    }

    [Test]
    public void CommandsBin_HoldsTheMapsInOrder()
    {
        var e = Evidence(1);
        store.Write(e);

        var reader = new ByteReader(File.ReadAllBytes(Path(e.Incident, "commands.bin")));
        Assert.That(reader.ReadInt32(), Is.EqualTo(2));
        Assert.That(reader.ReadInt32(), Is.EqualTo(-1));
        Assert.That(reader.ReadInt32(), Is.EqualTo(1));
        Assert.That(reader.ReadPrefixedBytes(), Is.EqualTo(new byte[] { 9, 9 }));
        Assert.That(reader.ReadInt32(), Is.EqualTo(0));
        Assert.That(reader.ReadInt32(), Is.EqualTo(2));
        Assert.That(reader.ReadPrefixedBytes(), Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(reader.ReadPrefixedBytes(), Is.EqualTo(new byte[] { 4 }));
    }

    [Test]
    public void SkippedCommands_AreNamedInTheCommitFile()
    {
        var e = Evidence(1, commands: false, commandBytes: 5123456);
        store.Write(e);

        Assert.That(File.Exists(Path(e.Incident, "commands.bin")), Is.False);
        var toml = Toml.ToModel(File.ReadAllText(Path(e.Incident, "incident.toml")));
        Assert.That(toml["commands"], Is.EqualTo("skipped: 5123456 bytes"));
        var listed = (Tomlyn.Model.TomlTableArray)toml["file"];
        Assert.That(listed.Select(t => (string)t["path"]),
            Is.EqualTo(new[] { "reference.opinion.bin", "player.opinion.bin", "summary.txt" }));
    }

    [Test]
    public void Prune_PerAccountFirst()
    {
        // maxIncidents 8: an account keeps max(2, 8 / 4) = 2.
        Add(1, "Anna");
        Add(2, "bob");
        Add(3, "anna");
        Add(4, "ANNA");

        var (count, bytes) = store.Prune(new EvidenceOptions { MaxIncidents = 8, MaxTotalMiB = 128 });

        Assert.That(count, Is.EqualTo(1));
        Assert.That(bytes, Is.GreaterThan(0));
        Assert.That(store.List().Select(i => i.Seq), Is.EqualTo(new[] { 4, 3, 2 }));
    }

    [Test]
    public void Prune_ThenTheTotalCount()
    {
        // Eight accounts with one incident each: only the total count applies.
        for (var i = 1; i <= 8; i++) Add(i, "p" + i);

        var (count, _) = store.Prune(new EvidenceOptions { MaxIncidents = 5, MaxTotalMiB = 128 });

        Assert.That(count, Is.EqualTo(3));
        Assert.That(store.List().Select(i => i.Seq), Is.EqualTo(new[] { 8, 7, 6, 5, 4 }));
    }

    [Test]
    public void Prune_ThenBytes_FromTheAccountThatHoldsTheMost()
    {
        const int MiB = 1024 * 1024;
        Add(1, "small", 100);
        Add(2, "big", MiB);
        Add(3, "big", MiB);
        Add(4, "other", MiB / 2);

        var (count, bytes) = store.Prune(new EvidenceOptions { MaxIncidents = 20, MaxTotalMiB = 2 });

        // 2.5 MiB held; big holds 2 MiB and loses its oldest (seq 2), which brings the total under 2 MiB.
        Assert.That(count, Is.EqualTo(1));
        Assert.That(bytes, Is.GreaterThan(MiB));
        Assert.That(store.List().Select(i => i.Seq), Is.EqualTo(new[] { 4, 3, 1 }));
    }

    [Test]
    public void DeleteTmp_RemovesUnfinishedIncidents()
    {
        Add(1, "anna");
        Directory.CreateDirectory(Path(Id(2) + ".tmp"));
        File.WriteAllText(Path(Id(2) + ".tmp", "summary.txt"), "x");

        store.DeleteTmp();

        Assert.That(Directory.Exists(Path(Id(2) + ".tmp")), Is.False);
        Assert.That(Directory.Exists(Path(Id(1))), Is.True);
    }

    [Test]
    public void Traces_AreAddedToAnExistingFolder_AndDroppedWithoutOne()
    {
        var e = Evidence(1);
        store.Write(e);

        Assert.That(store.AddTraces(new TraceEvidence(e.Incident, "dylan", [1, 2], [3])), Is.True);
        Assert.That(File.ReadAllBytes(Path(e.Incident, "traces.gz")), Is.EqualTo(new byte[] { 1, 2 }));
        Assert.That(File.ReadAllBytes(Path(e.Incident, "jitted.gz")), Is.EqualTo(new byte[] { 3 }));

        Assert.That(store.AddTraces(new TraceEvidence(Id(9), "dylan", [1], [2])), Is.False);
        Assert.That(Directory.Exists(Path(Id(9))), Is.False);
    }

    [Test]
    public void FailedWrite_LeavesNoFolder()
    {
        var e = Evidence(1);
        Directory.CreateDirectory(Path(e.Incident + ".tmp", "summary.txt"));

        Assert.That(() => store.Write(e), NUnit.Framework.Throws.Exception);

        Assert.That(Directory.Exists(Path(e.Incident + ".tmp")), Is.False);
        Assert.That(Directory.Exists(Path(e.Incident)), Is.False);
    }

    [Test]
    public void List_ReadsIncidentsNewestFirst_AndHighestSeqCountsTmp()
    {
        Assert.That(store.List(), Is.Empty);
        Assert.That(store.HighestSeq(), Is.EqualTo(0));
        Assert.That(Directory.Exists(store.Dir), Is.False);

        Add(2, "anna");
        Add(5, "bob");
        Directory.CreateDirectory(Path(Id(9) + ".tmp"));
        Directory.CreateDirectory(Path(Id(6)));   // no incident.toml: not an incident

        var list = store.List();
        Assert.That(list.Select(i => i.Seq), Is.EqualTo(new[] { 5, 2 }));
        Assert.That(list[0].Player, Is.EqualTo("bob"));
        Assert.That(list[0].Reference, Is.EqualTo("dylan"));
        Assert.That(list[0].Tick, Is.EqualTo(1230450));
        Assert.That(list[0].CreatedUtc, Is.EqualTo(Now.AddMinutes(5)));
        Assert.That(store.HighestSeq(), Is.EqualTo(9));
    }
}

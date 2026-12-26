using Maxy.Networking;
using LiteNetLib.Utils;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

var source = new SyncList<int>();
var mirror = new SyncList<int>();
var changes = new List<SyncOperation>();
mirror.Changed += e => changes.Add(e.Operation);
byte[] Encode(long baseline)
{
    var packet = new NetDataWriter();
    source.WriteSince(packet, baseline);
    return packet.CopyData();
}
for (int i = 0; i < 100; i++) source.Add(i);
var full = Encode(-1);
Check(mirror.ReadFrame(new(full)) == SyncResult.Applied && mirror.SequenceEqual(source), "late snapshot");
source[2] = 600;
var first = Encode(100);
source.Insert(2, 601);
source.RemoveAt(3);
var second = Encode(101);
Check(mirror.ReadFrame(new(second)) == SyncResult.NeedSnapshot && mirror[2] == 2, "reject future delta");
for (int i = 0; i < first.Length; ++i)
    if (mirror.ReadFrame(new(first[..i])) != SyncResult.Invalid || mirror.Revision != 100)
        throw new Exception("truncated frame");
Check(mirror.ReadFrame(new(first)) == SyncResult.Applied && mirror[2] == 600, $"snapshot {full.Length}B vs replacement {first.Length}B");
var broken = (byte[])second.Clone();
Array.Fill(broken, (byte)255, broken.Length - 4, 4);
Check(mirror.ReadFrame(new(broken)) == SyncResult.Invalid && mirror.Count == 100 && mirror[2] == 600,
    "reject invalid final index without partial commit");
Check(mirror.ReadFrame(new(second)) == SyncResult.Applied && mirror.ReadFrame(new(first)) == SyncResult.Stale &&
    mirror.SequenceEqual(source) && changes.SequenceEqual([SyncOperation.Reset, SyncOperation.Replace, SyncOperation.Insert, SyncOperation.Remove]),
    "ordered recovery and exactly-once callbacks");
for (int i = 0; i < 160; i++) source[1] = i + 100;
Check(mirror.ReadFrame(new(Encode(103))) == SyncResult.Applied && mirror[1] == 259 && changes.Last() == SyncOperation.Reset,
    "history expiry automatically sends full state");
try { mirror.Add(0); throw new Exception("mutated replica"); }
catch (InvalidOperationException) { Console.WriteLine("PASS read-only replica"); }

var types = new NetworkTypes().Add<SyncList<string>>().Add<SyncDictionary<string,int>>().Add<SyncSet<Guid>>();
using var server = new GameServer(types: types);
using var player = new GameClient("127.0.0.1", server.Port, types: types);
var list = server.Objects.Spawn<SyncList<string>>();
var counts = server.Objects.Spawn<SyncDictionary<string,int>>();
var users = server.Objects.Spawn<SyncSet<Guid>>();
var clients = new List<GameClient> { player };
void Wait(string name, Func<bool> done)
{
    for (int i = 0; i < 600 && !done(); ++i)
    {
        server.Step();
        foreach (var client in clients) client.Step(default);
        Thread.Sleep(3);
    }
    Check(done(), name);
}
list.Add("治疗药水");
counts["治疗药水"] = 1;
Wait("real UDP initial sync", () => player.Connected &&
    player.Objects.Find<SyncList<string>>(list.Entity.Id)?[0] == "治疗药水" &&
    player.Objects.Find<SyncDictionary<string,int>>(counts.Entity.Id)?["治疗药水"] == 1 &&
    player.Objects.Find<SyncSet<Guid>>(users.Entity.Id)?.Count == 0);
var replica = player.Objects.Find<SyncList<string>>(list.Entity.Id)!;
var edits = new List<SyncOperation>();
replica.Changed += change => edits.Add(change.Operation);
users.Add(player.Owner);
list.Add("护盾");
counts["治疗药水"]++;
Check(!users.Add(player.Owner) && users.Revision == 1, "set deduplication");
Wait("per-observer delta over UDP", () => edits.SequenceEqual([SyncOperation.Insert]) &&
    player.Objects.Find<SyncSet<Guid>>(users.Entity.Id)!.Contains(player.Owner) &&
    player.Objects.Find<SyncDictionary<string,int>>(counts.Entity.Id)!["治疗药水"] == 2);
using var late = new GameClient("127.0.0.1", server.Port, latency: 34, types: types);
clients.Add(late);
Wait("late join with independent baseline", () =>
    late.Objects.Find<SyncList<string>>(list.Entity.Id)?.SequenceEqual(list) == true);
Check(server.TransferOwnership(list.Entity.Id, late.Owner), "assign unmodified list");
Wait("unchanged collection transfers without content callback", () =>
    late.Objects.OwnerOf(list.Entity.Id) == late.Owner && player.Objects.OwnerOf(list.Entity.Id) == late.Owner &&
    edits.Count == 1);
server.Objects.VisibleTo = (viewer, entity) => viewer != late.Owner || entity.Id != list.Entity.Id;
Wait("visibility exit", () => late.Objects.Find<SyncList<string>>(list.Entity.Id) == null);
list.RemoveAt(0);
counts.Clear();
users.Remove(player.Owner);
Wait("deletion and clear", () => replica.Count == 1 &&
    player.Objects.Find<SyncSet<Guid>>(users.Entity.Id)?.Count == 0 &&
    player.Objects.Find<SyncDictionary<string,int>>(counts.Entity.Id)?.Count == 0);
server.Objects.VisibleTo = null;
Wait("visibility return with new full state", () =>
    late.Objects.Find<SyncList<string>>(list.Entity.Id)?.SequenceEqual(list) == true);

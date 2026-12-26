using Maxy.Networking;
using System.Numerics;
using System.Diagnostics;

var types = new NetworkTypes().Add<Inventory>();
using var room = new GameServer(room:"花园", maxPlayers:3, reconnectTicks:100, types:types);
using var first = new GameClient("127.0.0.1", room.Port, "花园", types:types);
using var second = new GameClient("127.0.0.1", room.Port, "花园", types:types);
using var other = new GameClient("127.0.0.1", room.Port, "错误房间", types:types);
var clients = new List<GameClient> { first, second, other };

void Frame(Vector2 a = default, Vector2 b = default, bool pickup = false)
{
    foreach (var c in clients)
        c.Step(c == first ? a : c == second ? b : default, pickup);
    room.Step();
    Thread.Sleep(3);
}
void Wait(string name, Func<bool> test)
{
    for (int i=0; i<400 && !test(); i++) Frame();
    if (!test()) throw new Exception("Timeout: " + name);
    Console.WriteLine("PASS " + name);
}
Wait("two isolated worlds", () => first.Players.Count == 2 && second.Players.Count == 2);
if (first.Owner == second.Owner || other.Connected || room.PlayerCount != 2) throw new Exception("Room/identity mismatch");
var bag = room.Objects.Spawn<Inventory>(first.Owner);
var id = bag.Entity.Id;
Wait("spawn and owner-only field", () => first.Objects.Find<Inventory>(id)?.Ammo == 10 &&
    second.Objects.Find<Inventory>(id) is { Ammo:0, Shots:0 });
if (second.SendRpc(id, Inventory.WriteFireRpc) || !first.SendRpc(id, Inventory.WriteFireRpc))
    throw new Exception("RPC ownership failed");
Wait("reliable custom RPC and changed state", () => bag.Shots==1 &&
    first.Objects.Find<Inventory>(id) is { Ammo:9, Shots:1 } &&
    second.Objects.Find<Inventory>(id) is { Ammo:0, Shots:1 });
int ownershipChanges = 0;
first.Objects.OwnershipChanged += (entity, from, to) =>
{
    if (entity == id && from == first.Owner && to == second.Owner) ownershipChanges++;
};
if (room.TransferOwnership(id, Guid.NewGuid()) || !room.TransferOwnership(id, second.Owner))
    throw new Exception("Owner selection failed");
Wait("ownership transfer and removal of private data", () => ownershipChanges == 1 &&
    first.Objects.Find<Inventory>(id)?.Ammo == 0 && second.Objects.Find<Inventory>(id)?.Ammo == 9);
if (first.SendRpc(id, Inventory.WriteFireRpc) || !room.TransferOwnership(id, Guid.Empty))
    throw new Exception("Previous owner retained authority");
Wait("return to server", () => second.Objects.Find<Inventory>(id)?.Ammo == 0);
if (!room.TransferOwnership(id, first.Owner)) throw new Exception("Reassignment failed");
Wait("restore ownership", () => first.Objects.Find<Inventory>(id)?.Ammo == 9);
room.Objects.VisibleTo = (viewer, _) => viewer == first.Owner;
Wait("interest exit", () => second.Objects.Find<Inventory>(id)==null);
room.Objects.VisibleTo = null;
Wait("interest return without mutation", () => second.Objects.Find<Inventory>(id) is { Ammo:0, Shots:1 });
var left = first.Players.Single(p => p.Id == first.Owner).Number == 1 ? first : second;
for (int i=0; i<10; ++i) Frame(pickup:true);
if (!room.CoinAvailable) throw new Exception("Accepted distant request");
var previousTick = room.Tick;
for (int i = 0; i < 6; i++) Frame();
if (!room.History.Raycast(previousTick, left.Owner, Vector2.UnitX, 4, .25f, out var hit, out var distance)
    || hit.Number != 2 || Math.Abs(distance - 2.75f) > .001f ||
    room.History.Raycast(room.Tick + 1, left.Owner, Vector2.UnitX, 4, .25f, out _, out _) ||
    room.History.Raycast(previousTick, left.Owner, -Vector2.UnitX, 4, .25f, out _, out _))
    throw new Exception("Historical hit resolution failed");
int sign = left == first ? 1 : -1;
for (int i=0; i<20; ++i) Frame(new(sign*100,0), new(-sign*100,0));
for (int i=0; i<9; ++i) Frame();
if (room.History.Raycast(previousTick, left.Owner, Vector2.UnitX, 4, .25f, out _, out _))
    throw new Exception("Expired hit history accepted");
Console.WriteLine("PASS lag compensation, direction, future and age limits");
if (room.Players.Any(p => Math.Abs(p.Position.X) > .65f) || !room.CoinAvailable)
    throw new Exception("Invalid motion or stale request");
for (int i=0; i<12; ++i) Frame(pickup:true);
Wait("contested pickup and single award", () => !first.CoinAvailable && !second.CoinAvailable &&
    first.Players.Sum(p=>p.Score)==1 && second.Players.Sum(p=>p.Score)==1 && room.Players.Sum(p=>p.Score)==1);
using var late = new GameClient("127.0.0.1", room.Port, "花园", latency:50, loss:20, types:types);
clients.Add(late);
Wait("late join with loss and delay", () => late.Players.Count == 3 && late.Players.Sum(p=>p.Score)==1 && !late.CoinAvailable);
Wait("late object replay", () => late.Objects.Find<Inventory>(id) is { Ammo:0, Shots:1 });
bag.Entity.Destroy();
Wait("reliable object removal", () => clients.All(c=>c.Objects.Find<Inventory>(id)==null));
using var full = new GameClient("127.0.0.1", room.Port, "花园", types:types);
clients.Add(full);
var winner = first.Players.Single(p=>p.Score==1);
var resume = winner.Id == first.Owner ? first : second;
var stay = resume == first ? second : first;
resume.Disconnect();
Wait("despawn", () => stay.Players.Count == 2 && room.PlayerCount == 2 && stay.Players.All(p=>p.Id!=winner.Id));
for (int i=0; i<6; i++) Frame();
resume.Reconnect();
Wait("resume same owner, score and position", () => resume.Owner == winner.Id &&
    resume.Players.Any(p=>p.Id==winner.Id && p.Score==1 && Vector2.Distance(p.Position,winner.Position)<.01f));
if (full.Connected || other.Connected || room.PlayerCount != 3) throw new Exception("Capacity or room bypass");
for (int i=0; i<140; ++i) Frame();
if (late.SimulatedDrops == 0 || late.ReceivedBytes == 0 || late.SentBytes == 0) throw new Exception("Missing network stats");
Console.WriteLine($"PASS stats, {late.SimulatedDrops} simulated drops, {late.SentBytes}/{late.ReceivedBytes} bytes");
var liveOwner = first.Owner;
first.Reconnect();
Wait("manual reconnect while active", () => first.Connected && first.Owner == liveOwner);
var expired = late.Owner;
late.Disconnect();
for (int i=0; i<120; ++i) Frame();
late.Reconnect();
Wait("expired seat reclaimed with fresh identity", () => late.Connected && late.Owner != expired && stay.Players.Count == 3);

using var load = new GameServer(maxPlayers:16);
var crowd = new List<GameClient>();
try
{
    for (int i=0; i<16; i++) crowd.Add(new("127.0.0.1",load.Port));
    var times = new List<double>();
    for (int i=0; i<300; ++i)
    {
        foreach (var c in crowd) c.Step(i%40 < 20 ? Vector2.UnitX : -Vector2.UnitX);
        long start = Stopwatch.GetTimestamp();
        load.Step();
        if (i>=60) times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        Thread.Sleep(3);
    }
    if (crowd.Any(c=>c.Players.Count!=16 || c.Tick < load.Tick-15) || crowd.Select(c=>c.Owner).Distinct().Count()!=16)
        throw new Exception("Crowd failed to converge");
    times.Sort();
    Console.WriteLine($"PASS 16 clients, 300 accelerated steps, server P95 {times[227]:F3} ms, sent {load.SentBytes}, received {load.ReceivedBytes}");
}
finally { foreach (var c in crowd) c.Dispose(); }

public sealed partial class Inventory : Maxy.Component
{
    [Replicated(OwnerOnly=true)] public int Ammo { get; private set; } = 10;
    [Replicated] public int Shots { get; private set; }
    [ServerRpc(1)] void Fire()
    {
        if (Ammo == 0) return;
        Ammo--;
        Shots++;
    }
}

using System.Diagnostics;
using System.Net;
using System.Numerics;
using LiteNetLib;
using LiteNetLib.Utils;
using Maxy;

// A loopback-only experiment. Each peer has its own World. No editor, renderer or graphics device.
using var serverWorld = new World();
var serverEvents = new EventBasedNetListener();
var server = Local.Start(serverEvents);
var players = new Dictionary<int, Pawn>();
var clients = new List<Client>();
int tick = 0;
serverEvents.ConnectionRequestEvent += request =>
{
    if (players.Count < 2) request.AcceptIfKey(Local.Protocol);
    else request.Reject();
};
serverEvents.PeerConnectedEvent += peer =>
{
    var pawn = serverWorld.CreateEntity("Player").AddComponent<Pawn>();
    players.Add(peer.Id, pawn);
    var welcome = new NetDataWriter();
    welcome.Put(pawn.Entity.Id);
    peer.Send(welcome, DeliveryMethod.ReliableOrdered);
};
serverEvents.PeerDisconnectedEvent += (peer, _) =>
{
    if (players.Remove(peer.Id, out var pawn)) pawn.Entity.Destroy();
};
serverEvents.NetworkReceiveEvent += (peer, data, _, _) =>
{
    // The sender never supplies an entity ID or a position.
    if (data.AvailableBytes == 4 && players.TryGetValue(peer.Id, out var pawn))
    {
        float axis = data.GetFloat();
        if (float.IsFinite(axis)) pawn.Axis = Math.Clamp(axis, -1, 1);
    }
};

void Until(string step, Func<bool> condition)
{
    var start = Stopwatch.StartNew();
    while (!condition())
    {
        if (start.Elapsed.TotalSeconds > 5) throw new Exception("Timeout: " + step);
        server.PollEvents();
        foreach (var client in clients) client.Net.PollEvents();
        Thread.Sleep(1);
    }
    Console.WriteLine("PASS " + step);
}
Client Join()
{
    var client = new Client(server.LocalPort);
    clients.Add(client);
    Until("assigned player " + clients.Count, () => client.Owner != Guid.Empty && players.Count == clients.Count);
    return client;
}
void Advance(int steps)
{
    for (int i = 0; i < steps; i++)
    {
        serverWorld.Tick(1f/60);
        if (++tick % 3 != 0) continue;
        var snapshot = new NetDataWriter();
        snapshot.Put(tick);
        snapshot.Put((byte)players.Count);
        foreach (var player in players.Values)
        {
            snapshot.Put(player.Entity.Id);
            snapshot.Put(player.Transform.Position.X);
            snapshot.Put(player.Score);
        }
        server.SendToAll(snapshot, DeliveryMethod.ReliableOrdered);
    }
    Until($"snapshot {tick}", () => clients.All(c => c.Tick == tick));
    foreach (var client in clients)
    {
        if (client.Scene.Entities.Count != players.Count) throw new Exception("Stale replica");
        foreach (var player in players.Values)
        {
            var replica = client.Scene.Find(player.Entity.Id)?.GetComponent<Pawn>();
            if (replica == null || replica.Score != player.Score || replica.Transform.Position != player.Transform.Position)
                throw new Exception("Divergent replica");
        }
    }
}

try
{
    var first = Join();
    var p1 = serverWorld.Find(first.Owner)!.GetComponent<Pawn>()!;
    p1.Score = 7;
    first.Input(10);
    Until("bounded authoritative input", () => p1.Axis == 1);
    Advance(30);
    var second = Join();
    var p2 = serverWorld.Find(second.Owner)!.GetComponent<Pawn>()!;
    if (first.Owner == second.Owner) throw new Exception("Duplicate owner");
    second.Input(-1);
    Until("independent controls", () => p2.Axis == -1 && p1.Axis == 1);
    Advance(30);
    if (Math.Abs(p1.Transform.Position.X-3) > .001f || Math.Abs(p2.Transform.Position.X+1.5f) > .001f)
        throw new Exception("Unexpected displacement");
    Console.WriteLine("PASS late join, position and score, two clients");
    clients.Remove(second);
    second.Dispose();
    Until("owner cleanup", () => players.Count == 1);
    Advance(3);
    if (first.Scene.Find(second.Owner) != null) throw new Exception("Replica was not removed");
    Console.WriteLine("PASS despawn on remaining client");
}
finally
{
    foreach (var client in clients) client.Dispose();
    server.Stop();
}

sealed class Pawn : Component
{
    public float Axis;
    public int Score;
    public override void Update(float dt) => Transform.Position += Vector3.UnitX * (Axis * 3 * dt);
}

static class Local
{
    public const string Protocol = "Maxy.Loopback.1";
    public static NetManager Start(EventBasedNetListener events)
    {
        var net = new NetManager(events) { AutoRecycle = true, IPv6Enabled = false };
        if (!net.Start(IPAddress.Loopback, IPAddress.IPv6Loopback, 0))
            throw new Exception("Loopback unavailable");
        return net;
    }
}

sealed class Client : IDisposable
{
    public readonly NetManager Net;
    public readonly World Scene = new();
    public Guid Owner { get; private set; }
    public int Tick { get; private set; }

    public Client(int port)
    {
        var events = new EventBasedNetListener();
        events.NetworkReceiveEvent += (_, data, _, _) =>
        {
            // Welcome and full snapshots share one ordered channel in this test.
            if (Owner == Guid.Empty) { Owner = data.GetGuid(); return; }
            Tick = data.GetInt();
            int count = data.GetByte();
            var alive = new HashSet<Guid>();
            for (int i = 0; i < count; i++)
            {
                var id = data.GetGuid();
                alive.Add(id);
                var pawn = Scene.Find(id)?.GetComponent<Pawn>() ?? Scene.CreateEntity("Replica",id).AddComponent<Pawn>();
                pawn.Transform.Position = new(data.GetFloat(),0,0);
                pawn.Score = data.GetInt();
            }
            foreach (var e in Scene.Entities.ToArray()) if (!alive.Contains(e.Id)) e.Destroy();
        };
        Net = Local.Start(events);
        Net.Connect(new IPEndPoint(IPAddress.Loopback,port),Local.Protocol);
    }

    public void Input(float axis)
    {
        var packet = new NetDataWriter();
        packet.Put(axis);
        Net.SendToAll(packet, DeliveryMethod.ReliableOrdered);
    }

    public void Dispose() { Net.Stop(); Scene.Dispose(); }
}

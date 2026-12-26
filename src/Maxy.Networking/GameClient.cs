using System.Net;
using System.Numerics;
using LiteNetLib;
using LiteNetLib.Utils;

namespace Maxy.Networking;

/// <summary>Independent client world. Delay applies to gameplay messages in both directions.
/// Only replaceable movement and snapshots are dropped. Reliable actions keep their order.</summary>
public sealed partial class GameClient : IDisposable
{
    private readonly NetManager net;
    private readonly IPEndPoint endpoint;
    private readonly string key;
    private readonly int delay, loss;
    private readonly World world = new();
    private readonly Dictionary<Guid, RemoteMotion> motions = [];
    private readonly List<PlayerView> views = [];
    private readonly Prediction prediction = new();
    private readonly Queue<(int At, NetDataWriter Writer, DeliveryMethod Method)> outgoing = [];
    private readonly Queue<(int At, Packet Kind, byte[] Data)> incoming = [];
    private readonly NetworkPawn[] decoded = Enumerable.Range(0, 16).Select(_ => new NetworkPawn()).ToArray();
    private NetPeer? peer;
    private Guid ticket;
    private int frame, sequence, lastReceived;
    private bool disposed;

    public NetworkObjects Objects { get; }
    public int Tick { get; private set; }
    public Guid Owner { get; private set; }
    public bool Connected => Owner != Guid.Empty && Tick > 0;
    public bool CoinAvailable { get; private set; }
    public Vector2 CoinPosition { get; private set; }
    public IReadOnlyList<PlayerView> Players => views;
    public int Corrections => prediction.Corrections;
    public int Ping => (peer?.Ping ?? 0) + delay * 2000 / Motor.TickRate;
    public long SentBytes => net.Statistics.BytesSent;
    public long ReceivedBytes => net.Statistics.BytesReceived;
    public int SimulatedDrops { get; private set; }

    public GameClient(string host, int port, string room = "Maxy", int latency = 0, int loss = 0, NetworkTypes? types = null, ConnectionPlan? plan = null)
    {
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        if (latency is < 0 or > 500) throw new ArgumentOutOfRangeException(nameof(latency));
        if (loss is < 0 or > 30) throw new ArgumentOutOfRangeException(nameof(loss));
        var address = host == "localhost" ? IPAddress.Loopback : IPAddress.Parse(host);
        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            throw new ArgumentException("需要 IPv4 地址。", nameof(host));
        endpoint = new(address, port);
        var registry = types?.Freeze() ?? new NetworkTypes();
        Objects = new(registry, false);
        key = Protocol.Key(room) + "/" + registry.Signature;
        delay = (int)Math.Round(latency * Motor.TickRate / 1000d);
        this.loss = loss;
        var events = new EventBasedNetListener();
        net = Protocol.Transport(events);
        events.PeerConnectedEvent += connected =>
        {
            if (connected != peer) return;
            var hello = Protocol.Start(Packet.Join);
            hello.Put(ticket);
            connected.Send(hello, DeliveryMethod.ReliableOrdered);
        };
        events.PeerDisconnectedEvent += (gone, _) =>
        {
            if (gone != peer) return;
            peer = null;
            ClearWorld();
        };
        events.NetworkReceiveEvent += (sender, data, _, _) =>
        {
            if (sender != peer || data.AvailableBytes < 1) return;
            var kind = (Packet)data.GetByte();
            if (kind == Packet.Welcome && data.AvailableBytes == 32)
            {
                Owner = data.GetGuid();
                ticket = data.GetGuid();
            }
            else if (Owner != Guid.Empty && kind is Packet.MapOffer or Packet.MapCommit or Packet.MapPrefetch)
                HandleMap(kind, data);
            else if (kind == Packet.Expired && Owner == Guid.Empty && ticket != Guid.Empty)
            {
                ticket = default;
                var fresh = Protocol.Start(Packet.Join);
                fresh.Put(ticket);
                sender.Send(fresh, DeliveryMethod.ReliableOrdered);
            }
            else if (Owner != Guid.Empty && kind is Packet.State or Packet.Destroy or Packet.Rpc or Packet.Snapshot)
            {
                if (kind == Packet.Snapshot && Drop()) return;
                if (delay == 0) Apply(kind, data);
                else incoming.Enqueue((frame + delay, kind, data.GetRemainingBytes()));
            }
        };
        if (!net.Start(IPAddress.IsLoopback(address) ? IPAddress.Loopback : IPAddress.Any, IPAddress.IPv6Loopback, 0))
            throw new IOException("无法创建客户端 UDP 端口。");
        try { if (plan == null) Reconnect(); else PlanRoute(plan, events); }
        catch { Dispose(); throw; }
    }

    private bool Drop()
    {
        if (loss == 0 || Random.Shared.Next(100) >= loss) return false;
        SimulatedDrops++;
        return true;
    }

    private void ClearWorld()
    {
        Owner = default;
        PendingMap = null;
        UpcomingMap = null;
        MapName = null;
        MapRevision = 0;
        acknowledgedMap = 0;
        ClearMapState();
    }

    private void ClearMapState()
    {
        CoinAvailable = false;
        sequence = Tick = 0;
        foreach (var entity in world.Entities.ToArray()) entity.Destroy();
        Objects.Clear();
        incoming.Clear();
        outgoing.Clear();
        views.Clear();
        motions.Clear();
        prediction.Reset(default);
    }

    public void Disconnect()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        CancelNegotiation();
        peer?.Disconnect();
        peer = null;
        ClearWorld();
    }

    public void Reconnect()
    {
        Disconnect();
        peer = net.Connect(directTarget ?? endpoint, key);
    }

    public bool SendRpc(Guid id, Action<NetDataWriter> encode)
    {
        if (!Connected || Objects.OwnerOf(id) != Owner) return false;
        var packet = Protocol.Start(Packet.Rpc);
        packet.Put(id);
        encode(packet);
        outgoing.Enqueue((frame + delay, packet, DeliveryMethod.ReliableOrdered));
        return true;
    }

    public void Step(Vector2 input, bool pickup = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        frame++;
        net.PollEvents();
        PollRoute();
        while (incoming.TryPeek(out var message) && message.At <= frame)
            Apply(message.Kind, new NetDataReader(incoming.Dequeue().Data));
        if (!Connected || peer == null) return;
        if (!Motor.Finite(input)) input = default;
        prediction.Push(new(++sequence, input));
        if (!Drop())
        {
            var move = Protocol.Start(Packet.Move);
            move.Put(MapRevision);
            move.Put(sequence);
            move.Put(input.X);
            move.Put(input.Y);
            outgoing.Enqueue((frame + delay, move, DeliveryMethod.Sequenced));
        }
        if (pickup)
        {
            var action = Protocol.Start(Packet.Action);
            NetworkPawn.WritePickupRpc(action);
            outgoing.Enqueue((frame + delay, action, DeliveryMethod.ReliableOrdered));
        }
        while (outgoing.TryPeek(out var next) && next.At <= frame)
        {
            outgoing.Dequeue();
            peer.Send(next.Writer, next.Method);
        }
        views.Clear();
        foreach (var entity in world.Entities)
        {
            var pawn = entity.GetComponent<NetworkPawn>()!;
            var position = entity.Id == Owner ? prediction.Position :
                motions[entity.Id].Sample(Tick + frame - lastReceived - 4);
            entity.Transform.Position = new(position.X, 0, position.Y);
            views.Add(new(entity.Id, pawn.Number, position, pawn.Score));
        }
        world.Tick(1f / Motor.TickRate);
        Objects.Tick();
    }

    private void Apply(Packet kind, NetDataReader data)
    {
        if (kind != Packet.Snapshot) { Objects.Apply(kind, data, Owner); return; }
        if (!MapReady || data.AvailableBytes < 18 || data.GetInt() != MapRevision) return;
        int tick = data.GetInt();
        if (tick <= Tick) return;
        bool coin = data.GetBool();
        Vector2 at = new(data.GetFloat(), data.GetFloat());
        int count = data.GetByte();
        if (!Motor.Finite(at) || count is < 1 or > 16) return;
        Span<Guid> ids = stackalloc Guid[count];
        for (int i = 0; i < count; i++)
        {
            if (data.AvailableBytes < 16) return;
            Guid id = data.GetGuid();
            if (id == Guid.Empty || ids[..i].Contains(id) ||
                !decoded[i].TryReadSnapshot(data, id == Owner)) return;
            ids[i] = id;
        }
        if (data.AvailableBytes != 0 || !ids.Contains(Owner)) return;

        // Apply only complete, validated snapshots. Absence represents authoritative despawn.
        foreach (var id in motions.Keys)
            if (!ids.Contains(id)) { world.Find(id)!.Destroy(); motions.Remove(id); }
        for (int i = 0; i < count; i++)
        {
            var id = ids[i];
            var target = world.Find(id)?.GetComponent<NetworkPawn>() ??
                world.CreateEntity($"Player {decoded[i].Number}", id).AddComponent<NetworkPawn>();
            target.Number = decoded[i].Number;
            target.Position = decoded[i].Position;
            target.Score = decoded[i].Score;
            target.Acknowledged = decoded[i].Acknowledged;
            if (id == Owner)
            {
                if (Tick == 0) prediction.Reset(target.Position);
                prediction.Reconcile(target.Acknowledged, target.Position);
            }
            else
            {
                if (!motions.TryGetValue(id, out var motion)) motions.Add(id, motion = new());
                motion.Receive(tick, target.Position);
            }
        }
        CoinAvailable = coin;
        CoinPosition = at;
        Tick = tick;
        lastReceived = frame;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        net.Stop();
        Objects.Dispose();
        world.Dispose();
    }
}

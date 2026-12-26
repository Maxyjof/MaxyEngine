using System.Net;
using System.Numerics;
using LiteNetLib;
using LiteNetLib.Utils;

namespace Maxy.Networking;

/// <summary>One room, one world. Call Step on the owner thread at 60 Hz.</summary>
public sealed partial class GameServer : IDisposable
{
    private sealed class Seat(NetworkPawn pawn)
    {
        public readonly NetworkPawn Pawn = pawn;
        public NetPeer? Peer;
        public int MapDeadline;
        public bool Loaded;
        public int Expires;
        public MoveInput Latest;
        public int LastInput;
    }

    private readonly NetManager net;
    private readonly NetDataWriter snapshot = new();
    private readonly Dictionary<Guid, Seat> seats = [];
    private readonly Dictionary<NetPeer, Seat> active = [];
    private readonly Dictionary<NetPeer, int> joining = [];
    private readonly int capacity, grace;
    private readonly World world = new();
    private readonly List<PlayerView> views = [];
    private bool disposed;

    public NetworkObjects Objects { get; }
    public NetworkProfiler? Profiler { get => Objects.Profiler; set => Objects.Profiler = value; }
    private readonly List<(NetPeer, Guid)> recipients = [];
    public int Port => net.LocalPort;
    public int PlayerCount => active.Count;
    public int Tick { get; private set; }
    public bool CoinAvailable { get; private set; } = true;
    public Vector2 CoinPosition => new(0, 2.5f);
    public IReadOnlyList<PlayerView> Players => views;
    public long SentBytes => net.Statistics.BytesSent;
    public long ReceivedBytes => net.Statistics.BytesReceived;

    public GameServer(int port = 0, string room = "Maxy", int maxPlayers = 8, bool lan = false, int reconnectTicks = 300, NetworkTypes? types = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(reconnectTicks);
        if (maxPlayers is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(maxPlayers));
        if (port is < 0 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        capacity = maxPlayers;
        grace = reconnectTicks;
        var registry = types?.Freeze() ?? new NetworkTypes();
        prefabs = registry.Prefabs;
        Objects = new(registry, true);
        string key = Protocol.Key(room) + "/" + registry.Signature;
        var events = new EventBasedNetListener();
        net = Protocol.Transport(events);
        routeEvents = events;
        events.ConnectionRequestEvent += request =>
        {
            if (joining.Count + active.Count >= capacity + 4) request.Reject();
            else request.AcceptIfKey(key);
        };
        events.PeerConnectedEvent += peer => joining[peer] = Tick + 180;
        events.PeerDisconnectedEvent += (peer, _) =>
        {
            joining.Remove(peer);
            if (!active.Remove(peer, out var seat)) return;
            Objects.Forget(seat.Pawn.Entity.Id);
            seat.Peer = null;
            seat.Expires = Tick + grace;
            seat.Pawn.PickupRequested = false;
        };
        events.NetworkReceiveEvent += (peer, data, _, _) => Receive(peer, data);
        if (!net.Start(lan ? IPAddress.Any : IPAddress.Loopback, IPAddress.IPv6Loopback, port))
            throw new IOException("无法绑定联机服务器 UDP 端口。");
    }

    private void Join(NetPeer peer, Guid token)
    {
        if (!joining.Remove(peer)) return;
        if (token == Guid.Empty)
        {
            if (seats.Count >= capacity) { peer.Disconnect(); return; }
            int number = 1;
            while (seats.Values.Any(s => s.Pawn.Number == number)) number++;
            var pawn = world.CreateEntity($"Player {number}").AddComponent<NetworkPawn>();
            pawn.Number = number;
            int side = (number & 1) == 1 ? -1 : 1;
            pawn.Position = number <= 2 ? new(side * 1.5f, 2.5f) : new(side * 2, 2.5f - (number - 1) / 2);
            pawn.SyncTransform();
            token = Guid.NewGuid();
            seats.Add(token, new(pawn));
        }
        if (!seats.Remove(token, out var seat))
        {
            // The former server or reservation is gone. Explicitly offer a fresh join.
            var expired = Protocol.Start(Packet.Expired);
            peer.Send(expired, DeliveryMethod.ReliableOrdered);
            Profiler?.Sent(Packet.Expired, expired.Length);
            joining[peer] = Tick + 180;
            return;
        }
        // A successful resume rotates the private ticket. A late disconnect from the
        // former connection must not remove the replacement connection.
        if (seat.Peer is { } old)
        {
            active.Remove(old);
            old.Disconnect();
        }
        token = Guid.NewGuid();
        seats.Add(token, seat);
        seat.Peer = peer;
        seat.Latest = default;
        seat.Pawn.Acknowledged = 0;
        seat.Pawn.PickupRequested = false;
        active.Add(peer, seat);
        var welcome = Protocol.Start(Packet.Welcome);
        welcome.Put(seat.Pawn.Entity.Id);
        welcome.Put(token);
        peer.Send(welcome, DeliveryMethod.ReliableOrdered);
        Profiler?.Sent(Packet.Welcome, welcome.Length);
        if (MapRevision != 0) OfferMap(peer, seat);
        else Objects.Sync([(peer, seat.Pawn.Entity.Id)], initial: true);
    }

    private void Receive(NetPeer peer, NetDataReader data)
    {
        if (data.AvailableBytes < 1) return;
        var kind = (Packet)data.GetByte();
        if (Profiler != null)
        {
            active.TryGetValue(peer, out var player);
            if ((kind is Packet.Action or Packet.Move) && player != null)
                Profiler.Received(kind, data.AvailableBytes + 1, player.Pawn.Entity.Id, nameof(NetworkPawn));
            else if (kind != Packet.Rpc || data.AvailableBytes < 16 || player?.MapDeadline != 0)
                Profiler.Received(kind, data.AvailableBytes + 1);
        }
        if (kind == Packet.Join && data.AvailableBytes == 16) { Join(peer, data.GetGuid()); return; }
        if (!active.TryGetValue(peer, out var seat)) return;
        if (kind == Packet.MapReady)
        {
            if (seat.MapDeadline != 0 && data.AvailableBytes == 4 && data.GetInt() == MapRevision)
                seat.Loaded = true;
            return;
        }
        if (seat.MapDeadline != 0) return;
        if (kind == Packet.Rpc) { Objects.Invoke(seat.Pawn.Entity.Id, data); return; }
        if (kind == Packet.Action)
        {
            seat.Pawn.TryInvokeServerRpc(data, isOwner: true);
            return;
        }
        if (kind != Packet.Move || data.AvailableBytes != 16 || data.GetInt() != MapRevision) return;
        int sequence = data.GetInt();
        var axis = new Vector2(data.GetFloat(), data.GetFloat());
        if (sequence <= seat.Latest.Sequence || !Motor.Finite(axis)) return;
        seat.Latest = new(sequence, axis);
        seat.LastInput = Tick;
    }

    public void Step()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        Tick++;
        net.PollEvents();
        PollOffers();
        foreach (var pair in joining)
            if (pair.Value <= Tick) { joining.Remove(pair.Key); pair.Key.Disconnect(); }
        foreach (var pair in seats)
            if (pair.Value.Peer == null && pair.Value.Expires <= Tick)
            {
                Objects.Retire(pair.Value.Pawn.Entity.Id);
                pair.Value.Pawn.Entity.Destroy();
                seats.Remove(pair.Key);
            }
        if (MapRevision != 0 && !AdvanceMap()) return;
        NetworkPawn? winner = null;
        float best = .7f * .7f;
        foreach (var seat in active.Values)
        {
            if (seat.MapDeadline != 0) continue;
            var pawn = seat.Pawn;
            // At most one movement step per server tick, independent of packet rate.
            if (Tick - seat.LastInput < 6)
                pawn.Position = Motor.Step(pawn.Position, seat.Latest.Direction);
            pawn.Acknowledged = seat.Latest.Sequence;
            pawn.SyncTransform();
            if (!pawn.PickupRequested) continue;
            pawn.PickupRequested = false;
            float distance = Vector2.DistanceSquared(pawn.Position, CoinPosition);
            if (!CoinAvailable || distance > best || (distance == best && winner != null && winner.Number < pawn.Number)) continue;
            winner = pawn;
            best = distance;
        }
        if (winner != null) { winner.Score++; CoinAvailable = false; }
        world.Tick(1f / Motor.TickRate);
        views.Clear();
        foreach (var seat in active.Values)
        {
            if (seat.MapDeadline != 0) continue;
            var p = seat.Pawn;
            views.Add(new(p.Entity.Id, p.Number, p.Position, p.Score));
        }
        History.Record(Tick, views);
        Objects.Tick();
        if (Tick % 3 == 0)
        {
            recipients.Clear();
            foreach (var (peer, owner) in active)
            {
                if (owner.MapDeadline != 0) continue;
                recipients.Add((peer, owner.Pawn.Entity.Id));
                SendSnapshot(peer, owner);
            }
            Objects.Sync(recipients);
        }
    }

    private void SendSnapshot(NetPeer peer, Seat owner)
    {
        var writer = snapshot;
        writer.Reset();
        writer.Put((byte)Packet.Snapshot);
        writer.Put(MapRevision);
        writer.Put(Tick);
        writer.Put(CoinAvailable);
        writer.Put(CoinPosition.X);
        writer.Put(CoinPosition.Y);
        writer.Put((byte)views.Count);
        Profiler?.Sent(Packet.Snapshot, writer.Length);
        foreach (var seat in active.Values)
        {
            if (seat.MapDeadline != 0) continue;
            int offset = writer.Length;
            writer.Put(seat.Pawn.Entity.Id);
            seat.Pawn.WriteSnapshot(writer, seat == owner);
            Profiler?.Sent(Packet.Snapshot, writer.Length - offset, seat.Pawn.Entity.Id, nameof(NetworkPawn));
        }
        peer.Send(writer, DeliveryMethod.Sequenced);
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

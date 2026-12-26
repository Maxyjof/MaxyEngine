using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using LiteNetLib.Utils;

namespace Maxy.Networking;

/// <summary>Issued separately to each participant over a trusted control channel.</summary>
public sealed record ConnectionPlan(IPEndPoint Coordinator, Guid Invitation, int DirectTimeoutMs = 1600)
{
    internal ConnectionPlan Snapshot()
    {
        if (Invitation == Guid.Empty || !Accept(Coordinator, IPAddress.IsLoopback(Coordinator.Address)))
            throw new ArgumentException("Invalid introduction plan.");
        if (DirectTimeoutMs is < 200 or > 10000) throw new ArgumentOutOfRangeException(nameof(DirectTimeoutMs));
        return this with { Coordinator = new(Coordinator.Address, Coordinator.Port) };
    }

    internal static bool Accept(IPEndPoint endpoint, bool local)
    {
        if (endpoint.Port == 0 || endpoint.AddressFamily != AddressFamily.InterNetwork) return false;
        if (local) return endpoint.Address.Equals(IPAddress.Loopback);
        var ip = endpoint.Address.GetAddressBytes();
        return ip[3] is not (0 or 255) &&
            (ip[0] == 10 || ip[0] == 172 && ip[1] is >= 16 and <= 31 || ip[0] == 192 && ip[1] == 168);
    }
}

public enum ConnectionPath { Direct, Negotiating, Relay }

/// <summary>Short-lived IPv4 endpoint exchange. No client-supplied destination is forwarded.</summary>
public sealed class Rendezvous : IDisposable
{
    private sealed class Registration(Guid invitation, long expiry)
    {
        public Guid Invitation => invitation;
        public long Expiry => expiry;
        public IPEndPoint? Source;
        public long LastReply;
        public Registration Partner = null!;
    }

    private readonly Dictionary<Guid, Registration> registrations = [];
    private readonly NetManager net;
    private readonly IPEndPoint address;
    private readonly bool local;
    public int Port => net.LocalPort;

    public Rendezvous(IPAddress? bind = null, int port = 0)
    {
        bind ??= IPAddress.Loopback;
        local = IPAddress.IsLoopback(bind);
        if (!ConnectionPlan.Accept(new(bind, 1), local)) throw new ArgumentException("Choose loopback or a private IPv4 interface.");
        var events = new EventBasedNetListener();
        net = Protocol.Transport(events);
        net.UnconnectedMessagesEnabled = true;
        events.NetworkReceiveUnconnectedEvent += Receive;
        if (!net.Start(bind, IPAddress.IPv6Loopback, port)) throw new IOException("Cannot bind rendezvous UDP port.");
        address = new(bind, Port);
    }

    public (ConnectionPlan Host, ConnectionPlan Client) Issue(int directTimeoutMs = 1600)
    {
        if (registrations.Count >= 128) throw new InvalidOperationException("Too many pending introductions.");
        ConnectionPlan NewPlan() => new ConnectionPlan(address, Guid.NewGuid(), directTimeoutMs).Snapshot();
        var host = NewPlan();
        var client = NewPlan();
        long expiry = Environment.TickCount64 + 15000;
        var a = new Registration(host.Invitation, expiry);
        var b = new Registration(client.Invitation, expiry);
        a.Partner = b;
        b.Partner = a;
        registrations.Add(a.Invitation, a);
        registrations.Add(b.Invitation, b);
        return (host, client);
    }

    private void Receive(IPEndPoint source, NetPacketReader packet, UnconnectedMessageType type)
    {
        long now = Environment.TickCount64;
        if (packet.AvailableBytes != 16 || !registrations.TryGetValue(packet.GetGuid(), out var seat) ||
            now >= seat.Expiry || !ConnectionPlan.Accept(source, local) ||
            seat.Source != null && !source.Equals(seat.Source) || seat.Partner.Source?.Equals(source) == true) return;
        seat.Source ??= new(source.Address, source.Port);
        if (seat.Partner.Source == null || now - seat.LastReply < 80) return;
        Reply(seat, now);
        Reply(seat.Partner, now);
    }

    private void Reply(Registration seat, long now)
    {
        seat.LastReply = now;
        var other = seat.Partner.Source!;
        var reply = new NetDataWriter();
        reply.Put(seat.Invitation);
        reply.Put(other.Address.GetAddressBytes());
        reply.Put((ushort)other.Port);
        net.SendUnconnectedMessage(reply, seat.Source!);
    }

    public void Step()
    {
        net.PollEvents();
        long now = Environment.TickCount64;
        foreach (var pair in registrations)
            if (pair.Value.Expiry <= now) registrations.Remove(pair.Key);
    }

    public void Dispose() => net.Stop();
}

internal sealed class Introduction(ConnectionPlan plan)
{
    private readonly long deadline = Environment.TickCount64 + plan.DirectTimeoutMs;
    private readonly byte[] request = plan.Invitation.ToByteArray();
    private long nextSend;
    public IPEndPoint? Target { get; private set; }

    public void Receive(IPEndPoint source, NetPacketReader packet, UnconnectedMessageType type)
    {
        if (Target != null || !source.Equals(plan.Coordinator) || packet.AvailableBytes != 22 ||
            !packet.RawData.AsSpan(packet.UserDataOffset, 16).SequenceEqual(request)) return;
        var payload = packet.RawData.AsSpan(packet.UserDataOffset + 16, 6);
        var endpoint = new IPEndPoint(new IPAddress(payload[..4]), BinaryPrimitives.ReadUInt16LittleEndian(payload[4..]));
        if (ConnectionPlan.Accept(endpoint, IPAddress.IsLoopback(source.Address)) && !endpoint.Equals(source))
            Target = endpoint;
    }

    public bool Advance(NetManager net, bool host)
    {
        long now = Environment.TickCount64;
        if (now >= deadline) return false;
        if (now < nextSend) return true;
        nextSend = now + 100;
        if (Target == null) net.SendUnconnectedMessage(request, plan.Coordinator);
        else if (host) net.SendUnconnectedMessage("Maxy/intro"u8, Target);
        return true;
    }
}

public sealed partial class GameClient
{
    private Introduction? negotiation;
    private EventBasedNetListener? routeEvents;
    private IPEndPoint? directTarget;
    public ConnectionPath Path { get; private set; } = ConnectionPath.Direct;

    private void PlanRoute(ConnectionPlan plan, EventBasedNetListener events)
    {
        if (!ConnectionPlan.Accept(endpoint, IPAddress.IsLoopback(plan.Coordinator.Address)))
            throw new ArgumentException("Relay and coordinator must both be loopback or both on the trusted LAN.");
        negotiation = new(plan.Snapshot());
        routeEvents = events;
        net.UnconnectedMessagesEnabled = true;
        events.NetworkReceiveUnconnectedEvent += negotiation.Receive;
        Path = ConnectionPath.Negotiating;
    }

    private void CancelNegotiation()
    {
        if (negotiation == null) return;
        routeEvents!.NetworkReceiveUnconnectedEvent -= negotiation.Receive;
        net.UnconnectedMessagesEnabled = false;
        negotiation = null;
        Path = directTarget == null ? ConnectionPath.Relay : ConnectionPath.Direct;
    }

    private void PollRoute()
    {
        if (negotiation == null) return;
        // Wait for a server-issued identity. An introduction does not establish a game session.
        if (Owner != Guid.Empty) { CancelNegotiation(); return; }
        if (!negotiation.Advance(net, false))
        {
            directTarget = null;
            Reconnect();
        }
        else if (directTarget == null && negotiation.Target is { } target)
        {
            directTarget = target;
            peer = net.Connect(target, key);
        }
    }
}

public sealed partial class GameServer
{
    private readonly EventBasedNetListener routeEvents;
    private readonly List<Introduction> offers = [];

    public void Offer(ConnectionPlan plan)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (offers.Count >= 16) throw new InvalidOperationException("Too many pending introductions.");
        var offer = new Introduction(plan.Snapshot());
        offers.Add(offer);
        net.UnconnectedMessagesEnabled = true;
        routeEvents.NetworkReceiveUnconnectedEvent += offer.Receive;
    }

    private void PollOffers()
    {
        for (int i = offers.Count - 1; i >= 0; i--)
        {
            var offer = offers[i];
            if (offer.Advance(net, true)) continue;
            routeEvents.NetworkReceiveUnconnectedEvent -= offer.Receive;
            offers.RemoveAt(i);
            if (offers.Count == 0) net.UnconnectedMessagesEnabled = false;
        }
    }
}

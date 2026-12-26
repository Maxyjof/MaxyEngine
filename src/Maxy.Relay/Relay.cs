using System.Net;
using System.Net.Sockets;

/// <summary>One connected upstream socket per client. No routing data is read from game packets.</summary>
sealed class Relay : IDisposable
{
    private sealed class Route(IPEndPoint client, Socket upstream, long now)
    {
        public readonly IPEndPoint Client = client;
        public readonly Socket Upstream = upstream;
        public long LastInput = now;
        private long window = now;
        private int packets;

        // Bound each client's combined traffic, including retries and upstream responses.
        public bool Accept(long time)
        {
            if (time - window >= 1000) { window = time; packets = 0; }
            return ++packets <= 512;
        }
    }

    private readonly Options options;
    private readonly Socket listener = Datagram();
    private readonly Dictionary<IPEndPoint, Route> clients = [];
    private readonly Dictionary<Socket, Route> replies = [];
    private readonly List<Socket> readable = new(65);
    private readonly List<Route> stale = new(64);
    private readonly byte[] packet = new byte[2049];
    public int Port { get; }
    public long Forwarded { get; private set; }
    public long Dropped { get; private set; }
    public long Expired { get; private set; }

    private static Socket Datagram() => new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
        { ExclusiveAddressUse = true, Blocking = false };

    public Relay(Options options)
    {
        this.options = options;
        try
        {
            listener.Bind(new IPEndPoint(options.Lan ? IPAddress.Any : IPAddress.Loopback, options.Listen));
            Port = ((IPEndPoint)listener.LocalEndPoint!).Port;
            if (Port == options.Upstream.Port) throw new ArgumentException("Choose a different relay port.");
        }
        catch { listener.Dispose(); throw; }
    }

    public void Pump()
    {
        readable.Clear();
        readable.Add(listener);
        readable.AddRange(replies.Keys);
        Socket.Select(readable, null, null, 100_000);
        long now = Environment.TickCount64;
        stale.Clear();
        foreach (var route in clients.Values)
            if (now - route.LastInput >= options.Idle * 1000) stale.Add(route);
        foreach (var route in stale)
        {
            clients.Remove(route.Client);
            replies.Remove(route.Upstream);
            route.Upstream.Dispose();
            Expired++;
        }

        // Read once per ready socket so that a busy client cannot starve replies or shutdown.
        foreach (var socket in readable)
        {
            try
            {
                if (socket == listener) ForwardInput(now);
                else if (replies.TryGetValue(socket, out var route))
                {
                    int length = socket.Receive(packet);
                    if (length is < 1 or > 2048 || !route.Accept(now)) { Dropped++; continue; }
                    listener.SendTo(packet.AsSpan(0, length), route.Client);
                    Forwarded++;
                }
            }
            catch (SocketException)
            {
                // Datagrams may be oversized, dropped or refused. Never retry on another endpoint.
                Dropped++;
            }
        }
    }

    private void ForwardInput(long now)
    {
        EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
        int length = listener.ReceiveFrom(packet, ref sender);
        var client = (IPEndPoint)sender;
        if (length is < 1 or > 2048 || client.Port == 0 || client.Equals(options.Upstream) ||
            !Options.Allowed(client.Address, options.Lan))
        {
            Dropped++;
            return;
        }
        if (!clients.TryGetValue(client, out var route))
        {
            if (clients.Count >= options.Capacity) { Dropped++; return; }
            var socket = Datagram();
            try { socket.Connect(options.Upstream); }
            catch { socket.Dispose(); throw; }
            route = new Route(client, socket, now);
            clients.Add(client, route);
            replies.Add(socket, route);
        }
        if (!route.Accept(now)) { Dropped++; return; }
        route.LastInput = now;
        route.Upstream.Send(packet.AsSpan(0, length));
        Forwarded++;
    }

    public void Dispose()
    {
        foreach (var socket in replies.Keys) socket.Dispose();
        listener.Dispose();
    }
}

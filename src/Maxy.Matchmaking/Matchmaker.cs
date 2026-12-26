using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Maxy.Networking;

namespace Maxy.Matchmaking;

/// <summary>Pass only to the authenticated player over a confidential channel. Never log Secret.</summary>
public sealed class MatchTicket(string room, string secret, DateTimeOffset expires)
{
    public string Room { get; } = room;
    public string Secret { get; } = secret;
    public DateTimeOffset Expires { get; } = expires;
}

/// <summary>Trusted host API. Each group gets a private loopback simulation behind one TLS listener.</summary>
public sealed class Matchmaker : IAsyncDisposable
{
    private sealed record Waiter(string Pool, string Player, TaskCompletionSource<MatchTicket> Ready);
    private sealed class Room(string name, GameServer server, INetworkGame? game) : IDisposable
    {
        public string Name => name;
        public GameServer Server => server;
        public int Remaining;
        public readonly CancellationTokenSource Stop = new();
        public void Step() { server.Step(); game?.ServerStep(server); }
        public void Dispose()
        {
            Stop.Cancel();
            Stop.Dispose();
            server.Dispose();
            (game as IDisposable)?.Dispose();
        }
    }
    private sealed record Permit(Room Room, string Player, DateTimeOffset Until);

    private readonly Lock gate = new();
    private readonly HashSet<string> players = new(StringComparer.Ordinal);
    private readonly List<Waiter> waiting = [];
    private readonly Dictionary<string, Permit> tickets = new(StringComparer.Ordinal);
    private readonly List<Room> rooms = [];
    private readonly CancellationTokenSource stop = new();
    private readonly TcpListener listener;
    private readonly Task simulation, accept;
    private readonly int teamSize, roomLimit;
    private readonly TimeSpan lifetime;
    private readonly Func<INetworkGame>? gameFactory;
    private bool disposed;
    public int Port { get; }
    public int Rooms { get { lock (gate) return rooms.Count; } }
    public int Waiting { get { lock (gate) return waiting.Count; } }

    public Matchmaker(X509Certificate2 certificate, int playersPerRoom = 2, int maxRooms = 16,
        TimeSpan? ticketLifetime = null, IPEndPoint? listen = null, Func<INetworkGame>? gameFactory = null)
    {
        if (!certificate.HasPrivateKey) throw new ArgumentException("A server certificate with a private key is required.");
        if (playersPerRoom is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(playersPerRoom));
        if (maxRooms is < 1 or > 64) throw new ArgumentOutOfRangeException(nameof(maxRooms));
        lifetime = ticketLifetime ?? TimeSpan.FromSeconds(30);
        if (lifetime.TotalSeconds is < 1 or > 120) throw new ArgumentOutOfRangeException(nameof(ticketLifetime));
        (teamSize, roomLimit, this.gameFactory) = (playersPerRoom, maxRooms, gameFactory);
        listener = new TcpListener(listen ?? new(IPAddress.Loopback, 0));
        listener.Start(64);
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        accept = AcceptAsync(certificate);
        simulation = RunAsync();
    }

    /// <summary>Player identity must come from a verified backend principal. Cancellation withdraws a waiting entry.</summary>
    public async Task<MatchTicket> EnqueueAsync(string pool, string playerId, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pool);
        ArgumentException.ThrowIfNullOrWhiteSpace(playerId);
        if (pool.Length > 64 || playerId.Length > 128) throw new ArgumentException("Match key too long.");
        var request = new Waiter(pool, playerId, new(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            cancellation.ThrowIfCancellationRequested();
            if (waiting.Count >= 512 || !players.Add(playerId))
                throw new InvalidOperationException("Queue full or player already registered.");
            waiting.Add(request);
        }
        using var registration = cancellation.Register(() =>
        {
            lock (gate)
            {
                if (!waiting.Remove(request)) return;
                players.Remove(playerId);
                request.Ready.TrySetCanceled(cancellation);
            }
        });
        return await request.Ready.Task.ConfigureAwait(false);
    }

    private void Match()
    {
        while (rooms.Count < roomLimit && waiting.Count >= teamSize)
        {
            var group = waiting.GroupBy(w => w.Pool).FirstOrDefault(q => q.Count() >= teamSize);
            if (group == null) return;
            var batch = group.Take(teamSize).ToArray();
            foreach (var w in batch) waiting.Remove(w);
            var name = "M" + Convert.ToHexString(RandomNumberGenerator.GetBytes(10));
            var secrets = batch.Select(_ => Convert.ToHexString(RandomNumberGenerator.GetBytes(32))).ToArray();
            var until = DateTimeOffset.UtcNow + lifetime;
            INetworkGame? game = null;
            Room room;
            try
            {
                game = gameFactory?.Invoke();
                var types = new NetworkTypes();
                game?.Register(types);
                room = new Room(name, new GameServer(room: name, maxPlayers: teamSize, types: types), game)
                    { Remaining = teamSize };
            }
            catch (Exception ex)
            {
                (game as IDisposable)?.Dispose();
                foreach (var w in batch) { players.Remove(w.Player); w.Ready.SetException(ex); }
                continue;
            }
            rooms.Add(room);
            for (int i = 0; i < batch.Length; i++)
            {
                tickets.Add(secrets[i], new(room, batch[i].Player, until));
                batch[i].Ready.SetResult(new(name, secrets[i], until));
            }
        }
    }

    private void Release(Permit permit)
    {
        players.Remove(permit.Player);
        permit.Room.Remaining--;
    }

    private async Task RunAsync()
    {
        using var clock = new PeriodicTimer(TimeSpan.FromSeconds(1d / Motor.TickRate));
        try
        {
            while (await clock.WaitForNextTickAsync(stop.Token).ConfigureAwait(false))
            {
                lock (gate)
                {
                    if (disposed) return;
                    var now = DateTimeOffset.UtcNow;
                    foreach (var (secret, permit) in tickets)
                        if (permit.Until <= now) { tickets.Remove(secret); Release(permit); }
                    for (int i = rooms.Count - 1; i >= 0; --i)
                    {
                        var room = rooms[i];
                        if (room.Remaining > 0)
                        {
                            try { room.Step(); continue; }
                            catch (Exception e)
                            {
                                Console.Error.WriteLine($"Room {room.Name} stopped ({e.GetType().Name}).");
                                foreach (var (secret, p) in tickets)
                                    if (p.Room == room) { tickets.Remove(secret); Release(p); }
                            }
                        }
                        rooms.RemoveAt(i);
                        room.Dispose();
                    }
                    Match();
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }

    private async Task AcceptAsync(X509Certificate2 certificate)
    {
        var active = new List<Task>();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stop.Token).ConfigureAwait(false);
                active.RemoveAll(t => t.IsCompleted);
                if (active.Count >= teamSize * roomLimit + 16) { client.Dispose(); continue; }
                active.Add(ServeAsync(client, certificate));
            }
        }
        catch (Exception e) when (stop.IsCancellationRequested && e is OperationCanceledException or SocketException or ObjectDisposedException) { }
        finally { await Task.WhenAll(active).ConfigureAwait(false); }
    }

    private async Task ServeAsync(TcpClient client, X509Certificate2 certificate)
    {
        Permit? permit = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        using var connection = client;
        try
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            client.NoDelay = true;
            using var tls = new SslStream(client.GetStream());
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate, EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }, timeout.Token).ConfigureAwait(false);
            var token = new byte[32];
            await tls.ReadExactlyAsync(token, timeout.Token).ConfigureAwait(false);
            lock (gate)
            {
                if (!disposed) tickets.Remove(Convert.ToHexString(token), out permit);
            }
            if (permit == null || permit.Until <= DateTimeOffset.UtcNow)
            {
                await tls.WriteAsync(new byte[] { 0 }, timeout.Token).ConfigureAwait(false);
                return;
            }
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, permit.Room.Stop.Token);
            using var upstream = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            upstream.Connect(IPAddress.Loopback, permit.Room.Server.Port);
            await tls.WriteAsync(new byte[] { 1 }, timeout.Token).ConfigureAwait(false);
            await Tunnel.RunAsync(tls, upstream, true, lifetime.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException or AuthenticationException or ObjectDisposedException) { }
        finally { if (permit != null) lock (gate) Release(permit); }
    }

    public async ValueTask DisposeAsync()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            foreach (var w in waiting) w.Ready.TrySetCanceled();
            waiting.Clear();
        }
        stop.Cancel();
        listener.Stop();
        try { await Task.WhenAll(accept, simulation).ConfigureAwait(false); }
        finally
        {
            lock (gate)
            {
                foreach (var room in rooms) room.Dispose();
                rooms.Clear();
                tickets.Clear();
                players.Clear();
            }
            stop.Dispose();
        }
    }
}

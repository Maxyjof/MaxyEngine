using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace Maxy.Matchmaking;

/// <summary>Dedicated TLS route. Point a single GameClient at 127.0.0.1:Port with the ticket's Room.</summary>
public sealed class MatchConnection : IAsyncDisposable
{
    private readonly CancellationTokenSource stop = new();
    private int disposed;
    private readonly Task forwarding;
    public int Port { get; }
    public Task Completion => forwarding;
    public SslProtocols Protocol { get; }

    private MatchConnection(TcpClient tcp, SslStream tls, UdpClient local)
    {
        Port = ((IPEndPoint)local.Client.LocalEndPoint!).Port;
        Protocol = tls.SslProtocol;
        forwarding = ForwardAsync();
        async Task ForwardAsync()
        {
            using (tcp)
            using (tls)
            using (local)
                await Tunnel.RunAsync(tls, local, false, stop.Token).ConfigureAwait(false);
        }
    }

    internal static SslClientAuthenticationOptions ClientOptions(string host, X509Certificate2? privateRoot)
    {
        var options = new SslClientAuthenticationOptions
        {
            TargetHost = host,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.Online
        };
        if (privateRoot != null)
            options.CertificateChainPolicy = new X509ChainPolicy
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust, CustomTrustStore = { privateRoot },
                RevocationMode = X509RevocationMode.NoCheck, DisableCertificateDownloads = true
            };
        return options;
    }

    /// <summary>Normal hostname and chain verification. Supply a private CA only when provisioned out of band.</summary>
    public static async Task<MatchConnection> ConnectAsync(string host, int port, MatchTicket ticket,
        X509Certificate2? privateRoot = null, CancellationToken cancellation = default)
    {
        if (ticket.Secret.Length != 64) throw new ArgumentException("Invalid ticket size.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var tcp = new TcpClient { NoDelay = true };
        SslStream? tls = null;
        try
        {
            await tcp.ConnectAsync(host, port, deadline.Token).ConfigureAwait(false);
            tls = new SslStream(tcp.GetStream());
            var options = ClientOptions(host, privateRoot);
            await tls.AuthenticateAsClientAsync(options, deadline.Token).ConfigureAwait(false);
            await tls.WriteAsync(Convert.FromHexString(ticket.Secret), deadline.Token).ConfigureAwait(false);
            byte[] status = new byte[1];
            await tls.ReadExactlyAsync(status, deadline.Token).ConfigureAwait(false);
            if (status[0] != 1) throw new UnauthorizedAccessException("Ticket denied or expired.");
            return new(tcp, tls, new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)));
        }
        catch { tls?.Dispose(); tcp.Dispose(); throw; }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Cancel();
        try { await forwarding.ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException) { }
        finally { stop.Dispose(); }
    }
}

internal static class Tunnel
{
    private const int MaxPayload = 2048;

    public static async Task RunAsync(SslStream tls, UdpClient local, bool upstream, CancellationToken cancellation)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var token = stop.Token;
        var idle = TimeSpan.FromSeconds(20);
        stop.CancelAfter(idle);
        async Task WriteFrames()
        {
            byte[] frame = new byte[MaxPayload + 2];
            while (true)
            {
                var result = await local.ReceiveAsync(token).ConfigureAwait(false);
                if (result.Buffer.Length is < 1 or > MaxPayload) continue;
                if (!local.Client.Connected) local.Connect(result.RemoteEndPoint);
                BinaryPrimitives.WriteUInt16BigEndian(frame, (ushort)result.Buffer.Length);
                result.Buffer.CopyTo(frame, 2);
                await tls.WriteAsync(frame.AsMemory(0, result.Buffer.Length + 2), token).ConfigureAwait(false);
            }
        }
        async Task ReadFrames()
        {
            byte[] frame = new byte[MaxPayload];
            long window = Environment.TickCount64;
            int count = 0;
            while (true)
            {
                await tls.ReadExactlyAsync(frame.AsMemory(0, 2), token).ConfigureAwait(false);
                int length = BinaryPrimitives.ReadUInt16BigEndian(frame);
                if (length is < 1 or > MaxPayload) throw new IOException("Invalid datagram length.");
                if (upstream)
                {
                    long now = Environment.TickCount64;
                    if (now - window >= 1000) { window = now; count = 0; }
                    if (++count > 512) throw new IOException("Client packet budget exceeded.");
                }
                await tls.ReadExactlyAsync(frame.AsMemory(0, length), token).ConfigureAwait(false);
                if (!local.Client.Connected) throw new IOException("No local peer.");
                await local.SendAsync(frame.AsMemory(0, length), token).ConfigureAwait(false);
                stop.CancelAfter(idle);
            }
        }
        Task send = WriteFrames(), receive = ReadFrames();
        await Task.WhenAny(send, receive).ConfigureAwait(false);
        stop.Cancel();
        await Task.WhenAll(send, receive).ConfigureAwait(false);
    }
}

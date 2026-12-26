using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Serialization;
using Maxy.Networking;

namespace Maxy.Matchmaking;

/// <summary>One authenticated search, TLS route and game client. Keep the session alive through gameplay.</summary>
public sealed class OnlineSession : IAsyncDisposable
{
    private readonly MatchConnection connection;
    public GameClient Client { get; }
    public string Room { get; }
    public SslProtocols Protocol => connection.Protocol;
    public Task Completion => connection.Completion;

    private OnlineSession(MatchConnection route, string room, NetworkTypes? types)
    {
        connection = route;
        Room = room;
        Client = new GameClient("127.0.0.1", route.Port, room, types: types);
    }

    /// <summary>Use an HTTPS origin and a short-lived access token from your identity provider.
    /// Cancellation withdraws a pending search. The client still needs regular Step calls after joining.</summary>
    public static async Task<OnlineSession> FindAsync(Uri service, string pool, string accessToken,
        NetworkTypes? types = null, X509Certificate2? privateRoot = null, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        if (!service.IsAbsoluteUri || service.Scheme != Uri.UriSchemeHttps || service.UserInfo.Length != 0 ||
            service.PathAndQuery != "/" || service.Fragment.Length != 0)
            throw new ArgumentException("Use a trusted HTTPS service origin.", nameof(service));
        ArgumentException.ThrowIfNullOrWhiteSpace(pool);
        if (pool.Length is < 1 or > 32 || pool.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
            throw new ArgumentException("Invalid match pool.", nameof(pool));

        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(8),
            SslOptions = MatchConnection.ClientOptions(service.IdnHost, privateRoot)
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(75), MaxResponseContentBufferSize = 4096 };
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(service, "/v1/matches/" + pool));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await http.SendAsync(request, cancellation).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var admission = await response.Content.ReadFromJsonAsync(OnlineJson.Default.Admission, cancellation).ConfigureAwait(false);
        if (admission is not { Port: >= 1 and <= 65535, Room.Length: 21, Secret.Length: 64 } ||
            admission.Room.Any(c => !char.IsAsciiLetterOrDigit(c)))
            throw new InvalidDataException("Invalid matchmaking response.");

        var ticket = new MatchTicket(admission.Room, admission.Secret, admission.Expires);
        var route = await MatchConnection.ConnectAsync(service.IdnHost, admission.Port, ticket, privateRoot, cancellation)
            .ConfigureAwait(false);
        try { return new OnlineSession(route, ticket.Room, types); }
        catch { await route.DisposeAsync().ConfigureAwait(false); throw; }
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await connection.DisposeAsync().ConfigureAwait(false);
    }
}

internal sealed class Admission
{
    public required int Port { get; init; }
    public required string Room { get; init; }
    public required string Secret { get; init; }
    public required DateTimeOffset Expires { get; init; }
}

[JsonSerializable(typeof(Admission))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class OnlineJson : JsonSerializerContext;

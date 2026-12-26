using System.Net;
using System.Numerics;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Maxy.Matchmaking;
using Maxy.Networking;

var now = DateTimeOffset.UtcNow;
using var issuerKey = RSA.Create(2048);
var issuer = new CertificateRequest("CN=Maxy local checks", issuerKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
issuer.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
issuer.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
using var ca = issuer.CreateSelfSigned(now.AddMinutes(-5), now.AddHours(1));
using var key = RSA.Create(2048);
var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
var san = new SubjectAlternativeNameBuilder();
san.AddIpAddress(IPAddress.Loopback);
request.CertificateExtensions.Add(san.Build());
request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
using var issued = request.Create(ca, now.AddMinutes(-1), now.AddMinutes(30), RandomNumberGenerator.GetBytes(16));
using var signing = issued.CopyWithPrivateKey(key);
using var certificate = X509CertificateLoader.LoadPkcs12(signing.Export(X509ContentType.Pfx), null);
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
var cancel = deadline.Token;
await using var host = new Matchmaker(certificate, playersPerRoom: 2, maxRooms: 1, ticketLifetime: TimeSpan.FromSeconds(4));
const string ip = "127.0.0.1";

async Task Expect<T>(string label, Func<Task> action) where T : Exception
{
    try { await action(); }
    catch (T) { Console.WriteLine("PASS " + label); return; }
    throw new Exception("Expected " + typeof(T).Name);
}
async Task Wait(string label, Func<bool> check)
{
    while (!check()) await Task.Delay(10, cancel);
    Console.WriteLine("PASS " + label);
}

using var remove = new CancellationTokenSource();
var first = host.EnqueueAsync("duel", "a", cancel);
var leaving = host.EnqueueAsync("other", "b", remove.Token);
await Expect<InvalidOperationException>("duplicate account refused", () => host.EnqueueAsync("duel", "a", cancel));
remove.Cancel();
await Expect<OperationCanceledException>("queue cancellation", () => leaving);
var pending = host.EnqueueAsync("other", "b", cancel);
var second = host.EnqueueAsync("duel", "c", cancel);
var a = await first;
var c = await second;
var next = host.EnqueueAsync("other", "d", cancel);
if (pending.IsCompleted || next.IsCompleted || host.Waiting != 2 || a.Room != c.Room || a.Secret == c.Secret)
    throw new Exception("Incorrect queue state.");
Console.WriteLine("PASS queue isolation, capacity and private tickets");
Task<MatchConnection> Join(MatchTicket ticket) => MatchConnection.ConnectAsync(ip, host.Port, ticket, ca, cancel);
await Expect<AuthenticationException>("unknown CA refused", () => MatchConnection.ConnectAsync(ip, host.Port, a, cancellation: cancel));
await using (var left = await Join(a))
await using (var right = await Join(c))
{
    await Expect<UnauthorizedAccessException>("single redemption", () => Join(a));
    using var p1 = new GameClient(ip, left.Port, a.Room);
    using var p2 = new GameClient(ip, right.Port, c.Room);
    await Wait($"real dual-client simulation via {left.Protocol}", () =>
    {
        p1.Step(default);
        p2.Step(default);
        return p1.Players.Count == 2 && p2.Players.Count == 2;
    });
    float start = p1.Players.Single(p => p.Id == p1.Owner).Position.X;
    await Wait("confirmed movement on other client", () =>
    {
        p1.Step(Vector2.UnitX);
        p2.Step(default);
        return p2.Players.Any(p => p.Id == p1.Owner && p.Position.X > start + .3f);
    });
}
var b = await pending;
var d = await next;
if (b.Room != d.Room || b.Room == a.Room) throw new Exception("Room re-use");
Console.WriteLine("PASS session teardown and next batch");
await Wait("unredeemed seats expired and room released", () => host.Rooms == 0);
await Expect<UnauthorizedAccessException>("expired credential refused", () => Join(b));

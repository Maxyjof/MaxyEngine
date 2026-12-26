using System.Diagnostics;
using System.Net;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Maxy.Matchmaking;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

// Test-only trust root, HTTPS leaf and independent mock identity provider.
var now = DateTimeOffset.UtcNow;
using var rootKey = RSA.Create(2048);
var rootRequest = Request("Maxy test CA", rootKey);
rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
using var ca = rootRequest.CreateSelfSigned(now.AddMinutes(-5), now.AddHours(1));
using var key = RSA.Create(2048);
var request = Request("127.0.0.1", key);
var san = new SubjectAlternativeNameBuilder();
san.AddIpAddress(IPAddress.Loopback);
request.CertificateExtensions.Add(san.Build());
request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
using var issued = request.Create(ca, now.AddMinutes(-1), now.AddMinutes(30), RandomNumberGenerator.GetBytes(16));
using var tls = issued.CopyWithPrivateKey(key);
using var signingKey = RSA.Create(2048);
using var identity = Request("Maxy test issuer", signingKey).CreateSelfSigned(now.AddMinutes(-5), now.AddHours(1));
static CertificateRequest Request(string name, RSA key) =>
    new("CN=" + name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

string Issue(string sub, string scope = "maxy.play", string audience = "duel", int seconds = 90)
{
    return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = "https://login.example.invalid", Audience = audience,
        Claims = new Dictionary<string, object> { ["sub"] = sub, ["scope"] = scope },
        IssuedAt = now.AddMinutes(-2).UtcDateTime, NotBefore = now.AddMinutes(-1).UtcDateTime,
        Expires = now.AddSeconds(seconds).UtcDateTime,
        SigningCredentials = new X509SigningCredentials(identity, SecurityAlgorithms.RsaSha256)
    });
}

var directory = Directory.CreateTempSubdirectory("maxy-online-");
var certFile = Path.Combine(directory.FullName, "server.pfx");
var publicFile = Path.Combine(directory.FullName, "issuer.cer");
var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
var cancel = timeout.Token;
var info = new ProcessStartInfo("dotnet")
{
    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
    ArgumentList = { Path.Combine(AppContext.BaseDirectory, "Maxy.Online.dll") }
};
void Set(string name, string value) => info.Environment["MAXY_ONLINE_" + name] = value;
Set("IP", "127.0.0.1");
Set("PORT", "0");
Set("GAME_PORT", "0");
Set("PLAYERS", "2");
Set("ROOMS", "2");
Set("TLS_PFX", certFile);
Set("TLS_PASSWORD", password);
Set("JWT_CERT", publicFile);
Set("ISSUER", "https://login.example.invalid");
Set("AUDIENCE", "duel");
using var process = new Process { StartInfo = info };
bool started = false;
try
{
    File.WriteAllBytes(certFile, tls.Export(X509ContentType.Pfx, password));
    File.WriteAllBytes(publicFile, identity.Export(X509ContentType.Cert));
    started = process.Start();
    string? line;
    do { line = await process.StandardOutput.ReadLineAsync(cancel) ?? throw new Exception("Service exited before startup."); }
    while (!line.StartsWith("READY "));
    var url = new Uri("https://127.0.0.1:" + line.Split(' ')[1].Split('=')[1]);
    Console.WriteLine("PASS separate process and dynamic loopback endpoints");
    Task<OnlineSession> Join(string token, string pool = "duel") =>
        OnlineSession.FindAsync(url, pool, token, privateRoot: ca, cancellation: cancel);
    async Task Denied(string label, string token, HttpStatusCode status)
    {
        try { await using var unexpected = await Join(token); }
        catch (HttpRequestException ex) when (ex.StatusCode == status) { Console.WriteLine($"PASS {label} {(int)status}"); return; }
        throw new Exception("Unexpected admission.");
    }
    await Denied("expired identity", Issue("expired", seconds: -15), HttpStatusCode.Unauthorized);
    await Denied("wrong audience", Issue("other", audience: "other"), HttpStatusCode.Unauthorized);
    await Denied("missing scope", Issue("user", "read"), HttpStatusCode.Forbidden);
    using (var leave = new CancellationTokenSource(TimeSpan.FromMilliseconds(400)))
    {
        try
        {
            await using var unexpected = await OnlineSession.FindAsync(url, "solo", Issue("first"), privateRoot: ca,
                cancellation: leave.Token);
            throw new Exception("Individual queue unexpectedly completed.");
        }
        catch (OperationCanceledException) when (leave.IsCancellationRequested)
        {
            Console.WriteLine("PASS cancellation while queued");
        }
    }
    await Task.Delay(250, cancel);
    var players = await Task.WhenAll(Join(Issue("first")), Join(Issue("second", "read maxy.play")));
    await using var left = players[0];
    await using var right = players[1];
    if (left.Room != right.Room) throw new Exception("Different room.");
    await Denied("duplicate active identity", Issue("first"), HttpStatusCode.Conflict);
    Console.WriteLine($"PASS shared room and {left.Protocol}");
    var p1 = left.Client;
    var p2 = right.Client;
    async Task Until(Func<bool> test, Vector2 input)
    {
        while (!test())
        {
            p1.Step(input);
            p2.Step(default);
            await Task.Delay(12, cancel);
        }
    }
    await Until(() => p1.Players.Count == 2 && p2.Players.Count == 2, default);
    var x = p1.Players.Single(p => p.Id == p1.Owner).Position.X;
    await Until(() => p2.Players.Any(p => p.Id == p1.Owner && p.Position.X > x + .3f), Vector2.UnitX);
    Console.WriteLine("PASS remote player movement observed across authenticated TLS sessions");
}
finally
{
    if (started && !process.HasExited) { process.Kill(); await process.WaitForExitAsync(); }
    File.Delete(certFile);
    File.Delete(publicFile);
    directory.Delete();
}

using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using Maxy.Matchmaking;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Tokens;

if (args.Length != 0)
{
    Console.WriteLine("""
        Maxy.Online  |  HTTPS matchmaking & TLS game relay
        Required environment: MAXY_ONLINE_TLS_PFX, MAXY_ONLINE_JWT_CERT, MAXY_ONLINE_ISSUER, MAXY_ONLINE_AUDIENCE
        Optional environment: MAXY_ONLINE_TLS_PASSWORD, MAXY_ONLINE_IP (127.0.0.1),
        MAXY_ONLINE_PORT (9443), MAXY_ONLINE_GAME_PORT (9444), MAXY_ONLINE_PLAYERS (2), MAXY_ONLINE_ROOMS (16)
        """);
    return args is ["--help"] ? 0 : 2;
}

static string? Setting(string key) => Environment.GetEnvironmentVariable("MAXY_ONLINE_" + key);
static string Required(string key) => Setting(key) is { Length: > 0 } value ? value :
    throw new ArgumentException($"Missing MAXY_ONLINE_{key}.");
static int Number(string key, int fallback, int min, int max) => Setting(key) is not { } value ? fallback :
    int.TryParse(value, out int result) && result >= min && result <= max ? result :
    throw new ArgumentException($"Invalid MAXY_ONLINE_{key}.");

try
{
    var issuer = Required("ISSUER");
    var audience = Required("AUDIENCE");
    using var tls = X509CertificateLoader.LoadPkcs12FromFile(Required("TLS_PFX"), Setting("TLS_PASSWORD"));
    using var authority = X509CertificateLoader.LoadCertificateFromFile(Required("JWT_CERT"));
    if (authority.Equals(tls)) throw new ArgumentException("Use a separate identity provider signing certificate.");
    var bind = IPAddress.Parse(Setting("IP") ?? "127.0.0.1");
    int port = Number("PORT", 9443, 0, 65535);
    int gamePort = Number("GAME_PORT", 9444, 0, 65535);
    var builder = WebApplication.CreateSlimBuilder();
    builder.Configuration.Sources.Clear();
    builder.Logging.SetMinimumLevel(LogLevel.Warning);
    builder.WebHost.ConfigureKestrel(options =>
    {
        options.AddServerHeader = false;
        options.Limits.MaxRequestBodySize = 0;
        options.Limits.MaxConcurrentConnections = 640;
        options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
        options.Listen(bind, port, endpoint => endpoint.UseHttps(tls));
    });
    builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.IncludeErrorDetails = false;
        options.SaveToken = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true, IssuerSigningKey = new X509SecurityKey(authority),
            ValidateIssuer = true, ValidIssuer = issuer,
            ValidateAudience = true, ValidAudience = audience, IgnoreTrailingSlashWhenValidatingAudience = false,
            ValidateLifetime = true, RequireExpirationTime = true, RequireSignedTokens = true,
            ClockSkew = TimeSpan.Zero, ValidAlgorithms = [SecurityAlgorithms.RsaSha256]
        };
    });
    builder.Services.AddAuthorization(options => options.AddPolicy("play", policy =>
        policy.RequireAuthenticatedUser().RequireAssertion(context =>
            context.User.FindAll("sub").Count() == 1 &&
            context.User.FindFirst("sub")?.Value is { Length: > 0 and <= 128 } subject &&
            !string.IsNullOrWhiteSpace(subject) &&
            context.User.FindAll("scope").Any(c => c.Value.Split(' ').Contains("maxy.play")))));
    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
            RateLimitPartition.GetFixedWindowLimiter("matches", _ => new()
            {
                PermitLimit = 128, Window = TimeSpan.FromSeconds(1), QueueLimit = 0
            }));
    });

    await using var queue = new Matchmaker(tls, Number("PLAYERS", 2, 1, 16), Number("ROOMS", 16, 1, 64),
        listen: new IPEndPoint(bind, gamePort));
    await using var app = builder.Build();
    app.UseRateLimiter();
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapPost("/v1/matches/{pool}", async Task<IResult> (string pool, HttpContext context) =>
    {
        context.Response.Headers.CacheControl = "no-store";
        if (pool.Length is < 1 or > 32 || pool.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
            return Results.BadRequest();
        var subject = context.User.FindFirst("sub")!.Value;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (!long.TryParse(context.User.FindFirst("exp")?.Value, out var expiry) ||
            expiry <= now) return Results.Unauthorized();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, app.Lifetime.ApplicationStopping);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Min(60, expiry - now)));
        try
        {
            var ticket = await queue.EnqueueAsync(pool, subject, timeout.Token);
            return Results.Ok(new { ticket.Room, ticket.Secret, ticket.Expires, queue.Port });
        }
        catch (InvalidOperationException) { return Results.Conflict(); }
        catch (OperationCanceledException) { return Results.StatusCode(StatusCodes.Status408RequestTimeout); }
    }).RequireAuthorization("play");

    await app.StartAsync();
    var actual = new Uri(app.Urls.Single()).Port;
    Console.WriteLine($"READY https={actual} game={queue.Port}");
    await app.WaitForShutdownAsync();
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex is ArgumentException ? ex.Message : $"Maxy.Online startup failed ({ex.GetType().Name}).");
    return 1;
}

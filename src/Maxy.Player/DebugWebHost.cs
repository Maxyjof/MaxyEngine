using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Threading;

namespace Maxy.Player;

sealed record DebugWebOptions(IPAddress Address, int Port)
{
    public static DebugWebOptions? Parse(string[] args)
    {
        if (!args.Contains("--debug-web")) return null;
        string? Read(string key)
        {
            int index = Array.IndexOf(args, key);
            if (index < 0) return null;
            return index + 1 < args.Length ? args[index + 1] : throw new ArgumentException($"缺少 {key} 参数。");
        }

        if (!int.TryParse(Read("--debug-port") ?? "8731", out int port) || port is < 1024 or > 65535)
            throw new ArgumentException("--debug-port 范围为 1024–65535。");
        IPAddress? address = IPAddress.Loopback;
        if (Read("--debug-lan") is { } ip &&
            (!IPAddress.TryParse(ip, out address) || !Private(address) ||
             !NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().UnicastAddresses)
                 .Any(a => a.Address.Equals(address))))
            throw new ArgumentException("--debug-lan 需要本机可信网络的私有 IPv4 地址。");
        return new(address, port);
    }

    public static bool Private(IPAddress ip) =>
        ip.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];
}

/// <summary>Single-request, authenticated diagnostic endpoint. No user-selected files or method invocation.</summary>
sealed class DebugWebHost : IDisposable
{
    readonly HttpListener listener = new();
    readonly CancellationTokenSource stop = new();
    readonly DebugInspection inspection;
    readonly DebugWebOptions options;
    readonly string origin;
    readonly string token;
    readonly byte[]? page;
    public string Instructions => $"{origin}/   ·   {(page == null ? "仅调试 API   ·   " : "")}F8 隐藏\n{token}";

    public DebugWebHost(DebugWebOptions options, DebugInspection inspection)
    {
        this.inspection = inspection;
        this.options = options;
        origin = $"http://{options.Address}:{options.Port}";
        page = LoadPage();
        token = Environment.GetEnvironmentVariable("MAXY_DEBUG_TOKEN") ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        Environment.SetEnvironmentVariable("MAXY_DEBUG_TOKEN", null);
        if (token.Length is < 32 or > 128 || token.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
            throw new ArgumentException("MAXY_DEBUG_TOKEN 需要 32–128 个英数字、短横线或下划线。");
        listener.Prefixes.Add(origin + "/");
        listener.Start();
        _ = Serve(stop.Token);
    }

    static byte[]? LoadPage()
    {
#if MAXY_EXTERNAL_WEB
        // The browser UI is an optional export asset. Never resolve request paths against disk.
        var folder = Path.Combine(AppContext.BaseDirectory, "DebugWeb");
        var path = Path.Combine(folder, "index.html");
        try
        {
            if (!File.Exists(path) || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint) ||
                File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return null;
            return File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
#else
        using var stream = typeof(DebugWebHost).Assembly.GetManifestResourceStream("Maxy.DebugWeb.html")
            ?? throw new InvalidOperationException("缺少调试页面。");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
#endif
    }

    async Task Serve(CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            try
            {
                var context = await listener.GetContextAsync().ConfigureAwait(false);
                using var response = context.Response;
                response.Headers["Cache-Control"] = "no-store";
                response.Headers["X-Content-Type-Options"] = "nosniff";
                response.Headers["Content-Security-Policy"] = "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; img-src data:; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    var (status, data) = await Route(context.Request, timeout.Token).ConfigureAwait(false);
                    var bytes = data as byte[] ?? JsonSerializer.SerializeToUtf8Bytes(data);
                    response.ContentType = data is byte[] ? "text/html; charset=utf-8" : "application/json; charset=utf-8";
                    response.StatusCode = status;
                    response.ContentLength64 = bytes.Length;
                    await response.OutputStream.WriteAsync(bytes, timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { response.Abort(); }
                catch (Exception) { response.Abort(); }
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or IOException)
            {
                if (cancellation.IsCancellationRequested || !listener.IsListening) break;
            }
        }
    }

    async Task<(int Status, object Data)> Route(HttpListenerRequest request, CancellationToken ct)
    {
        var remote = request.RemoteEndPoint.Address;
        if (!(IPAddress.IsLoopback(options.Address) ? IPAddress.IsLoopback(remote) : DebugWebOptions.Private(remote)) ||
            !request.LocalEndPoint.Address.Equals(options.Address) ||
            request.Headers["Host"] != $"{options.Address}:{options.Port}" ||
            request.Headers["Origin"] is { } from && from != origin)
            return (403, new { error = "来源不允许" });
        if (request is { HttpMethod: "GET", RawUrl: "/" })
            return page == null ? (404, new { error = "此构建仅提供调试 API，未包含网页检查器。" }) : (200, page);
        if (request.Headers["Authorization"] is not { } supplied ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes($"Bearer {token}")))
            return (401, new { error = "请检查播放器中的调试码" });

        try
        {
            if (request is { HttpMethod: "GET", RawUrl: "/api/state" })
                return (200, await Dispatcher.UIThread.InvokeAsync(inspection.State, DispatcherPriority.Background, ct));
            if (request is not { HttpMethod: "POST", RawUrl: "/api/edit" or "/api/pause" })
                return (404, new { error = "不支持的操作" });
            if (request.ContentLength64 is <= 0 or > 4096 ||
                !string.Equals(request.ContentType?.Split(';')[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
                return (400, new { error = "请发送 1 到 4096 字节的 JSON" });
            var bytes = new byte[request.ContentLength64];
            await request.InputStream.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
            using var body = JsonDocument.Parse(bytes, new() { MaxDepth = 4 });
            await Dispatcher.UIThread.InvokeAsync(() => inspection.Apply(request.RawUrl, body.RootElement),
                DispatcherPriority.Background, ct);
            return (200, new { ok = true });
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or
                                      ArgumentException or InvalidDataException or KeyNotFoundException)
        {
            return (400, new { error = "操作不适用或参数超出允许范围" });
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        listener.Close();
        stop.Dispose();
    }
}

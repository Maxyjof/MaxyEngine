using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

if (args is ["--help"] or ["-h"])
{
    Console.WriteLine("""
        Maxy.Relay --port 1..65535 [--host 127.0.0.1] [--listen 0..65535] [--lan]
                   [--capacity 1..64] [--idle-seconds 1..300] [--parent-pid PID] [--ready NEW_FILE]
        One fixed IPv4 game server. Defaults to loopback, 16 clients and 30 seconds idle.
        Use --lan only on trusted private networks. No authentication or encryption.
        """);
    return 0;
}

try
{
    var options = Options.Parse(args);
    using var parent = options.Parent == 0 ? null : Process.GetProcessById(options.Parent);
    if (parent != null && (parent.Id == Environment.ProcessId || parent.HasExited))
        throw new ArgumentException("Expected a live parent process.");
    using var relay = new Relay(options);
    using var stop = new CancellationTokenSource();
    void Cancel(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        stop.Cancel();
    }
    Console.CancelKeyPress += Cancel;
    try
    {
        if (options.Ready != null)
        {
            var path = Path.GetFullPath(options.Ready);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, relay.Port.ToString(CultureInfo.InvariantCulture));
                File.Move(temporary, path);
            }
            finally { File.Delete(temporary); }
        }
        Console.WriteLine($"READY {(options.Lan ? "0.0.0.0" : "127.0.0.1")}:{relay.Port} upstream={options.Upstream}");
        while (!stop.IsCancellationRequested && parent?.HasExited != true) relay.Pump();
        Console.WriteLine($"STOP forwarded={relay.Forwarded} dropped={relay.Dropped} expired={relay.Expired}");
    }
    finally { Console.CancelKeyPress -= Cancel; }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"Maxy.Relay: {error.Message}");
    return error is ArgumentException ? 2 : 1;
}

sealed record Options(IPEndPoint Upstream, int Listen, int Capacity, int Idle, bool Lan, int Parent, string? Ready)
{
    public static bool Allowed(IPAddress address, bool lan)
    {
        if (address.Equals(IPAddress.Loopback)) return true;
        if (!lan || address.AddressFamily != AddressFamily.InterNetwork) return false;
        Span<byte> ip = stackalloc byte[4];
        address.TryWriteBytes(ip, out _);
        return ip[3] is not (0 or 255) &&
            (ip[0] == 10 || ip[0] == 172 && ip[1] is >= 16 and <= 31 || ip[0] == 192 && ip[1] == 168);
    }

    public static Options Parse(string[] args)
    {
        int port = 0, listen = 0, capacity = 16, parent = 0, idle = 30;
        string host = "127.0.0.1";
        string? ready = null;
        bool lan = false;
        var seen = new HashSet<string>();
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i];
            if (!seen.Add(key)) throw new ArgumentException($"Duplicate option {key}.");
            string Value()
            {
                if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException($"Missing value for {key}.");
                return args[i];
            }
            int Number(int low, int high) =>
                int.TryParse(Value(), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= low && n <= high
                    ? n : throw new ArgumentException($"{key} must be an integer in [{low}, {high}].");
            switch (key)
            {
                case "--host": host = Value(); break;
                case "--port": port = Number(1, 65535); break;
                case "--listen": listen = Number(0, 65535); break;
                case "--capacity": capacity = Number(1, 64); break;
                case "--idle-seconds": idle = Number(1, 300); break;
                case "--parent-pid": parent = Number(1, int.MaxValue); break;
                case "--ready": ready = Value(); break;
                case "--lan": lan = true; break;
                default: throw new ArgumentException($"Unknown option {key}. See --help.");
            }
        }
        if (port == 0 || port == listen) throw new ArgumentException("Specify --port distinct from --listen.");
        if (!IPAddress.TryParse(host, out var ip) || host != ip.ToString() || !Allowed(ip, lan))
            throw new ArgumentException("Use 127.0.0.1 or a trusted private IPv4 address with --lan.");
        return new(new(ip, port), listen, capacity, idle, lan, parent, ready);
    }
}

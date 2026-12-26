using System.Diagnostics;
using System.Globalization;
using Maxy.Networking;

if (args is ["--help"] or ["-h"])
{
    Console.WriteLine("""
        Maxy.Server [--port 0..65535] [--room NAME] [--players 1..16] [--lan]
                    [--parent-pid PID] [--project PATH] [--ready NEW_FILE] [--ticks COUNT]
        Defaults to loopback, a free UDP port, room Maxy, 8 players and 60 ticks/s.
        --lan binds all IPv4 interfaces. Use only on a trusted network.
        --project loads trusted project hooks in the managed server only.
        --ready publishes the chosen port once listening. Choose a fresh path per run.
        Stop with Ctrl+C or set a tick limit.
        """);
    return 0;
}

try
{
    var options = Parse(args);
    using var parent = options.Parent == 0 ? null : Process.GetProcessById(options.Parent);
    if (parent != null && (parent.Id == Environment.ProcessId || parent.HasExited))
        throw new ArgumentException("Expected a live parent process.");

    INetworkGame? hooks = null;
#if PROJECT_HOST
    using var project = options.Project == null ? null : Maxy.Runtime.GameProject.Open(options.Project);
    hooks = project?.Module as INetworkGame;
#else
    if (options.Project != null) throw new NotSupportedException("Native AOT requires statically linked gameplay.");
#endif
    var types = new NetworkTypes();
    hooks?.Register(types);
    using var server = new GameServer(options.Port, options.Room, options.Players, options.Lan, types: types);
    if (options.Ready != null) SignalReady(options.Ready, server.Port);
    Console.WriteLine($"READY {(options.Lan ? "0.0.0.0" : "127.0.0.1")}:{server.Port} players={options.Players} hz={Motor.TickRate}");

    using var stop = new CancellationTokenSource();
    void Cancel(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        stop.Cancel();
    }
    Console.CancelKeyPress += Cancel;
    try
    {
        // Keep simulation increments fixed. Drop excess debt after long debugger pauses.
        var timer = Stopwatch.StartNew();
        const double interval = 1000d / Motor.TickRate;
        double next = interval;
        while (!stop.IsCancellationRequested && parent?.HasExited != true)
        {
            double remaining = next - timer.Elapsed.TotalMilliseconds;
            if (remaining > 0)
            {
                stop.Token.WaitHandle.WaitOne((int)Math.Ceiling(remaining));
                continue;
            }
            server.Step();
            hooks?.ServerStep(server);
            if (options.Ticks != 0 && server.Tick == options.Ticks) break;
            next = remaining < -4 * interval ? timer.Elapsed.TotalMilliseconds + interval : next + interval;
        }
    }
    finally { Console.CancelKeyPress -= Cancel; }
    Console.WriteLine($"STOP tick={server.Tick} players={server.PlayerCount}");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"Maxy.Server: {error.Message}");
    return error is ArgumentException ? 2 : 1;
}

static void SignalReady(string file, int port)
{
    string path = Path.GetFullPath(file);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
        File.WriteAllText(pending, port.ToString(CultureInfo.InvariantCulture));
        File.Move(pending, path);
    }
    finally { File.Delete(pending); }
}

static (int Port, string Room, int Players, bool Lan, int Parent, string? Ready, int Ticks, string? Project) Parse(string[] args)
{
    int port = 0, players = 8, parent = 0, ticks = 0;
    string room = "Maxy";
    string? ready = null, project = null;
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
            case "--project": project = Value(); break;
            case "--port": port = Number(0, 65535); break;
            case "--players": players = Number(1, 16); break;
            case "--room": room = Value(); break;
            case "--lan": lan = true; break;
            case "--parent-pid": parent = Number(1, int.MaxValue); break;
            case "--ready": ready = Value(); break;
            case "--ticks": ticks = Number(1, int.MaxValue); break;
            default: throw new ArgumentException($"Unknown option {key}. See --help.");
        }
    }
    return (port, room, players, lan, parent, ready, ticks, project);
}

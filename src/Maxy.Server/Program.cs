using System.Diagnostics;
using System.Globalization;
using Maxy.Networking;

if (args is ["--help"] or ["-h"])
{
    Console.WriteLine("""
        Maxy.Server [--port 0..65535] [--room NAME] [--players 1..16] [--lan]
                    [--parent-pid PID] [--project PATH] [--profile NEW_FILE] [--ready NEW_FILE] [--ticks COUNT]
                    [--maps Main,Garden] [--map-ticks 1800]
        Defaults to loopback, a free UDP port, room Maxy, 8 players and 60 ticks/s.
        --lan binds all IPv4 interfaces. Use only on a trusted network.
        --project loads trusted project hooks in the managed server only.
        --maps takes local scene names without extensions. Requires --project.
        --map-ticks sets ticks per map in a playlist (default 1800).
        --profile publishes live network counters in JSON. Choose a fresh path per run.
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
#if PROJECT_HOST
    if (project?.Module.SupportsNetworkObjects == true)
        Maxy.Runtime.NetworkPrefabLibrary.Load(project.Root, project.Module, types.AddSceneSync());
    var scene = project?.Scene;
    var maps = options.Maps?.Split(',', StringSplitOptions.TrimEntries)
        .Select(name => Maxy.Runtime.ProjectMap.Load(project!, name)).ToArray();
    int mapIndex = 0, mapTicks = 0;
#endif
    using var server = new GameServer(options.Port, options.Room, options.Players, options.Lan, types: types);
#if PROJECT_HOST
    Maxy.Runtime.Document SelectMap(int index)
    {
        var current = maps![index];
        var following = maps[(index + 1) % maps.Length];
        server.ChangeMap(current.Name, current.Digest, maps.Length > 1 ? (following.Name, following.Digest) : null);
        return current.Scene;
    }
    if (maps != null) scene = SelectMap(0);
    if (scene != null) server.PrefabNodeBudget = 2048 - scene.Items.Length;
    using var sceneSync = project?.Module.SupportsNetworkObjects == true
        ? new Maxy.Server.NetworkSceneHost(project.Module, server) : null;
#endif
    using var profile = options.Profile == null ? null : new ProfilePublisher(server, options.Profile);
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
            if (server.MapReady)
            {
                hooks?.ServerStep(server);
#if PROJECT_HOST
                if (scene != null) sceneSync?.Step(server, scene);
                if (maps is { Length: > 1 } && server.Players.Count > 0 && ++mapTicks >= options.MapTicks)
                {
                    mapTicks = 0;
                    mapIndex = (mapIndex + 1) % maps.Length;
                    scene = SelectMap(mapIndex);
                    // Retire old scene replicas and capture the new ones before the first committed snapshot.
                    sceneSync?.Step(server, scene);
                    Console.WriteLine($"MAP {server.MapName} revision={server.MapRevision}");
                }
#endif
            }
            profile?.Update();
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

static (int Port, string Room, int Players, bool Lan, int Parent, string? Ready, int Ticks, string? Project, string? Profile, string? Maps, int MapTicks) Parse(string[] args)
{
    int port = 0, players = 8, parent = 0, ticks = 0;
    string room = "Maxy";
    string? ready = null, project = null, profile = null, maps = null;
    int mapTicks = 1800;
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
            case "--maps": maps = Value(); break;
            case "--map-ticks": mapTicks = Number(30, int.MaxValue); break;
            case "--profile": profile = Value(); break;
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
    if (maps != null && project == null) throw new ArgumentException("--maps requires --project.");
    if (maps == null && seen.Contains("--map-ticks")) throw new ArgumentException("--map-ticks requires --maps.");
    return (port, room, players, lan, parent, ready, ticks, project, profile, maps, mapTicks);
}

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Maxy.Networking;

namespace Maxy.Studio;

sealed record PlaytestOptions(string Room, int Players, int Latency, int Loss, bool Relay, string Maps = "", int Seconds = 30, bool Web = false);

// One server and independent Player processes. All lifecycle operations run on the UI thread.
sealed class LocalPlaytest : IDisposable
{
    readonly string temp = Directory.CreateTempSubdirectory("Maxy-Play-").FullName;
    readonly CancellationTokenSource lifetime = new();
    readonly List<Process> processes = [];
    bool disposed;
    public int Port { get; private set; }
    string ProfilePath => Path.Combine(temp, "profile.json");
    public NetworkReport? ReadProfile()
    {
        try
        {
            using var input = File.Open(ProfilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return JsonSerializer.Deserialize(input, NetworkReportJson.Default.NetworkReport);
        }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }
    int hosts = 1;
    public int Connected => processes.Skip(hosts).Count(p => !p.HasExited);
    public bool ServerRunning => processes.Count >= hosts && processes.Take(hosts).All(p => !p.HasExited);
    public bool Stopped { get; private set; }

    Process Launch(string file, params string[] args)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!File.Exists(file)) throw new FileNotFoundException($"缺少 {Path.GetFileName(file)}，请重新生成开发环境。");
        var start = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(file)!,
            CreateNoWindow = true
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        start.ArgumentList.Add("--parent-pid");
        start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        var child = Process.Start(start) ?? throw new Exception($"无法启动 {file}");
        processes.Add(child);
        return child;
    }

    async Task<string> Ready(Process process, string path, string name, Func<string,bool> valid)
    {
        var start = Stopwatch.StartNew();
        var token = lifetime.Token;
        while (start.Elapsed.TotalSeconds < 30)
        {
            token.ThrowIfCancellationRequested();
            if (process.HasExited) throw new Exception($"{name}提前退出，退出码 {process.ExitCode}。");
            if (!ServerRunning) throw new Exception("服务器提前退出。");
            if (File.Exists(path))
            {
                try
                {
                    string text = File.ReadAllText(path).Trim();
                    if (valid(text)) return text;
                }
                catch (IOException) { /* The writer may still hold the file. */ }
            }
            await Task.Delay(50, token);
        }
        throw new TimeoutException($"{name}在 30 秒内未完成连接。");
    }

    public async Task Start(string project, PlaytestOptions options, string? verification)
    {
        static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
        string players = Number(options.Players), ready = Path.Combine(temp, "port");
        var serverArgs = new List<string>
        {
            "--profile", ProfilePath, "--project", project, "--port", "0", "--room", options.Room, "--players", players, "--ready", ready
        };
        if (options.Maps.Length > 0)
            serverArgs.AddRange(["--maps", options.Maps, "--map-ticks", Number(options.Seconds * Motor.TickRate)]);
        var server = Launch(Path.Combine(Program.Root, "Tools", "Server", "Maxy.Server.exe"), serverArgs.ToArray());
        var port = await Ready(server, ready, "服务器", s => ushort.TryParse(s, out var v) && v > 0);
        if (options.Relay)
        {
            string signal = Path.Combine(temp, "relay");
            var relay = Launch(Path.Combine(Program.Root, "Tools", "Relay", "Maxy.Relay.exe"),
                "--host", IPAddress.Loopback.ToString(), "--port", port, "--listen", "0",
                "--capacity", "32", "--ready", signal);
            hosts++;
            port = await Ready(relay, signal, "中继", s => ushort.TryParse(s, out var v) && v > 0);
        }
        Port = int.Parse(port, CultureInfo.InvariantCulture);
        string host = Path.Combine(Program.Root, "Tools", "Player", "Maxy.Player.exe");
        if (!File.Exists(host)) host = Path.Combine(Program.Root, "Players", options.Web ? "NetworkWeb" : "Network", "Maxy.Player.exe");
        var clients = new List<(Process player, string path, int index)>();
        for (int i = 1; i <= options.Players; i++)
        {
            string file = Path.Combine(temp, Number(i));
            var args = new List<string>
            {
                "--project", project, "--join", IPAddress.Loopback.ToString(), "--port", port,
                "--room", options.Room, "--latency", Number(options.Latency), "--loss", Number(options.Loss),
                "--player-index", Number(i), "--players", players, "--ready", file
            };
            if (options.Web) args.AddRange(["--debug-web", "--debug-port", Number(8730 + i)]);
            if (verification != null)
                args.AddRange(["--verify", "--verify-dir", verification, "--expect-players", players]);
            clients.Add((Launch(host, args.ToArray()), file, i));
        }
        var owners = await Task.WhenAll(clients.Select(c => Ready(c.player, c.path, $"玩家 {c.index}",
            s => Guid.TryParse(s, out var v) && v != Guid.Empty)));
        if (owners.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Players)
            throw new InvalidDataException("服务器分配了重复的玩家标识。");
    }

    public async Task CheckReports(string directory, PlaytestOptions options)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        foreach (var player in processes.Skip(hosts))
        {
            await player.WaitForExitAsync(timeout.Token);
            if (player.ExitCode != 0) throw new Exception($"联机播放器测试失败，退出码 {player.ExitCode}。");
        }
        for (int i = 1; i <= processes.Count - hosts; i++)
        {
            foreach (string extension in new[]{ "json", "png" })
                if (new FileInfo(Path.Combine(directory, $"network-{i}.{extension}")) is not { Exists:true, Length:>0 })
                    throw new Exception($"缺少玩家 {i} 的 {extension} 验证结果。");
            using var file = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, $"network-{i}.json")));
            var result = file.RootElement.GetProperty("network");
            if (result.GetProperty("owner").GetGuid() != Guid.Parse(File.ReadAllText(Path.Combine(temp, i.ToString(CultureInfo.InvariantCulture)))) ||
                result.GetProperty("peakPlayers").GetInt32() != options.Players ||
                result.GetProperty("tick").GetInt32() <= 0 ||
                result.GetProperty("room").GetString() != options.Room ||
                result.GetProperty("simulatedLatency").GetInt32() != options.Latency ||
                result.GetProperty("simulatedLoss").GetInt32() != options.Loss)
                throw new Exception($"玩家 {i} 联机报告与当前会话不一致。");
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        var errors = new List<string>();
        foreach (var child in processes.AsEnumerable().Reverse())
        {
            try
            {
                if (!child.HasExited) child.Kill();
                if (!child.WaitForExit(1500)) errors.Add($"进程 {child.Id} 未退出");
            }
            catch (InvalidOperationException) when (child.HasExited) { }
            catch (Exception e) { errors.Add(e.Message); }
            finally { child.Dispose(); }
        }
        lifetime.Dispose();
        try
        {
            foreach (var entry in Directory.GetFiles(temp)) File.Delete(entry);
            Directory.Delete(temp);
        }
        catch (IOException e) { errors.Add(e.Message); }
        Stopped = errors.Count == 0;
        if (!Stopped) throw new IOException(string.Join(" / ", errors));
    }
}

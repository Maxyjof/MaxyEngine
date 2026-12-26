using System.Text.Json;
using System.Threading.Channels;
using Maxy.Networking;

/// <summary>Keep disk writes off the simulation thread. Only the latest sample matters.</summary>
sealed class ProfilePublisher : IDisposable
{
    readonly GameServer server;
    readonly NetworkProfiler profiler = new();
    readonly Channel<NetworkReport> frames = Channel.CreateBounded<NetworkReport>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true });
    readonly Task writer;
    int lastTick;

    public ProfilePublisher(GameServer server, string path)
    {
        this.server = server;
        string output = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        using (File.Open(output, FileMode.CreateNew, FileAccess.Write)) { }
        server.Profiler = profiler;
        writer = Task.Run(() => Publish(output));
    }

    async Task Publish(string path)
    {
        string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await foreach (var sample in frames.Reader.ReadAllAsync())
            {
                await File.WriteAllBytesAsync(pending, JsonSerializer.SerializeToUtf8Bytes(sample, NetworkReportJson.Default.NetworkReport));
                File.Move(pending, path, overwrite: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Profiler stopped: {e.Message}");
        }
        finally { if (File.Exists(pending)) File.Delete(pending); }
    }

    public void Update()
    {
        if (server.Tick - lastTick >= 15)
        {
            frames.Writer.TryWrite(profiler.Sample(server));
            lastTick = server.Tick;
        }
    }

    public void Dispose()
    {
        if (server.Tick != lastTick) frames.Writer.TryWrite(profiler.Sample(server));
        server.Profiler = null;
        frames.Writer.Complete();
        writer.GetAwaiter().GetResult();
    }
}

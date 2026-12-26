using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Maxy.Networking;

public sealed record NetworkSample(string Message, Guid ObjectId, string Component, bool Outbound,
    long Count, long Bytes, double BytesPerSecond);

public sealed record NetworkReport(int Tick, double Seconds, long WireSent, long WireReceived,
    double WireSentPerSecond, double WireReceivedPerSecond, NetworkSample[] Rows);

[JsonSerializable(typeof(NetworkReport))]
public partial class NetworkReportJson : JsonSerializerContext;

/// <summary>Collect on the server's owner thread. Counts serialized bytes once per recipient.</summary>
public sealed class NetworkProfiler
{
    private sealed class Counter
    {
        public long Count, Bytes, LastBytes;
    }

    private readonly Dictionary<(Packet Kind, Guid Id, string Component, bool Sent), Counter> counters = [];
    private long previous = Stopwatch.GetTimestamp(), sent, received;

    internal void Sent(Packet kind, int bytes, Guid id = default, string component = "") =>
        Record(kind, bytes, id, component, true);

    internal void Received(Packet kind, int bytes, Guid id = default, string component = "") =>
        Record(kind, bytes, id, component, false);

    private void Record(Packet kind, int bytes, Guid id, string component, bool outbound)
    {
        var key = (kind, id, component, outbound);
        if (!counters.TryGetValue(key, out var counter))
        {
            if (counters.Count >= 4096) key = (kind, Guid.Empty, "其他对象", outbound);
            if (!counters.TryGetValue(key, out counter)) counters.Add(key, counter = new());
        }
        counter.Count++;
        counter.Bytes += bytes;
    }

    public NetworkReport Sample(GameServer server)
    {
        var now = Stopwatch.GetTimestamp();
        double seconds = Math.Max(1e-6, Stopwatch.GetElapsedTime(previous, now).TotalSeconds);
        previous = now;
        var rows = new NetworkSample[counters.Count];
        int index = 0;
        foreach (var (key, counter) in counters)
        {
            rows[index++] = new(key.Kind.ToString(), key.Id, key.Component, key.Sent,
                counter.Count, counter.Bytes, (counter.Bytes - counter.LastBytes) / seconds);
            counter.LastBytes = counter.Bytes;
        }
        long tx = server.SentBytes, rx = server.ReceivedBytes;
        var report = new NetworkReport(server.Tick, seconds, tx, rx, (tx - sent) / seconds, (rx - received) / seconds, rows);
        sent = tx;
        received = rx;
        return report;
    }
}

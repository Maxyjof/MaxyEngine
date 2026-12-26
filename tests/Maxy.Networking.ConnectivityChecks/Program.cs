using Maxy.Networking;
using System.Diagnostics;
using System.Net;
using System.Numerics;
using LiteNetLib;

using var rendezvous = new Rendezvous();
using var server = new GameServer();
string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
string dll = Path.GetFullPath($"../../../../../src/Maxy.Relay/bin/{configuration}/net10.0/Maxy.Relay.dll", AppContext.BaseDirectory);
using var relay = Process.Start(new ProcessStartInfo("dotnet")
{
    ArgumentList = { dll, "--port", server.Port.ToString(), "--parent-pid", Environment.ProcessId.ToString() },
    CreateNoWindow = true,
    UseShellExecute = false,
    RedirectStandardOutput = true
})!;
try
{
    string ready = await relay.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)) ?? throw new IOException("Relay failed");
    int port = IPEndPoint.Parse(ready.Split(' ')[1]).Port;
    var a = rendezvous.Issue();
    var b = rendezvous.Issue();
    server.Offer(a.Host);
    server.Offer(b.Host);
    using var c1 = new GameClient("localhost", port, plan:a.Client);
    using var c2 = new GameClient("localhost", port, plan:b.Client);
    var clients = new List<GameClient> { c1, c2 };
    void Wait(string name, Func<bool> until)
    {
        var time = Stopwatch.StartNew();
        while (!until() && time.ElapsedMilliseconds < 5000)
        {
            rendezvous.Step();
            server.Step();
            foreach (var c in clients) c.Step(Vector2.UnitX);
            Thread.Sleep(5);
        }
        if (!until()) throw new Exception($"Timeout: {name}, path={string.Join(",", clients.Select(c => c.Path))}");
        Console.WriteLine($"PASS {name} ({time.ElapsedMilliseconds} ms)");
    }

    Wait("simultaneous paired UDP introductions", () => clients.All(c => c.Connected && c.Path == ConnectionPath.Direct && c.Players.Count == 2));
    var original = c1.Owner;
    c1.Reconnect();
    Wait("direct reconnect retains identity", () => c1.Connected && original == c1.Owner);

    var incomplete = rendezvous.Issue(300);
    using var c3 = new GameClient("localhost", port, plan:incomplete.Client);
    clients.Add(c3);
    Wait("no host registration falls back to Maxy.Relay", () => c3.Connected && c3.Path == ConnectionPath.Relay);

    // A registered endpoint with no game handshake simulates an unusable mapping.
    var blocked = rendezvous.Issue(400);
    var events = new EventBasedNetListener();
    bool attempted = false;
    events.ConnectionRequestEvent += request => { attempted = true; request.Reject(); };
    var sink = new NetManager(events) { IPv6Enabled = false };
    if (!sink.Start(IPAddress.Loopback, IPAddress.IPv6Loopback, 0)) throw new IOException();
    try
    {
        sink.SendUnconnectedMessage(blocked.Host.Invitation.ToByteArray(), blocked.Host.Coordinator);
        using var c4 = new GameClient("localhost", port, plan:blocked.Client);
        clients.Add(c4);
        Wait("unusable direct path falls back to Maxy.Relay", () => c4.Connected && c4.Path == ConnectionPath.Relay);
        sink.PollEvents();
        if (!attempted) throw new Exception("No initial direct connection attempt.");
        Wait("bidirectional traffic and unique identities over mixed paths", () => server.PlayerCount == 4 &&
            clients.Select(c => c.Owner).Distinct().Count() == 4 && clients.All(c => c.Players.Count == 4) &&
            server.Players.Single(p => p.Id == c4.Owner).Position.X > 4.2f);
        original = c4.Owner;
        c4.Reconnect();
        Wait("relay reconnect retains identity", () => c4.Connected && c4.Owner == original && c4.Path == ConnectionPath.Relay);
    }
    finally { sink.Stop(); }
}
finally
{
    if (!relay.WaitForExit(50)) relay.Kill();
    relay.WaitForExit();
}

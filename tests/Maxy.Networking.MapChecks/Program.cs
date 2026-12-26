using Maxy.Networking;

MapStreamingChecks.Run();

using var server = new GameServer();
using var a = new GameClient("localhost", server.Port, latency: 40, loss: 5);
using var b = new GameClient("localhost", server.Port);
List<GameClient> clients = [a,b];
void Frame()
{
    foreach (var client in clients) client.Step(default);
    server.Step();
    Thread.Sleep(2);
}
void Wait(string name, Func<bool> check)
{
    for (int i=0; i<500 && !check(); i++) Frame();
    if (!check()) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
Wait("connected", () => a.Players.Count == 2 && b.Players.Count == 2);
Guid id = a.Owner, digest = Guid.NewGuid();
var docks = Guid.NewGuid();
server.ChangeMap("广场", digest, ("Docks", docks));
Wait("shared offer", () => a.PendingMap?.Name == "广场" && b.PendingMap?.Name == "广场");
try { a.ReadyMap(1, Guid.NewGuid()); throw new Exception("accepted a different scene"); }
catch (InvalidDataException) { Console.WriteLine("PASS digest mismatch"); }
a.ReadyMap(1, digest);
for (int i=0; i<24; i++) Frame();
if (a.Connected || b.Connected || server.MapReady) throw new Exception("barrier bypass");
b.ReadyMap(1, digest);
Wait("barrier released", () => server.MapReady && a.Connected && b.Connected && a.Owner == id && b.MapName == "广场");

Wait("hint is separate from the live world", () => a.UpcomingMap == new MapOffer("Docks", 2, docks) &&
    a.MapName == "广场" && a.PendingMap == null && b.UpcomingMap == a.UpcomingMap);
using var late = new GameClient("localhost", server.Port);
clients.Add(late);
Wait("late join pending", () => late.PendingMap?.Revision == 1);
int tick = a.Tick;
Wait("existing players unaffected", () => a.Tick > tick + 15 && a.Players.Count == 2);
late.ReadyMap(1, digest);
Wait("late join replay", () => late.Connected && late.MapName == "广场" && a.Players.Count == 3);

Wait("late join receives prefetch", () => late.UpcomingMap == a.UpcomingMap);
server.ChangeMap("Docks", docks);
Wait("next scene", () => clients.All(c => c.PendingMap?.Revision == 2 && c.UpcomingMap == null));
try { a.ReadyMap(1, digest); throw new Exception("accepted stale ready"); }
catch (InvalidOperationException) { Console.WriteLine("PASS stale ack"); }
foreach (var client in clients) client.ReadyMap(2, client.PendingMap!.Value.Digest);
Wait("second commit", () => clients.All(c => c.Connected && c.MapRevision == 2 && c.MapName == "Docks"));
a.Reconnect();
Wait("resume handshake", () => a.PendingMap?.Revision == 2);
a.ReadyMap(2, a.PendingMap!.Value.Digest);
Wait("resume identity", () => a.Connected && a.Owner == id);
server.ChangeMap("Last", Guid.NewGuid());
Wait("final offer", () => clients.All(c => c.PendingMap?.Revision == 3));
a.ReadyMap(3, a.PendingMap!.Value.Digest);
b.ReadyMap(3, b.PendingMap!.Value.Digest);
for (int i=0; i<910; i++) Frame();
Wait("hung peer timed out", () => server.MapReady && a.MapName == "Last" && b.MapName == "Last" && a.Players.Count == 2);

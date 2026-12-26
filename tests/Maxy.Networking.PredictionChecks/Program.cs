using System.Numerics;
using Maxy.Networking;
using Maxy.Physics3D;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

var types = new NetworkTypes().Add<Throttle>().Add<NetworkRigidbody>();
using var room = new GameServer(types: types);
using var pilot = new GameClient("127.0.0.1", room.Port, latency: 50, types: types);
using var observer = new GameClient("127.0.0.1", room.Port, latency: 20, types: types);
void Step()
{
    room.Step();
    pilot.Step(default);
    observer.Step(default);
    Thread.Sleep(3);
}
void Wait(Func<bool> predicate)
{
    for (int i = 0; i < 400 && !predicate(); i++) Step();
    if (!predicate()) throw new TimeoutException("Replication timed out.");
}
Wait(() => pilot.Connected && observer.Connected);
var channel = room.Objects.Spawn<Throttle>(pilot.Owner);
var id = channel.Entity.Id;
Wait(() => pilot.Objects.Find<Throttle>(id) != null && observer.Objects.Find<Throttle>(id) != null);
var local = pilot.Objects.Find<Throttle>(id)!;
var remote = observer.Objects.Find<Throttle>(id)!;
var prediction = local.Entity.AddComponent<ClientPrediction<int, int>>();
prediction.Configure(local.Value, Throttle.Step, (sequence, input) => local.SendDriveRpc(pilot, sequence, input));
Check(!remote.SendDriveRpc(observer, 1, 1), "observer cannot drive the owner's object");
var replayed = 0;
void Correct()
{
    if (prediction.Reconcile(local.At, local.Ack, local.Value)) replayed += prediction.LastReplaySteps;
}
for (int i = 0; i < 60; i++)
{
    if (!prediction.TryPredict(i == 10 ? 20 : 1)) throw new Exception("Expected input");
    if (i == 0) Check(prediction.State == 1 && channel.Value == 0, "immediate owner prediction before UDP round trip");
    Step();
    Correct();
}
Wait(() => local.Ack == 60 && remote.Value == 59);
Correct();
Check(prediction.Pending == 0 && prediction.State == 59 && prediction.Corrections > 0 && replayed > 0 &&
    remote.Ack == 0 && channel.Requests == 60, $"server rejected impulse, replayed {replayed} inputs without RPC duplication");
Check(!prediction.Reconcile(local.At, 60, 500) && !prediction.Reconcile(local.At + 1, 61, 500) &&
    !prediction.Reconcile(local.At + 1, 59, 500) && prediction.State == 59, "duplicate, future ack and stale ack rejected");

prediction.Configure(1, Throttle.Step, (_, input) => input != 0, capacity: 2);
Check(!prediction.TryPredict(0) && prediction.Sequence == 0 && prediction.TryPredict(1) &&
    prediction.TryPredict(2) && !prediction.TryPredict(3) && prediction.State == 4, "rejected send and history backpressure");
Check(prediction.Reconcile(1, 1, 1) && prediction.State == 3 && prediction.TryPredict(3) &&
    prediction.Reconcile(2, 1, 2) && prediction.State == 7 && prediction.Pending == 2,
    "ring wrap and later server correction with unchanged ack");

using var host = new PhysicsHost();
using var server = host.CreateSimulation();
using var client = host.CreateSimulation();
Guid a = Guid.NewGuid(), b = Guid.NewGuid();
foreach (var sim in new[] { server, client })
{
    sim.AddBox(Guid.Empty, new(0, -.5f, 0), Quaternion.Identity, new(8, .5f, 8), false);
    sim.AddBox(a, new(-2, 5, 0), Quaternion.Identity, new(.25f));
    sim.AddBox(b, new(2, 4, 0), Quaternion.Identity, new(.25f));
}
var receiver = new RigidSnapshotReceiver(client, [a,b]);
var left = room.Objects.Spawn<NetworkRigidbody>();
var right = room.Objects.Spawn<NetworkRigidbody>();
left.SceneId = a;
right.SceneId = b;
left.AlwaysSample = right.AlwaysSample = true;
void Publish(NetworkRigidbody source)
{
    var frame = server.Read(source.SceneId);
    source.Capture(server.Tick, frame.Position, frame.Rotation, Vector3.One, frame.Velocity, frame.AngularVelocity);
}
(RigidState A, RigidState B) ReadPair()
{
    Publish(left);
    Publish(right);
    NetworkRigidbody? Read(GameClient player, NetworkRigidbody source) => player.Objects.Find<NetworkRigidbody>(source.Entity.Id);
    Wait(() => Read(pilot, left)?.Tick == server.Tick && Read(pilot, right)?.Tick == server.Tick &&
        Read(observer, left)?.Tick == server.Tick && Read(observer, right)?.Tick == server.Tick);
    RigidState Decode(NetworkRigidbody source)
    {
        var r = Read(pilot, source)!;
        return new(r.SceneId, r.Position, r.Rotation, r.Velocity, r.AngularVelocity);
    }
    return (Decode(left), Decode(right));
}
client.Step([new(a, new(2, 0, 0), new(0, 3, 0))]);
server.Step();
while (server.Tick < 12) { client.Step(); server.Step(); }
var old = ReadPair();
while (server.Tick < 15) { client.Step(); server.Step(); }
var next = ReadPair();
while (server.Tick < 30)
{
    RigidInput[] command = server.Tick == 20 ? [new(b, new(0, 1, 0), new(0, 0, 2))] : [];
    server.Step(command);
    client.Step(command);
}
var before = client.Read(a);
Check(receiver.Receive(12, old.A) == null && receiver.Receive(15, next.B) == null &&
    receiver.Receive(15, next.B) == null && client.Read(a) == before, "mixed and duplicate fragments never restore partial physics");
try
{
    receiver.Receive(15, next.A with { Rotation = default });
    throw new Exception("Invalid orientation was accepted");
}
catch (ArgumentException) { Check(client.Read(a) == before, "invalid shard cannot mutate the world"); }
Check(receiver.Receive(15, next.A) == ReconcileResult.Replayed &&
    receiver.Receive(12, old.B) == ReconcileResult.Stale && receiver.InterruptedFrames == 1 && receiver.ReplayedSteps == 15,
    "complete newer frame overtakes missing shard and replays 15 steps");
foreach (var body in new[] { a, b })
{
    var expected = server.Read(body);
    var actual = client.Read(body);
    Check(Vector3.Distance(expected.Position, actual.Position) < .001f &&
          Vector3.Distance(expected.Velocity, actual.Velocity) < .001f &&
          Math.Abs(Quaternion.Dot(expected.Rotation, actual.Rotation)) > .9999f &&
          Vector3.Distance(expected.AngularVelocity, actual.AngularVelocity) < .001f, "two-client UDP Jolt linear and angular convergence");
}
var corrected = client.Read(a);
Check(Vector3.Distance(receiver.Sample(a).Position, before.Position) < .001f &&
    Vector3.Distance(corrected.Position, before.Position) > .9f, "immediate solver correction with continuous visual pose");
receiver.AdvancePresentation(.04f);
Check(Vector3.Distance(receiver.Sample(a).Position, Vector3.Lerp(corrected.Position, before.Position, .5f)) < .001f &&
    client.Read(a) == corrected, "halfway visual compensation isolated from simulation");
receiver.AdvancePresentation(.05f);
Check(receiver.Sample(a) == corrected, "visual convergence");
while (server.Tick < 100) { client.Step(); server.Step(); }
var floor = ReadPair();
receiver.Receive(100, floor.B);
Check(receiver.Receive(100, floor.A) == ReconcileResult.Restored && client.Read(a).Position.Y is > .2f and < .3f,
    "contact snapshot after replay");
while (server.Tick < 103) server.Step();
var future = ReadPair();
receiver.Receive(103, future.B);
Check(receiver.Receive(103, future.A) == ReconcileResult.Reset && receiver.Sample(a) == client.Read(a) &&
    client.Tick == 103, "server leads, reset without visual smear");

public sealed partial class Throttle : Maxy.Component
{
    [Replicated] public int At { get; private set; }
    [Replicated(OwnerOnly = true)] public int Ack { get; private set; }
    [Replicated] public int Value { get; private set; }
    public int Requests { get; private set; }
    private readonly Queue<(int Sequence, int Input)> commands = [];
    public static int Step(int value, int input) => value + input;

    [ServerRpc]
    private void Drive(int sequence, int input)
    {
        Requests++;
        if (commands.Count >= 256 || sequence != Ack + commands.Count + 1) return;
        commands.Enqueue((sequence, input));
    }

    public override void Update(float dt)
    {
        if (!commands.TryDequeue(out var command)) return;
        Ack = command.Sequence;
        At++;
        // Reject impossible movement while still acknowledging the request.
        if (command.Input is >= -1 and <= 1) Value = Step(Value, command.Input);
    }
}

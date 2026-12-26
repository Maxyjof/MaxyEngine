using System.Numerics;
using LiteNetLib.Utils;
using Maxy;
using Maxy.Networking;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

using var world = new World();
Transform[] Rig(int n)
{
    var result = new Transform[n];
    for (int i = 0; i < n; i++)
    {
        result[i] = world.CreateEntity("Bone" + i).Transform;
        if (i > 0) result[i].Parent = result[(i - 1) / 2];
    }
    return result;
}

var rig = Guid.NewGuid();
var input = Rig(96);
var output = Rig(96);
var src = new NetworkSkeleton();
var dst = new NetworkSkeleton();
var random = new Random(412);
float Value() => random.NextSingle() * 2 - 1;
float maxAngle = 0, maxDistance = 0;
var writer = new NetDataWriter();
for (int frame = 0; frame < 128; frame++)
{
    foreach (var node in input)
    {
        node.Position = new(Value(), Value(), Value());
        node.Rotation = new(Value(), Value(), Value(), Value());
    }
    src.Capture(frame * 3, rig, input);
    writer.Reset();
    src.WriteSnapshot(writer, false);
    if (!dst.TryReadSnapshot(new NetDataReader(writer.CopyData()), false)) throw new Exception("Decode");
    dst.Update(.2f);
    if (!dst.ApplyTo(rig, output)) throw new Exception("Apply");
    for (int i = 0; i < input.Length; i++)
    {
        var diff = Quaternion.Conjugate(input[i].Rotation) * output[i].Rotation;
        float angle = 2 * MathF.Atan2(new Vector3(diff.X, diff.Y, diff.Z).Length(), Math.Abs(diff.W));
        maxAngle = Math.Max(maxAngle, angle * (180f / MathF.PI));
        maxDistance = Math.Max(maxDistance, Vector3.Distance(input[i].Position, output[i].Position));
    }
}
Check(maxAngle < .3f && maxDistance < .00087f,
    $"12288 samples, max local angle {maxAngle:F4} deg, position {maxDistance * 1000:F4} mm");
Check(writer.Length == 1002, $"96 bones full payload {writer.Length} B");
var baseline = src.Tick;
input[0].Rotation = -input[0].Rotation;
Check(!src.Capture(baseline + 3, rig, input), "equivalent quaternion suppressed");
input[32].Position = new(0, -3, 0);
Check(src.Capture(baseline + 6, rig, input), "single bone changed");
writer.Reset();
src.WriteSince(writer, baseline);
var delta = writer.CopyData();
Check(delta.Length == 53, $"1 changed bone payload {delta.Length} B");
Check(!new NetworkSkeleton().TryReadSnapshot(new NetDataReader(delta), false), "missing baseline rejected");
for (int i = 0; i < delta.Length; i++)
    if (dst.TryReadSnapshot(new NetDataReader(delta[..i]), false)) throw new Exception("Truncation");
var invalid = delta.ToArray();
Array.Fill(invalid, (byte)255, delta.Length - 4, 4);
Check(!dst.TryReadSnapshot(new NetDataReader(invalid), false) && dst.Tick == baseline,
    "truncated and malformed packets reject atomically");
Check(dst.TryReadSnapshot(new NetDataReader(delta), false), "valid delta after rejection");
Check(!dst.TryReadSnapshot(new NetDataReader(delta), false), "duplicate delta rejected");
Check(!dst.ApplyTo(Guid.NewGuid(), output) && !dst.ApplyTo(rig, output.AsSpan(1)), "wrong rig or count rejected");
var old = output[32].Position;
dst.Update(.05f);
dst.ApplyTo(rig, output);
Check(Vector3.Distance(output[32].Position, Vector3.Lerp(old, input[32].Position, .5f)) < .001f, "halfway interpolation");
dst.Update(.05f);
dst.ApplyTo(rig, output);
Check(Vector3.Distance(output[32].Position, input[32].Position) < .001f, "convergence");
input[21].Position = new(50, 0, 0);
try { src.Capture(baseline + 9, rig, input); throw new Exception("Range"); }
catch (ArgumentOutOfRangeException) { Check(src.Tick == baseline + 6, "overflow rejected without mutation"); }

var types = new NetworkTypes().Add<NetworkSkeleton>();
using var server = new GameServer(types: types);
using var peer = new GameClient("127.0.0.1", server.Port, types: types);
var clients = new List<GameClient> { peer };
void Wait(string name, Func<bool> complete)
{
    for (int i = 0; i < 400 && !complete(); i++)
    {
        server.Step();
        foreach (var c in clients) c.Step(default);
        Thread.Sleep(3);
    }
    Check(complete(), name);
}
Wait("real UDP session", () => peer.Connected);
var channel = server.Objects.Spawn<NetworkSkeleton>(peer.Owner);
var id = channel.Entity.Id;
channel.SceneId = Guid.NewGuid();
var arm = Rig(3);
var replica = Rig(3);
arm[1].Position = Vector3.UnitX;
arm[2].Position = Vector3.UnitY;
channel.Capture(server.Tick, rig, arm);
Wait("initial pose and identity over UDP", () =>
    peer.Objects.Find<NetworkSkeleton>(id) is { } remote && remote.SceneId == channel.SceneId &&
    remote.ApplyTo(rig, replica) && replica[1].Position == Vector3.UnitX);
int tick = server.Tick;
Wait("wait for sampling", () => server.Tick >= tick + 3);
arm[0].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
channel.Capture(server.Tick, rig, arm);
Wait("rotation delta updates child world position", () =>
    peer.Objects.Find<NetworkSkeleton>(id)!.ApplyTo(rig, replica) &&
    Vector3.Distance(replica[1].WorldPosition, Vector3.UnitY) < .004f);
using var late = new GameClient("127.0.0.1", server.Port, latency: 34, types: types);
clients.Add(late);
Wait("delayed late join gets complete state", () =>
    late.Objects.Find<NetworkSkeleton>(id)?.ApplyTo(rig, replica) == true &&
    Vector3.Distance(replica[1].WorldPosition, Vector3.UnitY) < .004f);
server.Objects.VisibleTo = (viewer, _) => viewer == peer.Owner;
Wait("interest exit", () => late.Objects.Find<NetworkSkeleton>(id) == null);
arm[1].Position = Vector3.UnitX * 2;
channel.Capture(server.Tick, rig, arm);
server.Objects.VisibleTo = null;
Wait("visibility re-entry gets new state", () => late.Objects.Find<NetworkSkeleton>(id)?.ApplyTo(rig, replica) == true &&
    Vector3.Distance(replica[1].WorldPosition, Vector3.UnitY * 2) < .008f);
channel.Entity.Destroy();
Wait("despawn", () => clients.All(c => c.Objects.Find<NetworkSkeleton>(id) == null));

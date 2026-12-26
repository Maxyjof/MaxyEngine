using Maxy.Networking;
using System.Numerics;

static void Check(bool result, string name)
{
    if (!result) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

for (int rate = 1; rate <= 20; rate++)
{
    var sample = new NetworkTransform { SyncRate = rate };
    int count = 0;
    for (int i = 0; i < 600; i++)
        if (sample.Capture(i, Vector3.UnitX * i, Quaternion.Identity, Vector3.One)) count++;
    if (count != rate * 10) throw new Exception($"rate {rate}: {count}");
}
Console.WriteLine("PASS every 1..20 Hz rate over 600 simulation steps");

var types = new NetworkTypes().AddSceneSync();
using var room = new GameServer(types: types);
using var first = new GameClient("localhost", room.Port, latency: 33, types: types);
using var second = new GameClient("localhost", room.Port, types: types);
var hidden = Guid.Empty;
room.Objects.VisibleTo = (viewer, _) => viewer != hidden;
room.EnableSceneVisibility();

void Frame()
{
    first.Step(default);
    second.Step(default);
    room.Step();
    Thread.Sleep(3);
}

void Wait(string name, Func<bool> ready)
{
    for (int i = 0; i < 400 && !ready(); i++) Frame();
    Check(ready(), name);
}
Wait("independent clients", () => first.Players.Count == 2 && second.Players.Count == 2);

var scene = Guid.NewGuid();
var visual = room.Objects.Spawn<NetworkTransform>(first.Owner);
var body = room.Objects.Spawn<NetworkRigidbody>();
var anim = room.Objects.Spawn<NetworkAnimator>();
visual.SceneId = body.SceneId = anim.SceneId = scene;
var p = room.Players.Single(x => x.Id == first.Owner).Position;
var origin = new Vector3(p.X, 0, p.Y);
visual.VisibilityRange = 1;
visual.VisibilityPosition = origin;
visual.Capture(0, Vector3.Zero, Quaternion.Identity, Vector3.One);
body.Capture(0, origin, Quaternion.Identity, Vector3.One, Vector3.UnitY, Vector3.UnitZ);
anim.Capture(0, 11, .2f, 1, new(1, 2, 3, 4));
var visualId = visual.Entity.Id;
NetworkTransform? View(GameClient c) => c.Objects.Find<NetworkTransform>(visualId);
NetworkRigidbody? Body(GameClient c) => c.Objects.Find<NetworkRigidbody>(body.Entity.Id);
NetworkAnimator? Animation(GameClient c) => c.Objects.Find<NetworkAnimator>(anim.Entity.Id);
Wait("visible channels", () => View(first)?.SceneId == scene && Body(second)?.SceneId == scene &&
    Animation(second)?.SceneId == scene && Animation(first)?.PlaybackTime > .2f);
Check(View(second) == null && first.Objects.OwnerOf(visualId) == first.Owner, "radius and ownership");
Check(Body(second)!.Velocity == Vector3.UnitY && Body(second)!.AngularVelocity == Vector3.UnitZ &&
    Body(second)!.Transform.Position == origin, "initial pose and velocity");
Check(Animation(first)!.State == 11 && Animation(first)!.Parameters == new Vector4(1, 2, 3, 4), "animation parameters");
var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1.2f);
var scale = new Vector3(1, 2, 3);
Check(visual.Capture(3, Vector3.UnitX, rotation, scale) &&
    !visual.Capture(6, Vector3.UnitX, -rotation, scale), "opposite quaternion signs do not generate redundant updates");
Wait("authoritative pose", () => View(first)?.Tick == 3);
Check(View(first)!.Transform.Position.X is > 0 and < 1, "interpolation starts between poses");
Wait("presentation converges", () => View(first)!.Transform.Position == Vector3.UnitX);
Check(View(first)!.Transform.Scale == scale && Quaternion.Dot(View(first)!.Transform.Rotation, rotation) > .9999f,
    "nonuniform scale and rotation");
body.AlwaysSample = true;
body.Capture(3, origin, Quaternion.Identity, Vector3.One, Vector3.UnitY, Vector3.UnitZ);
anim.Capture(3, 12, .5f, 0, Vector4.Zero);
Wait("stationary rollback frame and paused animation", () => Body(second)?.Tick == 3 &&
    Animation(first) is { State: 12, PlaybackTime: .5f, Speed: 0 });
visual.VisibilityRange = 0;
Wait("unlimited visibility replays unchanged pose", () => View(second)?.Transform.Position == Vector3.UnitX);
hidden = second.Owner;
Wait("game visibility filter retained", () => second.Objects.Entities.Count == 0);
hidden = Guid.Empty;
Wait("visibility restored", () => second.Objects.Entities.Count == 3);
visual.Entity.Destroy();
Wait("removed on both replicas", () => View(first) == null && View(second) == null);

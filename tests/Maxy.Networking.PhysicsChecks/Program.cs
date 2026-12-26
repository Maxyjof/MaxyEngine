using Maxy.Networking;
using Maxy.Physics3D;
using System.Numerics;

var registry = new NetworkTypes().Add<BodyPose>();
using var host = new PhysicsHost();
using var physics = host.CreateBoard(new(-3, 0), [new Obstacle(Vector2.Zero, 1, 0)]);
using var room = new GameServer(types: registry);
using var a = new GameClient("127.0.0.1", room.Port, types: registry);
using var b = new GameClient("127.0.0.1", room.Port, types: registry);
var body = room.Objects.Spawn<BodyPose>();
var id = body.Entity.Id;
void Advance(Vector2 velocity, int steps)
{
    for (int i=0; i<steps; i++)
    {
        body.Position = physics.Step(velocity, 1f/Motor.TickRate);
        room.Step();
        a.Step(default);
        b.Step(default);
        Thread.Sleep(3);
    }
}
void Compare(string phase)
{
    Advance(default, 30);
    foreach (var client in new[]{a,b})
    {
        var replica = client.Objects.Find<BodyPose>(id);
        if (replica == null || Vector2.Distance(replica.Position,body.Position) > .002f)
            throw new Exception("Divergent Jolt replica");
    }
    Console.WriteLine($"PASS {phase}: {body.Position}");
}
Advance(new(3,0),100);
Compare("blocked by server obstacle");
if (body.Position.X is > -.8f or < -1.1f) throw new Exception("Obstacle ignored");
Advance(new(-2,0),60);
Compare("moved away");
if (body.Position.X > -2.7f) throw new Exception("No movement");

Prediction.Run(host);

public partial class BodyPose : Maxy.Component
{
    [Replicated] public Vector2 Position;
    public override void Update(float dt) => Transform.Position = new(Position.X, 0, Position.Y);
}

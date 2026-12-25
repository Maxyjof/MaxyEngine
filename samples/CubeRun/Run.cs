using System.Numerics;
using Maxy;
using Maxy.Physics3D;

namespace CubeRun;

public sealed class Run : Component, IDisposable
{
    public const float StepSeconds = 1f / 60;
    private readonly World world = new();
    private readonly BoardPhysics board;
    private readonly Scene scene;
    private Vector2 input;
    public Dictionary<Item, PropScript> Scripts { get; } = [];
    public Vector2 Position { get; private set; }
    public HashSet<Item> Collected { get; } = [];
    public bool Won { get; private set; }
    public int Ticks { get; private set; }
    public double Seconds => Ticks / 60.0;

    public Run(PhysicsHost host, Scene snapshot)
    {
        snapshot.Validate();
        scene = snapshot;
        Position = scene.Items.Single(i => i.Kind == "Player").Position;

        world.Add(this);
        foreach (var item in scene.Items.Where(i => i.Script != ""))
        {
            PropScript script = ScriptCatalog.Create(item.Script);
            Scripts.Add(item, script);
            world.Add(script);
        }
        board = host.CreateBoard(Position, scene.Items.Where(i => i.Kind == "Wall").Select(i => new Obstacle(i.Position, i.Scale, i.Yaw * MathF.PI / 180)));
    }

    public void Advance(Vector2 direction)
    {
        if (Won) return;
        input = direction.LengthSquared() > 1 ? Vector2.Normalize(direction) : direction;
        world.Tick(StepSeconds);
    }

    public override void Update(float deltaSeconds)
    {
        Ticks++;
        Position = board.Step(input * scene.Speed, deltaSeconds);
        foreach (var item in scene.Items)
        {
            if (Vector2.DistanceSquared(item.Position, Position) > .7f * .7f) continue;
            if (item.Kind == "Gem") Collected.Add(item);
            if (item.Kind == "Goal" && Collected.Count == scene.Total) Won = true;
        }
    }

    public void Dispose() => board.Dispose();
}

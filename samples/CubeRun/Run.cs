using System.Numerics;
using Maxy;
using Maxy.Physics3D;
using Maxy.Runtime;

namespace CubeRun;

public sealed class Run : IPlaySession
{
    public const float StepSeconds = 1f / 60;
    private readonly World world = new();
    private readonly BoardPhysics board;
    private readonly Entity player;
    private readonly Node[] gems;
    private readonly Node goal;
    private readonly HashSet<Guid> collected = [];
    private readonly Dictionary<Guid, PropScript> scripts = [];
    private Vector2 input;
    private bool disposed;

    public Vector2 Position => new(player.Transform.Position.X, player.Transform.Position.Z);
    public IReadOnlySet<Guid> Collected => collected;
    public IReadOnlyDictionary<Guid, PropScript> Scripts => scripts;
    public bool Won { get; private set; }
    public int Ticks { get; private set; }
    public double Seconds => Ticks * (1.0 / 60);
    public string Hud => $"◆  {Collected.Count} / {gems.Length}      ·      {Seconds:0.0} s      ·      " +
        (Unlocked ? "出口已开启" : "收集金色晶体");
    public string Hint => "WASD / 方向键  移动";
    public string? Result => Won ? $"通关！   {Seconds:0.00} 秒" : null;
    public bool Unlocked => Collected.Count == gems.Length;

    // Simulation is driven by a component on the player, registered in the same world as prop scripts.
    private sealed class Pilot(Run run, float speed) : Component
    {
        public override void Update(float deltaSeconds)
        {
            var p = run.board.Step(run.input * speed, deltaSeconds);
            Transform.Position = new(p.X, 0, p.Y);
        }
    }

    public Run(PhysicsHost host, Document snapshot)
    {
        CubeRules.Validate(snapshot);
        var scene = snapshot;
        goal = scene.Items.Single(i => i.Kind == "Goal");
        gems = scene.Items.Where(i => i.Kind == "Gem").ToArray();
        try
        {
            foreach (var node in scene.Items)
            {
                var entity = world.CreateEntity(node.Name, node.Id);
                if (node.Script != "")
                    scripts.Add(node.Id, entity.AddComponent(ScriptCatalog.Create(node.Script)));
            }
            foreach (var node in scene.Items)
            {
                var transform = world.Find(node.Id)!.Transform;
                if (node.Parent is Guid pid)
                    transform.Parent = world.Find(pid)?.Transform ?? throw new InvalidDataException("找不到父实体");
                ApplyPose(transform, node);
            }
            var actor = scene.Items.Single(i => i.Kind == "Player");
            player = world.Find(actor.Id)!;
            player.AddComponent(new Pilot(this, GameModule.PlayerSpeed.Read(actor)));
            board = host.CreateBoard(Position, scene.Items.Where(i => i.Kind == "Wall")
                .Select(i => new Obstacle(i.Position, i.Scale, i.Yaw * MathF.PI / 180)));
        }
        catch
        {
            world.Dispose();
            throw;
        }
    }

    private void ApplyPose(Transform transform, Node item)
    {
        const float rad = MathF.PI / 180;
        scripts.TryGetValue(item.Id, out var script);
        transform.Position = new(item.X, item.Y + (script?.Lift ?? 0), item.Z);
        transform.Rotation = Quaternion.CreateFromYawPitchRoll(
            item.Yaw * rad + (script?.Angle ?? 0), item.Pitch * rad, item.Roll * rad);
        transform.Scale = new(item.Scale, item.Scale * item.ScaleY, item.Scale * item.ScaleZ);
    }

    // Component previews may replace Node records. Bind by persistent IDs and compose through the live hierarchy.
    internal void SyncVisuals(Document frame)
    {
        foreach (var node in frame.Items)
            if (node.Kind != "Player")
                ApplyPose(world.Find(node.Id)!.Transform, node);
    }

    internal Matrix4x4 Matrix(Node item) => world.Find(item.Id)!.Transform.WorldMatrix;

    public void Step(Vector2 direction)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Won) return;
        input = direction.LengthSquared() > 1 ? Vector2.Normalize(direction) : direction;
        world.Tick(StepSeconds);
        Ticks++;
        foreach (var gem in gems)
            if (Vector2.DistanceSquared(gem.Position, Position) <= .7f * .7f)
                collected.Add(gem.Id);
        Won = Unlocked && Vector2.DistanceSquared(goal.Position, Position) <= .7f * .7f;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { world.Dispose(); }
        finally { board.Dispose(); }
    }
}

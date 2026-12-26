using System.Numerics;
using Maxy;
using Maxy.Physics3D;
using Maxy.Runtime;

namespace CubeRun;

public sealed class Run : ILiveEditSession
{
    public const float StepSeconds = 1f / 60;
    private readonly World world = new();
    private readonly PhysicsHost host;
    private BoardPhysics board;
    private float speed;
    private readonly Entity player;
    private Node[] gems;
    private Node goal;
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
    private sealed class Pilot(Run run) : Component
    {
        public override void Update(float deltaSeconds)
        {
            var p = run.board.Step(run.input * run.speed, deltaSeconds);
            Transform.Position = new(p.X, 0, p.Y);
        }
    }

    public Run(PhysicsHost host, Document snapshot)
    {
        this.host = host;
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
            speed = GameModule.PlayerSpeed.Read(actor);
            player.AddComponent(new Pilot(this));
            board = CreateBoard(Position, scene);
        }
        catch
        {
            world.Dispose();
            throw;
        }
    }

    private BoardPhysics CreateBoard(Vector2 position, Document scene)
        => host.CreateBoard(position, scene.Items.Where(i => i.Kind == "Wall")
            .Select(i => new Obstacle(i.Position, i.Scaling, i.Yaw * MathF.PI / 180)));

    public void ApplyEdit(Document previous, Document next)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var actor = next.Items.Single(n => n.Kind == "Player");
        var prior = previous.Items.Single(n => n.Kind == "Player");
        var velocity = GameModule.PlayerSpeed.Read(actor);
        // Only rebuild the collision board when a collider moves. The game clock,
        // collected gems, player motion and world components survive the edit.
        if (actor.Position != prior.Position || next.Items.Where((n, i) =>
                n.Kind == "Wall" && n.Local != previous.Items[i].Local).Any())
        {
            var position = new Vector2(actor.X == prior.X ? Position.X : actor.X,
                actor.Z == prior.Z ? Position.Y : actor.Z);
            var replacement = CreateBoard(position, next);
            board.Dispose();
            board = replacement;
            player.Transform.Position = new(position.X, 0, position.Y);
        }
        player.Transform.Rotation = actor.Rotation;
        speed = velocity;
        goal = next.Items.Single(n => n.Kind == "Goal");
        gems = next.Items.Where(n => n.Kind == "Gem").ToArray();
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

    // Keep the 0.7 unit pickup radius at unit scale. Only the trigger scales, not the player.
    bool InsideTrigger(Node item)
    {
        var d = Position - item.Position;
        var local = Vector3.Transform(new Vector3(d.X, 0, d.Y), Quaternion.Conjugate(item.Rotation));
        var radii = new Vector2(.36f) + .34f * new Vector2(item.Scaling.X, item.Scaling.Z);
        return (new Vector2(local.X, local.Z) / radii).LengthSquared() <= 1;
    }

    public void Step(Vector2 direction)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Won) return;
        input = direction.LengthSquared() > 1 ? Vector2.Normalize(direction) : direction;
        world.Tick(StepSeconds);
        Ticks++;
        foreach (var gem in gems)
            if (InsideTrigger(gem))
                collected.Add(gem.Id);
        Won = Unlocked && InsideTrigger(goal);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { world.Dispose(); }
        finally { board.Dispose(); }
    }
}

using System.Numerics;
using JoltPhysicsSharp;
using Maxy;
using Maxy.Runtime;

namespace PhysicsPlayground;

sealed class Session : ILiveEditSession
{
    internal sealed class Cargo(BodyID id, Entity entity, Vector3 start, float size, int tint)
    {
        public readonly BodyID Body = id;
        public readonly Entity Entity = entity;
        public Vector3 Start = start;
        public float Size = size;
        public readonly int Tint = tint;
        public int HitFrame = -1;
    }

    private readonly World world = new();
    private readonly ObjectLayerPairFilterTable pairs;
    private readonly BroadPhaseLayerInterfaceTable layers;
    private readonly ObjectVsBroadPhaseLayerFilterTable filter;
    private readonly PhysicsSystem physics;
    private readonly JobSystemThreadPool jobs;
    private readonly TempAllocator memory;
    private readonly List<BodyID> bodies = [];
    private readonly BodyID driver;
    private float speed;
    private bool disposed;
    internal Entity Vehicle { get; }
    internal List<Cargo> Crates { get; } = [];
    internal int Frame { get; private set; }
    internal int Hits { get; private set; }
    private int Target => (Crates.Count * 2 + 2) / 3;
    private int winFrame;
    public string Hud => $"港口大冲撞    /    撞散 {Math.Min(Target, Hits)} / {Target}    ·    {Frame / 60f:F1} 秒";
    public string Hint => "WASD / 方向键  驾驶     ·     撞散彩色箱堆";
    public string? Result => winFrame != 0 && Frame >= winFrame + 45
        ? $"码头清场成功！   {winFrame / 60f:F1} 秒" : null;

    internal Session(Document scene)
    {
        if (!Foundation.Init(false)) throw new InvalidOperationException("Jolt 初始化失败");
        try
        {
            jobs = new JobSystemThreadPool();
            memory = TempAllocator.CreateImplWithMallocFallback(12 * 1024 * 1024);
            pairs = new(2);
            layers = new(2, 2);
            pairs.EnableCollision(0, 1);
            pairs.EnableCollision(1, 1);
            layers.MapObjectToBroadPhaseLayer(0, 0);
            layers.MapObjectToBroadPhaseLayer(1, 1);
            filter = new(layers, 2, pairs, 2);
            physics = new(new PhysicsSystemSettings
            {
                MaxBodies = 512,
                MaxBodyPairs = 4096,
                MaxContactConstraints = 4096,
                ObjectLayerPairFilter = pairs,
                BroadPhaseLayerInterface = layers,
                ObjectVsBroadPhaseLayerFilter = filter
            });
            physics.Gravity = new(0, -13.5f, 0);
            Box(new(0, -.3f, 0), new(7.5f, .3f, 5.5f), 0);
            foreach (int side in new[] { -1, 1 })
            {
                Box(new(7.25f * side, 5, 0), new(.25f, 5.5f, 5.5f), 0);
                Box(new(0, 5, 5.25f * side), new(7.5f, 5.5f, .25f), 0);
            }
            var player = scene.Items.Single(i => i.Kind == "Driver");
            speed = GameModule.DriverSpeed.Read(player);
            Vehicle = world.CreateEntity(player.Name, player.Id);
            var position = new Vector3(player.X, .51f, player.Z);
            var yaw = player.Yaw * MathF.PI / 180;
            driver = Box(position, new(.62f, .48f, .62f), yaw, true, true);
            Vehicle.Transform.Position = position;
            Vehicle.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
            foreach (var stack in scene.Items.Where(n => n.Kind != "Driver"))
            {
                for (int i = 0; i < GameModule.Count(stack.Kind); i++)
                {
                    float size = GameModule.Side * stack.Scale;
                    var start = new Vector3(stack.X, (size + .005f) * i + size / 2 + .003f, stack.Z);
                    float radians = stack.Yaw * MathF.PI / 180;
                    var body = Box(start, new(size / 2), radians, true);
                    var entity = world.CreateEntity($"{stack.Name} • {i + 1}");
                    entity.Transform.Position = start;
                    entity.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, radians);
                    Crates.Add(new(body, entity, start, size, Yard.Tint(stack.Kind, i)));
                }
            }
            physics.OptimizeBroadPhase();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private BodyID Box(Vector3 center, Vector3 half, float yaw, bool dynamic = false, bool isDriver = false)
    {
        using var shape = new BoxShape(half, .025f) { Density = isDriver ? 1200f : 125f };
        using var settings = new BodyCreationSettings(shape, center, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw),
            dynamic ? MotionType.Dynamic : MotionType.Static, dynamic ? 1u : 0u);
        settings.Friction = isDriver ? .1f : .52f;
        settings.Restitution = dynamic ? .15f : .02f;
        if (isDriver)
        {
            settings.AllowedDOFs = AllowedDOFs.TranslationX | AllowedDOFs.TranslationZ;
            settings.LinearDamping = 0;
            settings.GravityFactor = 0;
            settings.MotionQuality = MotionQuality.LinearCast;
            settings.AllowSleeping = false;
        }
        var id = physics.BodyInterface.CreateAndAddBody(settings, dynamic ? Activation.Activate : Activation.DontActivate);
        bodies.Add(id);
        return id;
    }

    public void ApplyEdit(Document previous, Document next)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var api = physics.BodyInterface;
        int crateIndex = 0;
        for (int i = 0; i < next.Items.Length; i++)
        {
            var node = next.Items[i];
            var prior = previous.Items[i];
            if (node.Kind == "Driver")
            {
                speed = GameModule.DriverSpeed.Read(node);
                if (prior.Local == node.Local) continue;
                var position = Vehicle.Transform.Position;
                if (node.X != prior.X) position.X = node.X;
                if (node.Z != prior.Z) position.Z = node.Z;
                api.SetPositionAndRotation(driver, position, node.Rotation, Activation.Activate);
                Vehicle.Transform.Position = position;
                Vehicle.Transform.Rotation = node.Rotation;
                continue;
            }

            // Each authored stack corresponds to several dynamic bodies. Reposition
            // only the edited stack and retain the simulation of unrelated bodies.
            for (int j = 0; j < GameModule.Count(node.Kind); j++)
            {
                var crate = Crates[crateIndex++];
                if (prior.Local == node.Local) continue;
                float size = GameModule.Side * node.Scale;
                if (crate.Size != size)
                {
                    using var shape = new BoxShape(new Vector3(size / 2), .025f) { Density = 125f };
                    api.SetShape(crate.Body, shape, true, Activation.Activate);
                    crate.Size = size;
                }
                crate.Start = new(node.X, (size + .005f) * j + size / 2 + .003f, node.Z);
                api.SetPositionAndRotation(crate.Body, crate.Start, node.Rotation, Activation.Activate);
                api.SetLinearAndAngularVelocity(crate.Body, Vector3.Zero, Vector3.Zero);
                crate.Entity.Transform.Position = crate.Start;
                crate.Entity.Transform.Rotation = node.Rotation;
            }
        }
    }

    public void Step(Vector2 input)
    {
        if (winFrame != 0 && Frame >= winFrame + 45) return;
        Frame++;
        var api = physics.BodyInterface;
        if (input.LengthSquared() > 1) input = Vector2.Normalize(input);
        api.SetLinearVelocity(driver, new Vector3(input.X, 0, input.Y) * speed);
        var result = physics.Update(1f / 60, 2, memory, jobs);
        if ((int)result != 0) throw new InvalidOperationException(result.ToString());
        Vehicle.Transform.Position = api.GetPosition(driver);
        foreach (Cargo crate in Crates)
        {
            var transform = crate.Entity.Transform;
            transform.Position = api.GetPosition(crate.Body);
            transform.Rotation = api.GetRotation(crate.Body);
            if (crate.HitFrame >= 0) continue;
            bool tipped = Vector3.Transform(Vector3.UnitY, transform.Rotation).Y < .62f;
            if (tipped || Vector3.DistanceSquared(transform.Position, crate.Start) > crate.Size * crate.Size * .81f)
            {
                crate.HitFrame = Frame;
                if (++Hits == Target) winFrame = Frame;
            }
        }
        world.Tick(1f / 60);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        world.Dispose();
        foreach (var id in bodies) physics.BodyInterface.RemoveAndDestroyBody(id);
        physics?.Dispose();
        filter?.Dispose();
        layers?.Dispose();
        pairs?.Dispose();
        memory?.Dispose();
        jobs?.Dispose();
        Foundation.Shutdown();
    }
}

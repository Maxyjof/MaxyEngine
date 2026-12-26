using System.Numerics;
using JoltPhysicsSharp;
using Maxy;
using Maxy.Runtime;

namespace PhysicsPlayground;

sealed partial class Session : ILiveEditSession, IPhysicsDebug
{
    internal sealed class Cargo(BodyID id, Entity entity, Node stack, Vector3 start, Vector3 size, int tint)
    {
        public readonly BodyID Body = id;
        public readonly Entity Entity = entity;
        public readonly Guid Stack = stack.Id;
        public Vector3 Start = start;
        public Quaternion InitialOrientation = stack.Rotation;
        public Vector3 Size = size;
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
            Box(new(0, -.3f, 0), new(7.5f, .3f, 5.5f), Quaternion.Identity);
            foreach (int side in new[] { -1, 1 })
            {
                Box(new(7.25f * side, 5, 0), new(.25f, 5.5f, 5.5f), Quaternion.Identity);
                Box(new(0, 5, 5.25f * side), new(7.5f, 5.5f, .25f), Quaternion.Identity);
            }
            var player = scene.Items.Single(i => i.Kind == "Driver");
            speed = GameModule.DriverSpeed.Read(player);
            Vehicle = world.CreateEntity(player.Name, player.Id);
            var position = new Vector3(player.X, .51f, player.Z);
            driverNode = player.Id;
            driver = Box(position, GameModule.DriverHalf, player.Rotation, true, true);
            Vehicle.Transform.Position = position;
            Vehicle.Transform.Rotation = player.Rotation;
            foreach (var stack in scene.Items.Where(n => n.Kind != "Driver"))
            {
                stackRanges[stack.Id] = (Crates.Count, GameModule.Count(stack.Kind));
                for (int i = 0; i < GameModule.Count(stack.Kind); i++)
                {
                    var size = GameModule.Side * stack.Scaling;
                    var start = GameModule.CrateCenter(stack, i);
                    var body = Box(start, size / 2, stack.Rotation, true);
                    var entity = world.CreateEntity($"{stack.Name} • {i + 1}");
                    entity.Transform.Position = start;
                    entity.Transform.Rotation = stack.Rotation;
                    Crates.Add(new(body, entity, stack, start, size, Yard.Tint(stack.Kind, i)));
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

    private BodyID Box(Vector3 center, Vector3 half, Quaternion rotation, bool dynamic = false, bool isDriver = false)
    {
        using var shape = new BoxShape(half, .025f) { Density = isDriver ? 1200f : 125f };
        using var settings = new BodyCreationSettings(shape, center, rotation,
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
        restorePose = null;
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
                var size = GameModule.Side * node.Scaling;
                if (crate.Size != size)
                {
                    using var shape = new BoxShape(size / 2, .025f) { Density = 125f };
                    api.SetShape(crate.Body, shape, true, Activation.Activate);
                    crate.Size = size;
                }
                crate.Start = GameModule.CrateCenter(node, j);
                crate.InitialOrientation = node.Rotation;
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
        restorePose = null;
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
            bool tipped = Vector3.Dot(Vector3.Transform(Vector3.UnitY, transform.Rotation),
                Vector3.Transform(Vector3.UnitY, crate.InitialOrientation)) < .62f;
            var displacement = Vector3.Transform(transform.Position - crate.Start, Quaternion.Conjugate(crate.InitialOrientation));
            if (tipped || (displacement / crate.Size).LengthSquared() > .81f)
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

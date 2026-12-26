using JoltPhysicsSharp;
using System.Numerics;

namespace Maxy.Physics3D;

// One process owns the native foundation. Dispose worlds before disposing this host.
public record struct Obstacle(Vector2 Center, Vector3 Scaling, float Angle)
{
    public Obstacle(Vector2 Center, float Scale, float Angle) : this(Center, new Vector3(Scale), Angle) { }
}
public sealed class PhysicsHost : IDisposable
{
    private readonly JobSystemThreadPool jobs;
    private readonly TempAllocator memory;
    public PhysicsHost()
    {
        if (!Foundation.Init(false)) throw new InvalidOperationException("Jolt initialization failed");
        jobs = new JobSystemThreadPool();
        memory = TempAllocator.CreateImpl(8 * 1024 * 1024);
    }

    public RigidSimulation CreateSimulation() => new(jobs, memory);

    public BoardPhysics CreateBoard(Vector2 start, IEnumerable<Obstacle> blocks)
        => new(jobs, memory, start, blocks);

    public void Dispose()
    {
        memory.Dispose();
        jobs.Dispose();
        Foundation.Shutdown();
    }
}

public sealed class BoardPhysics : IDisposable
{
    private readonly ObjectLayerPairFilterTable pairs = new(2);
    private readonly BroadPhaseLayerInterfaceTable layers = new(2, 2);
    private readonly ObjectVsBroadPhaseLayerFilterTable filter;
    private readonly PhysicsSystem system;
    private readonly List<BodyID> ids = [];
    private readonly BodyID player;
    private readonly JobSystem jobs;
    private readonly TempAllocator memory;

    internal BoardPhysics(JobSystem jobs, TempAllocator memory, Vector2 start, IEnumerable<Obstacle> blocks)
    {
        this.jobs = jobs;
        this.memory = memory;
        pairs.EnableCollision(0, 1);
        layers.MapObjectToBroadPhaseLayer(0, 0);
        layers.MapObjectToBroadPhaseLayer(1, 1);
        filter = new(layers, 2, pairs, 2);
        system = new(new PhysicsSystemSettings
        {
            MaxBodies = 128,
            MaxBodyPairs = 256,
            MaxContactConstraints = 256,
            ObjectLayerPairFilter = pairs,
            BroadPhaseLayerInterface = layers,
            ObjectVsBroadPhaseLayerFilter = filter
        });
        system.Gravity = Vector3.Zero;
        foreach (var p in blocks) Box(p.Center, .57f * p.Scaling.X, .57f * p.Scaling.Z, false, p.Angle, .87f * p.Scaling.Y);
        foreach (int s in new[] { -1, 1 })
        {
            Box(new(s * 7.5f, 0), .5f, 6);
            Box(new(0, s * 5.5f), 8, .5f);
        }
        player = Box(start, .36f, .36f, true);
    }

    private BodyID Box(Vector2 p, float x, float z, bool moving = false, float angle = 0, float halfHeight = .36f)
    {
        using var shape = new BoxShape(new Vector3(x, halfHeight, z), .025f);
        using var settings = new BodyCreationSettings(shape, new Vector3(p.X, halfHeight, p.Y), Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle),
            moving ? MotionType.Dynamic : MotionType.Static, moving ? 1u : 0u);
        if (moving)
        {
            settings.AllowedDOFs = AllowedDOFs.TranslationX | AllowedDOFs.TranslationZ;
            settings.LinearDamping = 0;
            settings.Friction = 0;
        }
        var id = system.BodyInterface.CreateAndAddBody(settings, moving ? Activation.Activate : Activation.DontActivate);
        ids.Add(id);
        return id;
    }

    public Vector2 Step(Vector2 velocity, float dt)
    {
        system.BodyInterface.SetLinearVelocity(player, new Vector3(velocity.X, 0, velocity.Y));
        var result = system.Update(dt, 1, memory, jobs);
        if ((int)result != 0) throw new InvalidOperationException(result.ToString());
        var p = system.BodyInterface.GetPosition(player);
        return new(p.X, p.Z);
    }

    public void Dispose()
    {
        foreach (var id in ids) system.BodyInterface.RemoveAndDestroyBody(id);
        system.Dispose();
        filter.Dispose();
        layers.Dispose();
        pairs.Dispose();
    }
}

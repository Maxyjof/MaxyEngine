using System.Numerics;
using JoltPhysicsSharp;

namespace Maxy.Physics3D;

/// <summary>Pose and velocities at the end of a simulation tick. Id is a stable scene ID.</summary>
public readonly record struct RigidState(Guid Id, Vector3 Position, Quaternion Rotation,
    Vector3 Velocity, Vector3 AngularVelocity);

/// <summary>Velocity changes applied before a 60 Hz step, in world coordinates.</summary>
public readonly record struct RigidInput(Guid Id, Vector3 DeltaVelocity, Vector3 DeltaAngularVelocity = default);

public enum ReconcileResult { Stale, Restored, Replayed, Reset }

/// <summary>
/// Fixed-topology collision world. The simulation thread owns the host and all its worlds.
/// Rollback restores every dynamic box together. Static colliders must match on all peers.
/// </summary>
public sealed class RigidSimulation : IDisposable
{
    public const int TickRate = 60;
    public const int HistoryLength = 256;
    private const int MaxBodies = 1024;
    private readonly JobSystem jobs;
    private readonly TempAllocator memory;
    private readonly ObjectLayerPairFilterTable pairs = new(2);
    private readonly BroadPhaseLayerInterfaceTable layers = new(2, 2);
    private readonly ObjectVsBroadPhaseLayerFilterTable filter;
    private readonly PhysicsSystem system;
    private readonly Dictionary<Guid, BodyID> bodies = [];
    private readonly HashSet<Guid> dynamics = [];
    private readonly HashSet<Guid> seen = [];
    private readonly RigidInput[][] history = new RigidInput[HistoryLength][];
    private int confirmed = -1;
    private bool disposed;
    public int Tick { get; private set; }
    public int LastReplaySteps { get; private set; }

    internal RigidSimulation(JobSystem jobs, TempAllocator memory)
    {
        this.jobs = jobs;
        this.memory = memory;
        pairs.EnableCollision(0, 1);
        pairs.EnableCollision(1, 1);
        layers.MapObjectToBroadPhaseLayer(0, 0);
        layers.MapObjectToBroadPhaseLayer(1, 1);
        filter = new(layers, 2, pairs, 2);
        system = new(new PhysicsSystemSettings
        {
            MaxBodies = MaxBodies,
            MaxBodyPairs = 8192,
            MaxContactConstraints = 8192,
            ObjectLayerPairFilter = pairs,
            BroadPhaseLayerInterface = layers,
            ObjectVsBroadPhaseLayerFilter = filter
        });
        system.Gravity = new(0, -9.81f, 0);
    }

    public void AddBox(Guid id, Vector3 position, Quaternion rotation, Vector3 halfExtent, bool dynamicBody = true)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Tick != 0 || confirmed >= 0)
            throw new InvalidOperationException("Build the collision world before stepping or restoring.");
        if (bodies.Count >= MaxBodies || bodies.ContainsKey(id))
            throw new ArgumentException("Duplicate scene ID or too many bodies.", nameof(id));
        var smallest = MathF.Min(halfExtent.X, MathF.Min(halfExtent.Y, halfExtent.Z));
        if (!Valid(position) || !Valid(rotation) || !Valid(halfExtent) || smallest < .0001f)
            throw new ArgumentException("Invalid box pose or half extents.");
        using var shape = new BoxShape(halfExtent, MathF.Min(.025f, smallest * .25f));
        using var settings = new BodyCreationSettings(shape, position, Quaternion.Normalize(rotation),
            dynamicBody ? MotionType.Dynamic : MotionType.Static, dynamicBody ? 1u : 0u)
        {
            AllowSleeping = false
        };
        var body = system.BodyInterface.CreateAndAddBody(settings, dynamicBody ? Activation.Activate : Activation.DontActivate);
        if (body.IsInvalid) throw new InvalidOperationException("Jolt could not create the requested box.");
        bodies.Add(id, body);
        if (dynamicBody) dynamics.Add(id);
    }

    public RigidState Read(Guid id)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var api = system.BodyInterface;
        var body = bodies[id];
        return new(id, api.GetPosition(body), api.GetRotation(body),
            api.GetLinearVelocity(body), api.GetAngularVelocity(body));
    }

    public void Step(ReadOnlySpan<RigidInput> inputs = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        foreach (var input in inputs)
            if (!dynamics.Contains(input.Id) || !Valid(input.DeltaVelocity) || !Valid(input.DeltaAngularVelocity))
                throw new ArgumentException("Input must target a dynamic body with finite velocity changes.", nameof(inputs));

        int next = checked(Tick + 1);
        ref var frame = ref history[next % HistoryLength];
        if (inputs.IsEmpty) frame = Array.Empty<RigidInput>();
        else if (frame == null || frame.Length != inputs.Length) frame = new RigidInput[inputs.Length];
        inputs.CopyTo(frame);
        Integrate(frame);
        Tick = next;
    }

    private void Integrate(ReadOnlySpan<RigidInput> inputs)
    {
        foreach (var input in inputs)
            system.BodyInterface.AddLinearAndAngularVelocity(bodies[input.Id], input.DeltaVelocity, input.DeltaAngularVelocity);
        var error = system.Update(1f / TickRate, 1, memory, jobs);
        if ((int)error != 0) throw new InvalidOperationException(error.ToString());
    }

    /// <summary>
    /// Apply only a complete, same-tick authoritative frame. Reapply local inputs after its tick.
    /// If the input window has elapsed or the server leads, resume at the received tick instead.
    /// Jolt solver caches are invalidated, not serialized. Future snapshots still correct drift.
    /// </summary>
    public ReconcileResult Reconcile(int tick, ReadOnlySpan<RigidState> frame)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(tick);
        LastReplaySteps = 0;
        if (tick <= confirmed) return ReconcileResult.Stale;
        seen.Clear();
        if (frame.Length != dynamics.Count)
            throw new ArgumentException("Snapshot must cover all dynamic bodies.", nameof(frame));
        foreach (var state in frame)
            if (!dynamics.Contains(state.Id) || !seen.Add(state.Id) || !Valid(state.Position) ||
                !Valid(state.Rotation) || !Valid(state.Velocity) || !Valid(state.AngularVelocity))
                throw new ArgumentException("Invalid rigid body snapshot.", nameof(frame));

        var api = system.BodyInterface;
        foreach (var state in frame)
        {
            var body = bodies[state.Id];
            api.SetPositionRotationAndVelocity(body, state.Position, Quaternion.Normalize(state.Rotation),
                state.Velocity, state.AngularVelocity);
            api.InvalidateContactCache(body);
            api.ActivateBody(body);
        }
        confirmed = tick;
        int distance = Tick - tick;
        if (distance < 0 || distance > HistoryLength)
        {
            Array.Clear(history);
            Tick = tick;
            return ReconcileResult.Reset;
        }
        for (int i = 1; i <= distance; i++)
            Integrate(history[(tick + i) % HistoryLength]);
        LastReplaySteps = distance;
        return distance == 0 ? ReconcileResult.Restored : ReconcileResult.Replayed;
    }

    private static bool Valid(Vector3 value) => float.IsFinite(value.LengthSquared());
    private static bool Valid(Quaternion value) => value.LengthSquared() is > .99f and < 1.01f;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var id in bodies.Values) system.BodyInterface.RemoveAndDestroyBody(id);
        system.Dispose();
        filter.Dispose();
        layers.Dispose();
        pairs.Dispose();
    }
}

using System.Numerics;

namespace Maxy.Physics3D;

/// <summary>
/// Accept separately replicated bodies on the simulation thread. Only complete, same-tick frames
/// reach Jolt. Own one receiver per simulation and replace it on map or roster changes.
/// </summary>
public sealed class RigidSnapshotReceiver
{
    private sealed class Frame(int count)
    {
        public int Tick = -1, Received;
        public readonly RigidState[] Values = new RigidState[count];
        public readonly bool[] Present = new bool[count];
    }

    private readonly RigidSimulation simulation;
    private readonly Dictionary<Guid, int> indices = [];
    private readonly Frame[] frames;
    private readonly RigidState[] before;
    private readonly Vector3[] offsets;
    private readonly Quaternion[] rotations;
    private readonly float smoothingSeconds, snapDistance;
    private float weight;

    public int ConfirmedTick { get; private set; } = -1;
    public int FramesApplied { get; private set; }
    public int InterruptedFrames { get; private set; }
    public long ReplayedSteps { get; private set; }

    public RigidSnapshotReceiver(RigidSimulation simulation, ReadOnlySpan<Guid> dynamicIds,
        int frameCapacity = 8, float smoothingSeconds = .08f, float snapDistance = 2)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        if (dynamicIds.Length is < 1 or > 1024) throw new ArgumentOutOfRangeException(nameof(dynamicIds));
        if (frameCapacity is < 1 or > 64) throw new ArgumentOutOfRangeException(nameof(frameCapacity));
        if (!float.IsFinite(smoothingSeconds) || smoothingSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(smoothingSeconds));
        if (!float.IsFinite(snapDistance) || snapDistance < 0)
            throw new ArgumentOutOfRangeException(nameof(snapDistance));
        this.simulation = simulation;
        this.smoothingSeconds = smoothingSeconds;
        this.snapDistance = snapDistance;
        for (int i = 0; i < dynamicIds.Length; i++)
        {
            simulation.Read(dynamicIds[i]);
            indices.Add(dynamicIds[i], i);
        }
        frames = new Frame[frameCapacity];
        for (int i = 0; i < frames.Length; i++) frames[i] = new Frame(indices.Count);
        before = new RigidState[indices.Count];
        offsets = new Vector3[indices.Count];
        rotations = new Quaternion[indices.Count];
    }

    /// <summary>Null means waiting for other bodies. Duplicate fragments do not advance the frame.</summary>
    public ReconcileResult? Receive(int tick, RigidState value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tick);
        if (tick <= ConfirmedTick) return ReconcileResult.Stale;
        if (!indices.TryGetValue(value.Id, out int index) || !float.IsFinite(value.Position.LengthSquared()) ||
            !float.IsFinite(value.Velocity.LengthSquared()) || !float.IsFinite(value.AngularVelocity.LengthSquared()) ||
            value.Rotation.LengthSquared() is not (>= .99f and <= 1.01f))
            throw new ArgumentException("Invalid snapshot or unknown body.", nameof(value));

        var frame = frames[tick % frames.Length];
        if (frame.Tick > tick) return ReconcileResult.Stale;
        if (frame.Tick != tick)
        {
            if (frame.Received > 0) InterruptedFrames++;
            frame.Tick = tick;
            frame.Received = 0;
            Array.Clear(frame.Present);
        }
        if (frame.Present[index]) return null;
        frame.Values[index] = value;
        frame.Present[index] = true;
        if (++frame.Received < indices.Count) return null;

        bool smooth = smoothingSeconds > 0 && snapDistance > 0;
        if (smooth)
            foreach (var (id, i) in indices) before[i] = Sample(id);
        var result = simulation.Reconcile(tick, frame.Values);
        if (result == ReconcileResult.Stale) return result;
        ConfirmedTick = tick;
        FramesApplied++;
        ReplayedSteps += simulation.LastReplaySteps;
        foreach (var partial in frames)
        {
            if (partial.Tick > tick || partial.Received == 0) continue;
            if (partial.Tick < tick) InterruptedFrames++;
            partial.Received = 0;
        }

        weight = 0;
        if (!smooth || result == ReconcileResult.Reset) return result;
        foreach (var (id, i) in indices)
        {
            var current = simulation.Read(id);
            var delta = before[i].Position - current.Position;
            bool teleport = delta.LengthSquared() > snapDistance * snapDistance;
            offsets[i] = teleport ? default : delta;
            rotations[i] = teleport ? Quaternion.Identity :
                Quaternion.Normalize(before[i].Rotation * Quaternion.Inverse(current.Rotation));
        }
        weight = 1;
        return result;
    }

    /// <summary>Call once per rendered frame, not per body. Does not modify the simulated world.</summary>
    public void AdvancePresentation(float seconds)
    {
        if (!float.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (weight > 0) weight = Math.Max(0, weight - seconds / smoothingSeconds);
    }

    /// <summary>Return the presentation pose and current simulation velocities.</summary>
    public RigidState Sample(Guid id)
    {
        int i = indices[id];
        var state = simulation.Read(id);
        if (weight == 0) return state;
        return state with
        {
            Position = state.Position + offsets[i] * weight,
            Rotation = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, rotations[i], weight) * state.Rotation)
        };
    }
}

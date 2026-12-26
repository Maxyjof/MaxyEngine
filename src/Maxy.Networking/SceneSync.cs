using System.Numerics;

namespace Maxy.Networking;

public static class SceneSync
{
    public static NetworkTypes AddSceneSync(this NetworkTypes types) =>
        types.Add<NetworkTransform>().Add<NetworkRigidbody>().Add<NetworkAnimator>();

    /// <summary>Install once per room, after any game-specific visibility filter.</summary>
    public static void EnableSceneVisibility(this GameServer server)
    {
        var previous = server.Objects.VisibleTo;
        server.Objects.VisibleTo = (viewer, entity) =>
        {
            if (previous?.Invoke(viewer, entity) == false) return false;
            if (entity.GetComponent<SceneReplica>() is not { VisibilityRange: > 0 } replica) return true;
            var at = replica.VisibilityPosition ?? entity.Transform.WorldPosition;
            var players = server.Players;
            for (int i = 0; i < players.Count; i++)
                if (players[i].Id == viewer)
                    return Vector2.DistanceSquared(players[i].Position, new(at.X, at.Z)) <=
                        replica.VisibilityRange * replica.VisibilityRange;
            return false;
        };
    }
}

/// <summary>One independently visible channel per stable scene node. Each channel has its own network entity.</summary>
public abstract class SceneReplica : Component
{
    private int syncRate = 20, lastSample = -1;
    private float range;

    public abstract Guid SceneId { get; set; }
    public abstract int Tick { get; protected set; }
    public int SyncRate
    {
        get => syncRate;
        set => syncRate = value is >= 1 and <= 20 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    /// <summary>Server-side XZ radius in metres. Zero means visible to everyone admitted by the room filter.</summary>
    public float VisibilityRange
    {
        get => range;
        set => range = float.IsFinite(value) && value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    /// <summary>World-space interest centre for a local pose parented by a scene node.</summary>
    public Vector3? VisibilityPosition { get; set; }

    protected bool IsSource => lastSample >= 0;

    // Quantize using absolute time so rates like 7 Hz do not drift or round down to a divisor of 60.
    protected bool Due(int tick)
    {
        if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
        if (lastSample >= 0 && (tick <= lastSample ||
            (long)tick * syncRate / Motor.TickRate == (long)lastSample * syncRate / Motor.TickRate)) return false;
        lastSample = tick;
        return true;
    }

    protected static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}

/// <summary>Latest authoritative pose is available immediately. Transform contains the interpolated presentation pose.</summary>
public abstract class NetworkPose : SceneReplica
{
    public abstract Vector3 Position { get; protected set; }
    public abstract Quaternion Rotation { get; protected set; }
    public abstract Vector3 Scale { get; protected set; }

    private int displayedTick = -1;
    private float elapsed, duration;
    private Vector3 startPosition, startScale;
    private Quaternion startRotation;

    protected bool CapturePose(int tick, Vector3 position, Quaternion rotation, Vector3 scale, bool extraChanged = false)
    {
        var length = rotation.LengthSquared();
        if (!Finite(position) || !Finite(scale) || !float.IsFinite(length) || length < 1e-16f)
            throw new ArgumentException("A pose needs finite coordinates and a nonzero quaternion.");
        if (!Due(tick)) return false;
        rotation = Quaternion.Normalize(rotation);
        if (Quaternion.Dot(rotation, Rotation) < 0) rotation = -rotation;
        if (!extraChanged && Tick >= 0 && Position == position && Rotation == rotation && Scale == scale) return false;

        Position = position;
        Rotation = rotation;
        Scale = scale;
        Tick = tick;
        if (IsAttached) Apply(position, rotation, scale);
        return true;
    }

    private void Apply(Vector3 position, Quaternion rotation, Vector3 scale)
    {
        Transform.Position = position;
        Transform.Rotation = rotation;
        Transform.Scale = scale;
    }

    public override void Update(float deltaSeconds)
    {
        if (IsSource || Tick < 0) return;
        var length = Rotation.LengthSquared();
        if (!float.IsFinite(length) || length < 1e-16f) return;
        if (displayedTick != Tick)
        {
            startPosition = Transform.Position;
            startRotation = Transform.Rotation;
            startScale = Transform.Scale;
            // Snap the initial state and large teleports. Bound smoothing after idle periods.
            duration = displayedTick < 0 || Vector3.DistanceSquared(startPosition, Position) > 100 ? 0 :
                Math.Clamp(Tick - displayedTick, 1, 12) / (float)Motor.TickRate;
            elapsed = 0;
            displayedTick = Tick;
        }
        else if (elapsed >= duration) return;
        elapsed += deltaSeconds;
        if (elapsed >= duration) Apply(Position, Rotation, Scale);
        else
        {
            var t = elapsed / duration;
            Apply(Vector3.Lerp(startPosition, Position, t), Quaternion.Slerp(startRotation, Quaternion.Normalize(Rotation), t),
                Vector3.Lerp(startScale, Scale, t));
        }
    }
}

// Each concrete component declares its wire layout explicitly for the AOT source generator.
public sealed partial class NetworkTransform : NetworkPose
{
    [Replicated] public override Guid SceneId { get; set; }
    [Replicated] public override int Tick { get; protected set; } = -1;
    [Replicated] public override Vector3 Position { get; protected set; }
    [Replicated] public override Quaternion Rotation { get; protected set; } = Quaternion.Identity;
    [Replicated] public override Vector3 Scale { get; protected set; } = Vector3.One;

    public bool Capture(int tick, Vector3 position, Quaternion rotation, Vector3 scale) =>
        CapturePose(tick, position, rotation, scale);

    public bool Capture(int tick, Transform source) => Capture(tick, source.Position, source.Rotation, source.Scale);
}

public sealed partial class NetworkRigidbody : NetworkPose
{
    [Replicated] public override Guid SceneId { get; set; }
    [Replicated] public override int Tick { get; protected set; } = -1;
    [Replicated] public override Vector3 Position { get; protected set; }
    [Replicated] public override Quaternion Rotation { get; protected set; } = Quaternion.Identity;
    [Replicated] public override Vector3 Scale { get; protected set; } = Vector3.One;
    /// <summary>Force even stationary bodies into every sampled rollback frame.</summary>
    public bool AlwaysSample { get; set; }
    [Replicated] public Vector3 Velocity { get; private set; }
    [Replicated] public Vector3 AngularVelocity { get; private set; }

    public bool Capture(int tick, Vector3 position, Quaternion rotation, Vector3 scale,
        Vector3 velocity, Vector3 angularVelocity)
    {
        if (!Finite(velocity) || !Finite(angularVelocity)) throw new ArgumentException("Non-finite body velocity.");
        if (!CapturePose(tick, position, rotation, scale, AlwaysSample || velocity != Velocity || angularVelocity != AngularVelocity))
            return false;
        Velocity = velocity;
        AngularVelocity = angularVelocity;
        return true;
    }
}

public sealed partial class NetworkAnimator : SceneReplica
{
    [Replicated] public override Guid SceneId { get; set; }
    [Replicated] public override int Tick { get; protected set; } = -1;
    [Replicated] public int State { get; private set; }
    [Replicated] public float NormalizedTime { get; private set; }
    [Replicated] public float Speed { get; private set; }
    [Replicated] public Vector4 Parameters { get; private set; }
    public float PlaybackTime { get; private set; }
    private int displayedTick = -1;

    /// <summary>Time is measured in cycles and can exceed one. Speed is cycles per second.</summary>
    public bool Capture(int tick, int state, float normalizedTime, float speed, Vector4 parameters)
    {
        if (!float.IsFinite(normalizedTime) || !float.IsFinite(speed) ||
            !Finite(new(parameters.X, parameters.Y, parameters.Z)) || !float.IsFinite(parameters.W))
            throw new ArgumentException("Non-finite animation sample.");
        if (!Due(tick) || Tick >= 0 && State == state && NormalizedTime == normalizedTime &&
            Speed == speed && Parameters == parameters) return false;
        Tick = tick;
        State = state;
        NormalizedTime = PlaybackTime = normalizedTime;
        Speed = speed;
        Parameters = parameters;
        return true;
    }

    public override void Update(float deltaSeconds)
    {
        if (IsSource || Tick < 0) return;
        if (Tick != displayedTick)
        {
            PlaybackTime = NormalizedTime;
            displayedTick = Tick;
        }
        else PlaybackTime += deltaSeconds * Speed;
    }
}

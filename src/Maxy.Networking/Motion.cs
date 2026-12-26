using System.Numerics;

namespace Maxy.Networking;

/// <summary>One fixed step. Sequences increase within a player session.</summary>
public readonly record struct MoveInput(int Sequence, Vector2 Direction);

/// <summary>Shared XZ movement for the server and predicted clients. The arena limits refer to the pawn center.</summary>
public static class Motor
{
    public const int TickRate = 60;
    public const float Speed = 4.5f;
    private static readonly Vector2 Bounds = new(6, 4.5f);

    internal static bool Finite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);

    public static Vector2 Step(Vector2 position, Vector2 direction)
    {
        if (!Finite(position)) throw new ArgumentOutOfRangeException(nameof(position));
        if (!Finite(direction)) direction = Vector2.Zero;
        if (direction.LengthSquared() > 1)
        {
            // Scale before normalization so even very large finite inputs cannot overflow.
            direction /= MathF.Max(MathF.Abs(direction.X), MathF.Abs(direction.Y));
            direction = Vector2.Normalize(direction);
        }

        // Independent contact normals stop motion into a wall while retaining tangential motion.
        return Vector2.Clamp(Vector2.Clamp(position, -Bounds, Bounds) + direction * (Speed / TickRate), -Bounds, Bounds);
    }
}

/// <summary>Client-side prediction with authoritative rewind and replay of unacknowledged inputs.</summary>
public sealed class Prediction
{
    private const int Capacity = 256;
    private readonly Queue<MoveInput> pending = new(Capacity);
    private int latest = -1, replayFloor = -1;

    public Vector2 Position { get; private set; }
    public int Corrections { get; private set; }

    public void Reset(Vector2 position)
    {
        Position = Motor.Step(position, Vector2.Zero);
        pending.Clear();
        latest = replayFloor = -1;
        Corrections = 0;
    }

    public void Push(MoveInput input)
    {
        if (input.Sequence <= latest) return;
        // Older snapshots become unusable once any step needed for their replay is lost.
        if (pending.Count == Capacity) replayFloor = pending.Dequeue().Sequence;
        pending.Enqueue(input);
        latest = input.Sequence;
        Position = Motor.Step(Position, input.Direction);
    }

    public void Reconcile(int acknowledged, Vector2 position)
    {
        if (acknowledged < replayFloor || !Motor.Finite(position)) return;
        while (pending.TryPeek(out var input) && input.Sequence <= acknowledged)
            pending.Dequeue();

        replayFloor = acknowledged;
        latest = Math.Max(latest, acknowledged);
        var corrected = Motor.Step(position, Vector2.Zero);
        foreach (var step in pending)
            corrected = Motor.Step(corrected, step.Direction);
        if (Vector2.DistanceSquared(Position, corrected) > 1e-8f) Corrections++;
        Position = corrected;
    }
}

/// <summary>Interpolate ordered server snapshots using a delayed server tick. Hold the endpoints during packet gaps.</summary>
public sealed class RemoteMotion
{
    private readonly (int Tick, Vector2 Position)[] samples = new (int, Vector2)[32];
    private int count, next;

    private (int Tick, Vector2 Position) FromNewest(int offset) =>
        samples[(next + samples.Length - 1 - offset) % samples.Length];

    public void Receive(int tick, Vector2 position)
    {
        if (tick < 0 || !Motor.Finite(position) || (count > 0 && tick <= FromNewest(0).Tick)) return;
        samples[next] = (tick, position);
        next = (next + 1) % samples.Length;
        count = Math.Min(count + 1, samples.Length);
    }

    public Vector2 Sample(float tick)
    {
        if (count == 0) return Vector2.Zero;
        var right = FromNewest(0);
        if (!float.IsFinite(tick) || tick >= right.Tick) return right.Position;
        for (int i = 1; i < count; i++)
        {
            var left = FromNewest(i);
            if (tick >= left.Tick)
                return Vector2.Lerp(left.Position, right.Position, (tick - left.Tick) / (right.Tick - left.Tick));
            right = left;
        }
        return right.Position;
    }
}

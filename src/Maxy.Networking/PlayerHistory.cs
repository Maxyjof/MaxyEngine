using System.Numerics;

namespace Maxy.Networking;

public sealed partial class GameServer
{
    public PlayerHistory History { get; } = new();

    /// <summary>Use Guid.Empty to return an object to the server.</summary>
    public bool TransferOwnership(Guid entityId, Guid owner)
    {
        if (owner == Guid.Empty) return Objects.Transfer(entityId, owner);
        foreach (var seat in active.Values)
            if (seat.Pawn.Entity.Id == owner) return Objects.Transfer(entityId, owner);
        return false;
    }
}

/// <summary>Read-only historical arena poses. Queries never rewind live entities.</summary>
public sealed class PlayerHistory
{
    public const int MaxAge = 15;
    private readonly PlayerView[][] frames = new PlayerView[MaxAge + 1][];
    private int latest;
    internal PlayerHistory() { }

    internal void Clear()
    {
        Array.Clear(frames);
        latest = 0;
    }

    internal void Record(int tick, List<PlayerView> players)
    {
        ref var frame = ref frames[tick % frames.Length];
        if (frame?.Length != players.Count) frame = new PlayerView[players.Count];
        players.CopyTo(frame);
        latest = tick;
    }

    /// <summary>Use a server-approved tick and range. Test map occlusion separately.</summary>
    public bool Raycast(int tick, Guid shooter, Vector2 direction, float range, float radius,
        out PlayerView target, out float distance)
    {
        target = default;
        distance = 0;
        if (tick <= 0 || tick > latest || latest - tick > MaxAge ||
            !float.IsFinite(range) || range <= 0 || !float.IsFinite(radius) || radius <= 0 ||
            !float.IsFinite(radius * radius) || !Motor.Finite(direction)) return false;
        var length = direction.Length();
        if (!float.IsFinite(length) || length < 1e-6f) return false;
        direction /= length;
        var frame = frames[tick % frames.Length];
        var origin = default(PlayerView);
        if (frame == null) return false;
        foreach (var player in frame)
            if (player.Id == shooter) { origin = player; break; }
        if (origin.Id == Guid.Empty) return false;
        foreach (var player in frame)
        {
            if (player.Id == shooter) continue;
            var delta = player.Position - origin.Position;
            float along = Vector2.Dot(delta, direction);
            float side = delta.X * direction.Y - delta.Y * direction.X;
            float square = radius * radius - side * side;
            if (square < 0) continue;
            float reach = MathF.Sqrt(square);
            if (along + reach < 0) continue;
            float entry = Math.Max(0, along - reach);
            if (entry > range || (entry == range && target.Id != Guid.Empty && player.Number >= target.Number))
                continue;
            target = player;
            distance = range = entry;
        }
        return target.Id != Guid.Empty;
    }
}

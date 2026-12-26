using System.Numerics;
using LiteNetLib;
using LiteNetLib.Utils;

namespace Maxy.Networking;

public readonly record struct PlayerView(Guid Id, int Number, Vector2 Position, int Score);

/// <summary>The built-in arena's authoritative pawn and its replicated state.</summary>
public sealed partial class NetworkPawn : Component
{
    [Replicated] public int Number { get; internal set; }
    [Replicated] public Vector2 Position { get; internal set; }
    [Replicated] public int Score { get; internal set; }
    [Replicated(OwnerOnly = true)] public int Acknowledged { get; internal set; }
    internal bool PickupRequested;

    [ServerRpc(1)]
    private void Pickup() => PickupRequested = true;

    internal void SyncTransform() => Transform.Position = new(Position.X, 0, Position.Y);
}

internal enum Packet : byte { Join, Welcome, Move, Action, Snapshot, State, Destroy, Rpc, Expired, MapOffer = 32, MapReady, MapCommit, MapPrefetch }

internal static class Protocol
{
    public static string Key(string room)
    {
        if (room.Length is < 1 or > 24 || room.Any(c => !char.IsLetterOrDigit(c) && c is not ('_' or '-')))
            throw new ArgumentException("房间名须为 1–24 个字母、汉字、数字、短横线或下划线。", nameof(room));
        return $"Maxy/arena/2/{NetworkPawn.NetworkSchema:X16}/{room}";
    }

    public static NetDataWriter Start(Packet kind)
    {
        var writer = new NetDataWriter();
        writer.Put((byte)kind);
        return writer;
    }

    public static NetManager Transport(EventBasedNetListener events) => new(events)
    {
        AutoRecycle = true, IPv6Enabled = false, EnableStatistics = true, DisconnectTimeout = 5000,
        PingInterval = 500, MaxConnectAttempts = 8, ReconnectDelay = 300
    };
}

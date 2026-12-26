using LiteNetLib.Utils;

namespace Maxy.Networking;

/// <summary>Replicate a writable instance field or property in authoritative snapshots.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = false)]
public sealed class ReplicatedAttribute : Attribute
{
    /// <summary>Omit this value entirely on the wire to other connections.</summary>
    public bool OwnerOnly { get; init; }
}

/// <summary>Expose an owner-requested action. IDs are unique within a component and start at one.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class ServerRpcAttribute(ushort id) : Attribute
{
    public ushort Id { get; } = id;
}

/// <summary>Implemented by the generator. Determine ownership from the authenticated
/// connection and authoritative object mapping, never from the received packet.</summary>
public interface IReplicatedComponent
{
    static abstract ulong SchemaId { get; }
    void WriteSnapshot(NetDataWriter writer, bool isOwner);
    bool TryReadSnapshot(NetDataReader reader, bool isOwner);
    bool TryInvokeServerRpc(NetDataReader reader, bool isOwner);
}

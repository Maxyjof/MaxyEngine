using LiteNetLib;
using LiteNetLib.Utils;

namespace Maxy.Networking;

/// <summary>Explicit factories shared by client and server. Register before starting either host.</summary>
public sealed partial class NetworkTypes
{
    private delegate IReplicatedComponent Factory(Entity entity);
    private readonly Dictionary<ulong, Factory> factories = [];

    public NetworkTypes Add<T>() where T : Component, IReplicatedComponent, new()
    {
        factories.Add(T.SchemaId, entity => entity.AddComponent<T>());
        return this;
    }

    internal bool Contains(ulong schema) => factories.ContainsKey(schema);
    internal IReplicatedComponent Attach(ulong schema, Entity entity) => factories[schema](entity);
    internal NetworkTypes Freeze()
    {
        var copy = new NetworkTypes();
        foreach (var pair in factories) copy.factories.Add(pair.Key, pair.Value);
        foreach (var pair in Prefabs) copy.Prefabs.Add(pair.Key, pair.Value);
        return copy;
    }
    internal string Signature => string.Join(".", factories.Keys.Order().Select(x => x.ToString("X16"))) + PrefabSignature();
}

/// <summary>Server-spawned objects use reliable, ordered updates only when the serialized state changes.
/// Movement of the arena pawns uses a separate, replaceable snapshot stream.</summary>
public sealed class NetworkObjects : IDisposable
{
    private sealed class Entry(ulong schema, Guid owner, IReplicatedComponent state)
    {
        public readonly ulong Schema = schema;
        public Guid Owner = owner;
        public readonly IReplicatedComponent State = state;
        public readonly HashSet<Guid> Observers = [];
        public byte[]? Public, Private;
        public readonly Dictionary<Guid, long>? Revisions = state is ISyncStream ? [] : null;
    }

    internal NetworkProfiler? Profiler { get; set; }
    private readonly World world = new();
    private readonly Dictionary<Guid, Entry> entries = [];
    private readonly NetworkTypes types;
    private readonly bool authority;
    internal NetworkObjects(NetworkTypes types, bool authority) => (this.types, this.authority) = (types, authority);

    /// <summary>Server filter evaluated before sending data. Arguments are viewer pawn and object.
    /// Returning false removes the replica until it becomes relevant again.</summary>
    public Func<Guid, Entity, bool>? VisibleTo { get; set; }
    public IReadOnlyCollection<Entity> Entities => world.Entities;
    public Guid OwnerOf(Guid id) => entries.TryGetValue(id, out var e) ? e.Owner : Guid.Empty;
    public T? Find<T>(Guid id) where T : Component => world.Find(id)?.GetComponent<T>();

    /// <summary>Entity id, previous and current owner. Fired after the new state is available.</summary>
    public event Action<Guid, Guid, Guid>? OwnershipChanged;

    internal bool Transfer(Guid id, Guid owner)
    {
        if (!authority || !entries.TryGetValue(id, out var entry) || world.Find(id) == null) return false;
        var previous = entry.Owner;
        if (previous == owner) return true;
        entry.Owner = owner;
        // Force a full public/private refresh even for two transfers in one tick.
        entry.Public = entry.Private = null;
        entry.Revisions?.Clear();
        OwnershipChanged?.Invoke(id, previous, owner);
        return true;
    }

    public T Spawn<T>(Guid owner = default) where T : Component, IReplicatedComponent, new()
    {
        if (!authority || !types.Contains(T.SchemaId)) throw new InvalidOperationException("Only the server can spawn registered components.");
        var entity = world.CreateEntity(typeof(T).Name);
        var state = entity.AddComponent<T>();
        entries.Add(entity.Id, new(T.SchemaId, owner, state));
        return state;
    }

    internal void Tick() => world.Tick(1f / Motor.TickRate);

    internal void Forget(Guid viewer)
    {
        foreach (var entry in entries.Values)
        {
            entry.Observers.Remove(viewer);
            entry.Revisions?.Remove(viewer);
        }
    }

    internal void Retire(Guid owner)
    {
        foreach (var (id, entry) in entries)
            if (entry.Owner == owner) world.Find(id)?.Destroy();
    }

    internal bool Observes(Guid viewer, Component component) =>
        component.IsAttached && entries.TryGetValue(component.Entity.Id, out var entry) &&
        ReferenceEquals(entry.State, component) && entry.Observers.Contains(viewer) &&
        world.Find(component.Entity.Id) is { } entity && (VisibleTo?.Invoke(viewer, entity) ?? true);

    internal bool Invoke(Guid owner, NetDataReader data)
    {
        if (data.AvailableBytes < 16) return false;
        var id = data.GetGuid();
        if (!entries.TryGetValue(id, out var e))
        {
            Profiler?.Received(Packet.Rpc, data.AvailableBytes + 17);
            return false;
        }
        Profiler?.Received(Packet.Rpc, data.AvailableBytes + 17, id, e.State.GetType().Name);
        return e.Owner == owner && e.Observers.Contains(owner) && world.Find(id) is { } entity &&
            (VisibleTo?.Invoke(owner, entity) ?? true) &&
            e.State.TryInvokeServerRpc(data, true);
    }

    internal void Sync(IReadOnlyList<(NetPeer Peer, Guid Owner)> peers, bool initial = false)
    {
        if (entries.Count == 0) return;
        var packet = new NetDataWriter();
        var removal = new NetDataWriter();
        foreach (var (id, entry) in entries)
        {
            if (world.Find(id) is not { } entity)
            {
                if (initial) continue;
                entries.Remove(id);
                packet.Reset();
                packet.Put((byte)Packet.Destroy);
                packet.Put(id);
                foreach (var client in peers)
                    if (entry.Observers.Contains(client.Owner))
                    {
                        client.Peer.Send(packet, DeliveryMethod.ReliableOrdered);
                        Profiler?.Sent(Packet.Destroy, packet.Length, id, entry.State.GetType().Name);
                    }
                continue;
            }
            void Write(bool personal, ref byte[]? previous)
            {
                packet.Reset();
                packet.Put((byte)Packet.State);
                packet.Put(id);
                packet.Put(entry.Owner);
                packet.Put(entry.Schema);
                int header = packet.Length;
                if (entry.State is not ISyncStream) entry.State.WriteSnapshot(packet, personal);
                bool changed = !packet.Data.AsSpan(0,packet.Length).SequenceEqual(previous);
                if (changed && !initial) previous = packet.CopyData();
                foreach (var client in peers)
                {
                    if ((client.Owner == entry.Owner) != personal) continue;
                    if (VisibleTo?.Invoke(client.Owner, entity) == false)
                    {
                        if (entry.Observers.Remove(client.Owner))
                        {
                            entry.Revisions?.Remove(client.Owner);
                            removal.Reset();
                            removal.Put((byte)Packet.Destroy);
                            removal.Put(id);
                            client.Peer.Send(removal, DeliveryMethod.ReliableOrdered);
                            Profiler?.Sent(Packet.Destroy, removal.Length, id, entry.State.GetType().Name);
                        }
                        continue;
                    }
                    bool entered = entry.Observers.Add(client.Owner);
                    if (entry.State is ISyncStream stream)
                    {
                        packet.SetPosition(header);
                        if (!stream.Prepare(packet, entry.Revisions!, client.Owner, entered || initial)) continue;
                    }
                    else if (!entered && !changed && !initial) continue;
                    client.Peer.Send(packet, DeliveryMethod.ReliableOrdered);
                    Profiler?.Sent(Packet.State, packet.Length, id, entry.State.GetType().Name);
                }
            }
            Write(false, ref entry.Public);
            if (entry.Owner != Guid.Empty) Write(true, ref entry.Private);
        }
    }

    internal void Apply(Packet kind, NetDataReader data, Guid viewer)
    {
        if (data.AvailableBytes < 16) return;
        var id = data.GetGuid();
        if (id == Guid.Empty) return;
        if (kind == Packet.Rpc)
        {
            if (entries.TryGetValue(id, out var replica) && world.Find(id) != null)
                replica.State.TryInvokeClientRpc(data);
            return;
        }
        if (kind == Packet.Destroy)
        {
            if (data.AvailableBytes == 0 && entries.Remove(id)) world.Find(id)?.Destroy();
            return;
        }
        if (data.AvailableBytes < 24) return;
        var owner = data.GetGuid();
        ulong schema = data.GetULong();
        if (!types.Contains(schema)) return;
        bool created = !entries.TryGetValue(id, out var entry);
        if (created)
        {
            var entity = world.CreateEntity("Replica", id);
            entries.Add(id, entry = new(schema, owner, types.Attach(schema, entity)));
        }
        if (entry!.Schema != schema) return;
        if (!entry.State.TryReadSnapshot(data, viewer == owner))
        {
            if (created)
            {
                world.Find(id)?.Destroy();
                entries.Remove(id);
            }
            return;
        }
        if (entry.Owner == owner) return;
        var previous = entry.Owner;
        entry.Owner = owner;
        OwnershipChanged?.Invoke(id, previous, owner);
    }

    internal void Clear()
    {
        foreach (var entity in world.Entities.ToArray()) entity.Destroy();
        entries.Clear();
    }
    public void Dispose() => world.Dispose();
}
